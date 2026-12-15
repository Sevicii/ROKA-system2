/* =========================================================
   ROKA – Admin "Team Coverage": departments and Manager availability
   Place at: wwwroot/js/departments.js

   The New / Edit department popup (rule R60), Deactivate / Reactivate, and the
   "Mark away / Mark available" popup for Managers (rule R61). It talks to
   AdminController: CreateDepartment, UpdateDepartment, SetDepartmentStatus,
   PreviewAvailability and SetAvailability.
   The server repeats every check made here, so nothing in this file is a security rule.
   ========================================================= */
(() => {
    'use strict';

    const byId = id => document.getElementById(id);

    const panel = byId('dept-admin');
    if (!panel) return;

    const urls = panel.dataset;
    const toastEl = byId('admin-toast');

    // ---------------------------------------------------------
    // Shared helpers (same behaviour as coverage.js)
    // ---------------------------------------------------------
    let toastTimer;
    function toast(message, isError) {
        if (!toastEl) return;
        toastEl.textContent = message;
        toastEl.classList.toggle('dash-toast--error', !!isError);
        toastEl.hidden = false;
        clearTimeout(toastTimer);
        toastTimer = setTimeout(() => { toastEl.hidden = true; }, 5000);
    }

    const antiForgeryToken = () =>
        document.querySelector('input[name="__RequestVerificationToken"]')?.value ?? '';

    async function post(url, values) {
        let response;
        try {
            response = await fetch(url, {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/x-www-form-urlencoded',
                    'RequestVerificationToken': antiForgeryToken()
                },
                body: new URLSearchParams(values)
            });
        } catch {
            return { ok: false, status: 0, message: 'Could not reach the server. Check your connection and try again.' };
        }

        // A lost login cookie redirects to the login page (HTML), not to JSON.
        const isJson = (response.headers.get('content-type') || '').includes('json');
        if (response.redirected || !isJson) {
            return { ok: false, status: 401, message: 'Your session has ended. Please sign in again.' };
        }

        const data = await response.json().catch(() => ({}));
        return {
            ok: response.ok,
            status: response.status,
            message: data.message || (response.ok ? 'Done.' : 'Unable to save this change.'),
            data
        };
    }

    function reloadWithNotice(message) {
        try { sessionStorage.setItem('roka-admin-notice', message); } catch { /* optional */ }
        location.reload();
    }

    function showError(el, message) {
        el.textContent = message;
        el.hidden = false;
    }

    // ---------------------------------------------------------
    // New / Edit department popup (R60)
    // ---------------------------------------------------------
    const deptDialog = byId('dept-dialog');
    const deptForm = byId('dept-form');
    const deptTitle = byId('dept-dialog-title');
    const nameInput = byId('dept-name');
    const descInput = byId('dept-description');
    const deptError = byId('dept-error');
    const deactivateButton = byId('dept-deactivate');
    const deactivateHint = byId('dept-deactivate-hint');
    const saveButton = byId('dept-save');

    let editing = null;         // { id, name } when editing; null when creating
    let deptBusy = false;

    function setDeptBusy(value) {
        deptBusy = value;
        saveButton.disabled = value;
        deactivateButton.disabled = value;
    }

    function openDepartment(row) {
        editing = row ? { id: row.dataset.id, name: row.dataset.name } : null;
        deptTitle.textContent = row ? `Edit department · ${row.dataset.name}` : 'New department';
        nameInput.value = row ? row.dataset.name : '';
        descInput.value = row ? (row.dataset.description || '') : '';
        deactivateButton.hidden = !row;
        deactivateHint.hidden = !row;
        deptError.hidden = true;
        nameInput.removeAttribute('aria-invalid');
        setDeptBusy(false);
        deptDialog.showModal();
        nameInput.focus();
    }

    byId('dept-new-button')?.addEventListener('click', () => openDepartment(null));

    // The matrix rows carry a "Department" button next to the coverage buttons.
    byId('cv-body')?.addEventListener('click', event => {
        const button = event.target.closest('[data-dept-action="edit"]');
        if (!button) return;
        openDepartment(button.closest('tr'));
    });

    deptForm.addEventListener('input', () => {
        deptError.hidden = true;
        nameInput.removeAttribute('aria-invalid');
    });

    deptForm.addEventListener('submit', async event => {
        event.preventDefault();
        if (deptBusy) return;

        const name = nameInput.value.trim().replace(/\s+/g, ' ');
        if (!name) {
            showError(deptError, 'Enter the department name.');
            nameInput.setAttribute('aria-invalid', 'true');
            nameInput.focus();
            return;
        }

        const values = { name, description: descInput.value.trim() };
        if (editing) values.departmentId = editing.id;

        setDeptBusy(true);
        const result = await post(editing ? urls.updateUrl : urls.createUrl, values);
        setDeptBusy(false);

        if (!result.ok) {
            showError(deptError, result.message);
            if (result.status === 401 || result.status === 404) setTimeout(() => location.reload(), 2500);
            return;
        }

        deptDialog.close();
        reloadWithNotice(result.message);
    });

    deactivateButton.addEventListener('click', async () => {
        if (deptBusy || !editing) return;
        if (!confirm(`Deactivate ${editing.name}? It disappears from the matrix and from the account form until it is reactivated.`)) return;

        setDeptBusy(true);
        const result = await post(urls.statusUrl, { departmentId: editing.id, active: 'false' });
        setDeptBusy(false);

        if (!result.ok) {
            showError(deptError, result.message);
            if (result.status === 401 || result.status === 404) setTimeout(() => location.reload(), 2500);
            return;
        }

        deptDialog.close();
        reloadWithNotice(result.message);
    });

    deptDialog.querySelectorAll('[data-dept-close]').forEach(button =>
        button.addEventListener('click', () => { if (!deptBusy) deptDialog.close(); }));
    deptDialog.addEventListener('cancel', event => { if (deptBusy) event.preventDefault(); });

    // Reactivate (Inactive Departments panel)
    byId('dept-inactive-body')?.addEventListener('click', async event => {
        const button = event.target.closest('[data-dept-action="reactivate"]');
        if (!button || button.disabled) return;

        const row = button.closest('tr');
        button.disabled = true;
        const result = await post(urls.statusUrl, { departmentId: row.dataset.id, active: 'true' });

        if (!result.ok) {
            button.disabled = false;
            toast(result.message, true);
            if (result.status === 401 || result.status === 404) setTimeout(() => location.reload(), 2500);
            return;
        }

        reloadWithNotice(result.message);
    });

    // ---------------------------------------------------------
    // Mark away / Mark available popup (R61)
    // ---------------------------------------------------------
    const mgrDialog = byId('mgr-dialog');
    const mgrTitle = byId('mgr-dialog-title');
    const mgrConfirmTitle = byId('mgr-confirm-title');
    const mgrLines = byId('mgr-confirm-lines');
    const mgrReason = byId('mgr-reason');
    const mgrError = byId('mgr-error');
    const mgrConfirm = byId('mgr-confirm');

    let target = null;          // { employeeId, available }
    let mgrBusy = false;

    function setMgrBusy(value) {
        mgrBusy = value;
        mgrConfirm.disabled = value;
    }

    byId('mgr-body')?.addEventListener('click', async event => {
        const button = event.target.closest('[data-mgr-action="toggle"]');
        if (!button || button.disabled) return;

        const row = button.closest('tr');
        const available = row.dataset.available !== 'true';     // the new value
        const values = { employeeId: row.dataset.id, available: String(available) };

        // Step 1: ask the server what would move (nothing is saved).
        button.disabled = true;
        const preview = await post(urls.previewAvailabilityUrl, values);
        button.disabled = false;

        if (!preview.ok) {
            toast(preview.message, true);
            if (preview.status === 401 || preview.status === 404) setTimeout(() => location.reload(), 2500);
            return;
        }

        target = values;
        mgrTitle.textContent = available ? `Mark ${row.dataset.name} available` : `Mark ${row.dataset.name} away`;
        mgrConfirmTitle.textContent = preview.data.message || '';
        mgrLines.replaceChildren(...(preview.data.lines || []).map(text => {
            const li = document.createElement('li');
            li.textContent = text;
            return li;
        }));
        mgrReason.value = '';
        mgrError.hidden = true;
        setMgrBusy(false);
        mgrDialog.showModal();
        mgrConfirm.focus();
    });

    // Step 2: save.
    mgrConfirm.addEventListener('click', async () => {
        if (mgrBusy || !target) return;
        if (mgrReason.value.trim().length > 500) { showError(mgrError, 'The note can be at most 500 characters.'); return; }

        setMgrBusy(true);
        const result = await post(urls.availabilityUrl, { ...target, reason: mgrReason.value.trim() });

        if (!result.ok) {
            setMgrBusy(false);
            showError(mgrError, result.message);
            if (result.status === 401 || result.status === 404) setTimeout(() => location.reload(), 2500);
            return;
        }

        mgrDialog.close();
        reloadWithNotice(result.message);
    });

    mgrDialog.querySelectorAll('[data-mgr-close]').forEach(button =>
        button.addEventListener('click', () => { if (!mgrBusy) mgrDialog.close(); }));
    mgrDialog.addEventListener('cancel', event => { if (mgrBusy) event.preventDefault(); });
})();
