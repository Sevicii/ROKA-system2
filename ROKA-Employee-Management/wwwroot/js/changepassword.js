/* =========================================================
   ROKA - "Change password" (profile menu)
   Place at: wwwroot/js/changepassword.js
   Loaded by _AdminLayout.cshtml and _DashboardLayout.cshtml, after Dashboard.js.

   - The "Change password" button in the profile menu opens the popup (the menu closes first).
   - The same limits as the server (Services/PasswordService.cs, R45-R50) are checked here so a typo is caught
     without a round trip. The server checks everything again.
   - POST /Password/Change with the anti-forgery token of the form. Passwords are never stored, logged or put in a URL.
   ========================================================= */
(() => {
    'use strict';

    const byId = id => document.getElementById(id);

    const dialog = byId('pw-dialog');
    const form = byId('pw-form');
    if (!dialog || !form) return;

    const current = byId('pw-current');
    const fresh = byId('pw-new');
    const confirm = byId('pw-confirm');
    const show = byId('pw-show');
    const errorBox = byId('pw-error');
    const saveButton = byId('pw-save');
    const toastBox = byId('pw-toast');
    const fields = [current, fresh, confirm];
    const fieldByName = { currentPassword: current, newPassword: fresh, confirmPassword: confirm };

    const profileButton = byId('dash-profile-button');
    const profileMenu = byId('dash-profile-menu');

    const MIN = 8, MAX = 64;
    const WEAK = `The new password needs ${MIN}-${MAX} characters with at least one letter and one number.`;

    // ---------------------------------------------------------
    // Messages
    // ---------------------------------------------------------
    function clearError() {
        errorBox.hidden = true;
        errorBox.textContent = '';
        fields.forEach(f => f.removeAttribute('aria-invalid'));
    }

    function showError(message, field) {
        clearError();
        errorBox.textContent = message;
        errorBox.hidden = false;
        if (field) {
            field.setAttribute('aria-invalid', 'true');
            field.focus();
        }
    }

    let toastTimer;
    function toast(message) {
        if (!toastBox) return;
        toastBox.textContent = message;
        toastBox.hidden = false;
        clearTimeout(toastTimer);
        toastTimer = setTimeout(() => { toastBox.hidden = true; }, 6000);
    }

    // ---------------------------------------------------------
    // Open / close
    // ---------------------------------------------------------
    function setShown(visible) {
        const type = visible ? 'text' : 'password';
        fields.forEach(f => { f.type = type; });
        show.checked = visible;
    }

    function reset() {
        form.reset();
        setShown(false);
        clearError();
        saveButton.disabled = false;
    }

    function closeProfileMenu() {
        if (profileMenu && !profileMenu.hidden) {
            profileMenu.hidden = true;
            profileButton?.setAttribute('aria-expanded', 'false');
        }
    }

    function open() {
        closeProfileMenu();
        reset();
        dialog.showModal();
        current.focus();
    }

    document.querySelectorAll('[data-change-password-open]').forEach(button => button.addEventListener('click', open));

    // Cancel, the X, a click on the dark background. (Esc is handled by the dialog itself.)
    dialog.addEventListener('click', event => {
        if (event.target === dialog || event.target.closest('[data-pw-close]')) dialog.close();
    });

    // Whatever closed it: forget what was typed and give the focus back to the profile button.
    dialog.addEventListener('close', () => {
        reset();
        profileButton?.focus();
    });

    show.addEventListener('change', () => setShown(show.checked));
    fields.forEach(f => f.addEventListener('input', clearError));

    // ---------------------------------------------------------
    // Check the boxes (the server repeats every check)
    // ---------------------------------------------------------
    function problem() {
        const oldPassword = current.value;
        const newPassword = fresh.value;

        if (oldPassword.length === 0) return ['Enter your current password.', current];

        if (newPassword.length < MIN || newPassword.length > MAX || !/[A-Za-z]/.test(newPassword) || !/\d/.test(newPassword))
            return [WEAK, fresh];

        if (confirm.value !== newPassword) return ["The two new passwords don't match.", confirm];

        if (newPassword === oldPassword) return ['The new password must be different from your current password.', fresh];

        return null;
    }

    // ---------------------------------------------------------
    // Save
    // ---------------------------------------------------------
    const antiForgeryToken = () => form.querySelector('input[name="__RequestVerificationToken"]')?.value ?? '';

    form.addEventListener('submit', async event => {
        event.preventDefault();
        if (saveButton.disabled) return;

        const found = problem();
        if (found) { showError(found[0], found[1]); return; }

        clearError();
        saveButton.disabled = true;

        try {
            const response = await fetch(form.getAttribute('action'), {
                method: 'POST',
                credentials: 'same-origin',
                headers: {
                    'Content-Type': 'application/x-www-form-urlencoded',
                    'RequestVerificationToken': antiForgeryToken()
                },
                body: new URLSearchParams({
                    currentPassword: current.value,
                    newPassword: fresh.value,
                    confirmPassword: confirm.value
                }).toString()
            });

            const isJson = (response.headers.get('Content-Type') || '').includes('json');
            if (response.redirected || !isJson) {
                // The login cookie ended: the server sent the login page instead of an answer.
                showError('Your session has ended. Reload the page and log in again.');
                saveButton.disabled = false;
                return;
            }

            const result = await response.json().catch(() => ({}));

            if (response.ok) {
                dialog.close();            // also clears the boxes
                toast(result.message || 'Your password was changed.');
                return;
            }

            showError(result.message || 'Something went wrong. Please try again.', fieldByName[result.field]);
            saveButton.disabled = false;
        } catch {
            showError('The server could not be reached. Check your connection and try again.');
            saveButton.disabled = false;
        }
    });
})();
