/* =========================================================
   ROKA – Admin "Accounts & Profiles"
   Place at: wwwroot/js/accounts.js

   Everything the Accounts page does in the browser: directory filters, search,
   sort menu, the Create / Edit / View popups, the activate / deactivate switch
   and the calls to AdminController (CreateAccount, UpdateAccount, SetAccountStatus).
   The notification bell, the profile menu and the "saved" toast after a reload
   are handled by admin.js / Dashboard.js, like on the other Admin pages.
   The server repeats every check made here, so nothing in this file is a security rule.
   ========================================================= */
(() => {
    'use strict';

    const byId = id => document.getElementById(id);

    const directory = byId('acct-directory');
    const tbody = byId('acct-body');
    if (!directory || !tbody) return;

    const topSearch = byId('dash-search-input');          // the search box in the header
    const panelSearch = byId('acct-search');              // the search box in the panel
    const emptyRow = byId('acct-empty');
    const emptyText = byId('acct-empty-text');
    const toastEl = byId('admin-toast');

    const allRows = () => [...tbody.querySelectorAll('tr[data-id]')];
    allRows().forEach((row, index) => { row.dataset.order = String(index); });

    // ---------------------------------------------------------
    // Toast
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

    // ---------------------------------------------------------
    // Filters + search
    // ---------------------------------------------------------
    let roleFilter = 'all';        // all | Manager | Employee
    let statusFilter = '';         // '' | Active | Inactive  (clicking the active one again clears it)
    let term = '';

    function applyFilters() {
        const rows = allRows();
        let visible = 0;

        rows.forEach(row => {
            const d = row.dataset;
            const show = (roleFilter === 'all' || d.role === roleFilter)
                && (!statusFilter || d.status === statusFilter)
                && (!term || (d.search || row.textContent.toLowerCase()).includes(term));
            row.hidden = !show;
            if (show) visible++;
        });

        if (emptyRow) {
            emptyRow.hidden = visible !== 0;
            if (emptyText) {
                emptyText.textContent = rows.length === 0
                    ? 'No Employee or Manager accounts yet. Use Create Account to add the first one.'
                    : 'No accounts match this view.';
            }
        }
    }

    function setTerm(value, source) {
        term = value.trim().toLowerCase();
        if (source !== topSearch && topSearch) topSearch.value = value;
        if (source !== panelSearch && panelSearch) panelSearch.value = value;
        applyFilters();
    }

    [topSearch, panelSearch].forEach(input => {
        if (!input) return;
        input.addEventListener('input', () => setTerm(input.value, input));
        input.addEventListener('keydown', event => {
            if (event.key === 'Escape' && input.value) { event.preventDefault(); setTerm('', null); }
        });
    });

    document.querySelectorAll('[data-acct-role]').forEach(button => {
        button.addEventListener('click', () => {
            roleFilter = button.dataset.acctRole;
            button.parentElement.querySelectorAll('button').forEach(b => {
                b.classList.toggle('is-active', b === button);
                b.setAttribute('aria-pressed', String(b === button));
            });
            applyFilters();
        });
    });

    document.querySelectorAll('[data-acct-status]').forEach(button => {
        button.addEventListener('click', () => {
            statusFilter = statusFilter === button.dataset.acctStatus ? '' : button.dataset.acctStatus;
            button.parentElement.querySelectorAll('button').forEach(b => {
                const on = b.dataset.acctStatus === statusFilter;
                b.classList.toggle('is-active', on);
                b.setAttribute('aria-pressed', String(on));
            });
            applyFilters();
        });
    });

    // ---------------------------------------------------------
    // Sort menu
    // ---------------------------------------------------------
    const sortButton = byId('acct-sort-button');
    const sortMenu = byId('acct-sort-menu');

    const original = (a, b) => Number(a.dataset.order) - Number(b.dataset.order);
    const byName = (a, b) => a.dataset.name.localeCompare(b.dataset.name);
    const comparers = {
        role: (a, b) => (b.dataset.role === 'Admin') - (a.dataset.role === 'Admin')
            || (b.dataset.role === 'Manager') - (a.dataset.role === 'Manager') || original(a, b),
        name: byName,
        nameDesc: (a, b) => byName(b, a),
        department: (a, b) => a.dataset.department.localeCompare(b.dataset.department) || byName(a, b),
        wage: (a, b) => Number(b.dataset.wage) - Number(a.dataset.wage) || byName(a, b),
        status: (a, b) => (b.dataset.status === 'Active') - (a.dataset.status === 'Active') || original(a, b)
    };

    function closeSort() {
        sortMenu.hidden = true;
        sortButton.setAttribute('aria-expanded', 'false');
    }

    if (sortButton && sortMenu) {
        sortButton.addEventListener('click', event => {
            event.stopPropagation();
            sortMenu.hidden = !sortMenu.hidden;
            sortButton.setAttribute('aria-expanded', String(!sortMenu.hidden));
        });

        document.addEventListener('click', event => {
            if (!sortMenu.hidden && !sortMenu.contains(event.target)) closeSort();
        });

        document.addEventListener('keydown', event => {
            if (event.key === 'Escape' && !sortMenu.hidden) {
                closeSort();
                sortButton.focus();
            }
        });

        sortMenu.querySelectorAll('[data-acct-sort]').forEach(item => {
            item.addEventListener('click', () => {
                sortMenu.querySelectorAll('[data-acct-sort]').forEach(i =>
                    i.setAttribute('aria-checked', String(i === item)));
                allRows().sort(comparers[item.dataset.acctSort]).forEach(row => tbody.insertBefore(row, emptyRow));
                closeSort();
            });
        });
    }

    // ---------------------------------------------------------
    // Talking to the server
    // ---------------------------------------------------------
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
        const fallback = response.status === 404 ? 'That account no longer exists.' : 'Unable to save this change.';
        return {
            ok: response.ok,
            status: response.status,
            message: data.message || (response.ok ? 'Done.' : fallback)
        };
    }

    // The page is rebuilt from the database after a change, so the stat cards and the rows stay true.
    function reloadWithNotice(message) {
        try { sessionStorage.setItem('roka-admin-notice', message); } catch { /* optional */ }
        location.reload();
    }

    // ---------------------------------------------------------
    // Create / Edit popup
    // ---------------------------------------------------------
    const formDialog = byId('acct-form-dialog');
    const form = byId('acct-form');
    const formError = byId('acct-form-error');
    const saveButton = byId('acct-form-save');

    const f = {
        first: byId('acct-first'),
        last: byId('acct-last'),
        email: byId('acct-email'),
        title: byId('acct-title'),
        role: byId('acct-role'),
        department: byId('acct-department'),
        manager: byId('acct-manager'),
        wage: byId('acct-wage'),
        type: byId('acct-type'),
        hire: byId('acct-hire'),
        password: byId('acct-password')
    };
    const passwordField = byId('acct-password-field');
    const passwordLabel = byId('acct-password-label');
    const passwordHint = byId('acct-password-hint');
    const passwordShow = byId('acct-password-show');
    const passwordGenerate = byId('acct-password-generate');
    const empnoField = byId('acct-empno-field');

    let mode = 'create';           // create | edit
    let editingId = null;
    let saving = false;

    const pad = n => String(n).padStart(2, '0');
    const isoDate = date => `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
    const today = new Date();
    const nextYear = new Date(today.getFullYear() + 1, today.getMonth(), today.getDate());
    f.hire.min = '1990-01-01';
    f.hire.max = isoDate(nextYear);

    // ---- Manager list follows the department and the role ----
    const managerChoices = [...f.manager.options].slice(1).map(option => ({
        value: option.value,
        text: option.textContent,
        department: option.dataset.department
    }));

    function fillManagers(preferred, staleName) {
        // Managers and HR Admins report to nobody (AdminAccountService R17).
        const isManager = f.role.value === 'Manager' || f.role.value === 'Admin';
        const dept = f.department.value;
        const keep = preferred ?? f.manager.value;

        f.manager.innerHTML = '';
        f.manager.add(new Option(
            isManager ? `None (${f.role.value === 'Admin' ? 'HR Admins' : 'Managers'} have no manager)`
                : dept ? 'No manager (department fallback)'
                    : 'Choose a department first',
            ''));

        if (!isManager && dept) {
            managerChoices
                .filter(m => m.department === dept && m.value !== String(editingId ?? ''))
                .forEach(m => f.manager.add(new Option(m.text, m.value)));

            // The saved manager is no longer an Active Manager here: show it so the admin sees why saving asks for a new one.
            if (keep && staleName && ![...f.manager.options].some(o => o.value === String(keep))) {
                f.manager.add(new Option(`${staleName} (inactive)`, String(keep)));
            }
        }

        f.manager.value = [...f.manager.options].some(o => o.value === String(keep)) ? String(keep) : '';
        f.manager.disabled = isManager || !dept;
    }

    f.department.addEventListener('change', () => fillManagers(''));
    f.role.addEventListener('change', () => fillManagers(''));

    // ---- Messages ----
    function showFormError(message, field) {
        formError.textContent = message;
        formError.hidden = false;
        if (field) {
            field.setAttribute('aria-invalid', 'true');
            field.focus();
        }
    }

    function clearFormError() {
        formError.hidden = true;
        Object.values(f).forEach(input => input.removeAttribute('aria-invalid'));
    }

    form.addEventListener('input', clearFormError);
    form.addEventListener('change', clearFormError);

    function setSaving(value) {
        saving = value;
        saveButton.disabled = value;
    }

    // ---- Password helpers ----
    function setPasswordVisible(visible) {
        f.password.type = visible ? 'text' : 'password';
        passwordShow.textContent = visible ? 'Hide' : 'Show';
        passwordShow.setAttribute('aria-pressed', String(visible));
    }

    passwordShow.addEventListener('click', () => setPasswordVisible(f.password.type === 'password'));

    // 12 characters without look-alikes (no 0/O, 1/l/I), always with a letter and a number.
    function makePassword() {
        const letters = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz';
        const digits = '23456789';
        const all = letters + digits;
        const pick = set => set[randomBelow(set.length)];
        const chars = [pick(letters), pick(digits)];
        while (chars.length < 12) chars.push(pick(all));
        for (let i = chars.length - 1; i > 0; i--) {     // shuffle
            const j = randomBelow(i + 1);
            [chars[i], chars[j]] = [chars[j], chars[i]];
        }
        return chars.join('');
    }

    function randomBelow(max) {
        const limit = Math.floor(0x100000000 / max) * max;   // no modulo bias
        const buffer = new Uint32Array(1);
        do { crypto.getRandomValues(buffer); } while (buffer[0] >= limit);
        return buffer[0] % max;
    }

    passwordGenerate.addEventListener('click', () => {
        f.password.value = makePassword();
        setPasswordVisible(true);
        clearFormError();
    });

    // ---- Open ----
    // The same box is the temporary password when creating and an OPTIONAL new password when editing.
    function setPasswordTexts(forMode) {
        if (forMode === 'create') {
            passwordLabel.textContent = 'Temporary password';
            passwordHint.textContent =
                'At least 8 characters with a letter and a number. Give it to the person yourself; they use it to log in.';
        } else {
            passwordLabel.textContent = 'New password (optional)';
            passwordHint.textContent =
                'Leave empty to keep the current password. To reset it, enter at least 8 characters with a letter and a number, ' +
                'then tell the person yourself. The old password stops working.';
        }
    }

    function openCreate() {
        mode = 'create';
        editingId = null;
        byId('acct-form-title').textContent = 'Create account';
        byId('acct-form-intro').textContent =
            'They can log in right away with the temporary password you set.';
        saveButton.textContent = 'Create account';

        f.first.value = '';
        f.last.value = '';
        f.email.value = '';
        f.title.value = '';
        f.role.value = 'Employee';
        f.department.value = '';
        f.wage.value = '';
        f.type.selectedIndex = 0;
        f.hire.value = isoDate(today);
        f.password.value = '';
        setPasswordVisible(false);

        setPasswordTexts('create');
        passwordField.hidden = false;
        empnoField.hidden = true;
        fillManagers('');
        clearFormError();
        setSaving(false);
        formDialog.showModal();
        f.first.focus();
    }

    function openEdit(row) {
        const d = row.dataset;
        mode = 'edit';
        editingId = Number(d.id);
        byId('acct-form-title').textContent = 'Edit account';
        byId('acct-form-intro').textContent =
            `${d.name} · ${d.employeeNo}. The email is also their login. Super Admin accounts can't be changed here.`;
        saveButton.textContent = 'Save changes';

        f.first.value = d.first;
        f.last.value = d.last;
        f.email.value = d.email;
        f.title.value = d.title;
        f.role.value = d.role;
        f.department.value = d.deptId;
        f.wage.value = d.wage;
        f.type.value = d.type;
        f.hire.value = d.hire;
        f.password.value = '';
        setPasswordVisible(false);

        setPasswordTexts('edit');
        passwordField.hidden = false;
        byId('acct-empno').textContent = d.employeeNo;
        empnoField.hidden = false;
        fillManagers(d.managerId || '', d.managerName);
        clearFormError();
        setSaving(false);
        formDialog.showModal();
        f.first.focus();
    }

    byId('acct-create-button')?.addEventListener('click', openCreate);

    // ---- Check, then send ----
    const emailPattern = /^[^@\s]+@[^@\s]+\.[^@\s]+$/;

    function validate() {
        const first = f.first.value.trim();
        const last = f.last.value.trim();
        const email = f.email.value.trim();
        const title = f.title.value.trim();
        const wage = Number(f.wage.value);

        if (!first) return ['Enter the first name.', f.first];
        if (!last) return ['Enter the last name.', f.last];
        if (first.length > 100 || last.length > 100) return ['Names can be at most 100 characters.', first.length > 100 ? f.first : f.last];
        if (email.length > 254 || !emailPattern.test(email)) return ['Enter a valid email address.', f.email];
        if (!title) return ['Enter the job title.', f.title];
        if (title.length > 100) return ['The job title can be at most 100 characters.', f.title];
        if (!f.department.value) return ['Choose a department.', f.department];
        if (!f.wage.value || !(wage > 0) || wage > 1000000) return ['Enter a daily wage above 0 and up to 1,000,000.', f.wage];
        if (!f.hire.value || f.hire.value < f.hire.min || f.hire.value > f.hire.max) {
            return ['Enter a valid hire date (not more than a year ahead).', f.hire];
        }

        // Creating: the temporary password is required. Editing: empty = keep the current one, otherwise the same rule.
        const password = f.password.value;
        if (mode === 'create' || password.length > 0) {
            if (password.length < 8 || password.length > 64 || !/[A-Za-z]/.test(password) || !/\d/.test(password)) {
                const label = mode === 'create' ? 'The temporary password' : 'The new password';
                return [`${label} needs 8-64 characters with at least one letter and one number.`, f.password];
            }
        }
        return null;
    }

    form.addEventListener('submit', async event => {
        event.preventDefault();
        if (saving) return;

        const problem = validate();
        if (problem) { showFormError(problem[0], problem[1]); return; }

        clearFormError();
        setSaving(true);

        const body = {
            firstName: f.first.value.trim(),
            lastName: f.last.value.trim(),
            email: f.email.value.trim(),
            jobTitle: f.title.value.trim(),
            role: f.role.value,
            departmentId: f.department.value,
            managerId: f.role.value === 'Manager' || f.role.value === 'Admin' ? '' : f.manager.value,
            wagePerDay: Number(f.wage.value).toFixed(2),
            employmentType: f.type.value,
            hireDate: f.hire.value
        };

        let url = directory.dataset.createUrl;
        if (mode === 'create') {
            body.password = f.password.value;
        } else {
            url = directory.dataset.updateUrl;
            body.employeeId = String(editingId);
            if (f.password.value) body.password = f.password.value;   // only when a new password was typed
        }

        const result = await post(url, body);

        if (!result.ok) {
            setSaving(false);
            showFormError(result.message);
            if (result.status === 401 || result.status === 404) setTimeout(() => location.reload(), 2500);
            return;
        }

        reloadWithNotice(result.message);
    });

    formDialog.querySelectorAll('[data-acct-close]').forEach(button =>
        button.addEventListener('click', () => { if (!saving) formDialog.close(); }));
    formDialog.addEventListener('cancel', event => { if (saving) event.preventDefault(); });

    // ---------------------------------------------------------
    // View popup
    // ---------------------------------------------------------
    const viewDialog = byId('acct-view-dialog');
    let viewedRow = null;

    function openView(row) {
        const d = row.dataset;
        viewedRow = row;

        byId('acct-view-summary').textContent = d.name;
        byId('acct-view-empno').textContent = d.employeeNo;
        byId('acct-view-status').textContent = d.status === 'Active'
            ? 'Active (can log in)'
            : 'Inactive (login and access disabled)';
        byId('acct-view-role').textContent = d.role;
        byId('acct-view-title-text').textContent = d.title;
        byId('acct-view-dept').textContent = d.deptManager;
        byId('acct-view-type').textContent = d.type;
        byId('acct-view-hire').textContent = d.hireLabel || '—';
        byId('acct-view-wage').textContent = d.wageLabel;
        byId('acct-view-email').textContent = d.email;
        byId('acct-view-created').textContent = d.created || '—';

        viewDialog.showModal();
    }

    byId('acct-view-edit')?.addEventListener('click', () => {
        const row = viewedRow;
        viewDialog.close();
        if (row) openEdit(row);
    });

    viewDialog.querySelectorAll('[data-acct-close]').forEach(button =>
        button.addEventListener('click', () => viewDialog.close()));

    // ---------------------------------------------------------
    // Activate / deactivate
    // ---------------------------------------------------------
    const confirmDialog = byId('acct-confirm-dialog');
    const confirmButton = byId('acct-confirm-ok');
    let pendingToggle = null;      // { row, switchButton, active }
    let toggling = false;

    function askToggle(row, switchButton) {
        const makeActive = switchButton.getAttribute('aria-checked') !== 'true';
        pendingToggle = { row, switchButton, active: makeActive };

        byId('acct-confirm-title').textContent = makeActive ? 'Activate account' : 'Deactivate account';
        byId('acct-confirm-text').textContent = makeActive
            ? `${row.dataset.name} will be able to log in again with their current password.`
            : `${row.dataset.name} will no longer be able to log in. Their record and leave history are kept, and you can activate the account again at any time.`;
        confirmButton.textContent = makeActive ? 'Activate' : 'Deactivate';
        confirmButton.classList.toggle('dash-button--danger', !makeActive);
        confirmButton.disabled = false;
        confirmDialog.showModal();
    }

    confirmButton.addEventListener('click', async () => {
        if (toggling || !pendingToggle) return;
        const { row, switchButton, active } = pendingToggle;

        toggling = true;
        confirmButton.disabled = true;
        switchButton.disabled = true;

        const result = await post(directory.dataset.statusUrl, { employeeId: row.dataset.id, active: String(active) });

        toggling = false;
        switchButton.disabled = false;

        if (!result.ok) {
            confirmDialog.close();
            toast(result.message, true);
            // The switch was never flipped, so it still shows the real state.
            if (result.status === 401 || result.status === 404) setTimeout(() => location.reload(), 2500);
            return;
        }

        confirmDialog.close();
        reloadWithNotice(result.message);
    });

    confirmDialog.querySelectorAll('[data-acct-close]').forEach(button =>
        button.addEventListener('click', () => { if (!toggling) confirmDialog.close(); }));
    confirmDialog.addEventListener('cancel', event => { if (toggling) event.preventDefault(); });

    // ---------------------------------------------------------
    // Row buttons
    // ---------------------------------------------------------
    tbody.addEventListener('click', event => {
        const button = event.target.closest('[data-acct-action]');
        if (!button || button.disabled) return;
        const row = button.closest('tr');

        switch (button.dataset.acctAction) {
            case 'view': openView(row); break;
            case 'edit': openEdit(row); break;
            case 'toggle': askToggle(row, button); break;
        }
    });
})();
