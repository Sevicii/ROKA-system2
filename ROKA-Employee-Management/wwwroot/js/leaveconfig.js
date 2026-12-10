/* =========================================================
   ROKA – Admin "Leave Configuration"
   Place at: wwwroot/js/leaveconfig.js

   Everything the Leave Configuration page does in the browser: status filter, search,
   sort menu, the Add / Edit / View popups, the activate / deactivate switch and the calls
   to AdminController (CreateLeaveType, UpdateLeaveType, SetLeaveTypeStatus).
   The notification bell, the profile menu and the "saved" toast after a reload
   are handled by admin.js / Dashboard.js, like on the other Admin pages.
   The server repeats every check made here, so nothing in this file is a security rule.
   ========================================================= */
(() => {
    'use strict';

    const byId = id => document.getElementById(id);

    const directory = byId('lc-directory');
    const tbody = byId('lc-body');
    if (!directory || !tbody) return;

    const topSearch = byId('dash-search-input');          // the search box in the header
    const panelSearch = byId('lc-search');                // the search box in the panel
    const emptyRow = byId('lc-empty');
    const emptyText = byId('lc-empty-text');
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
    // Filter + search
    // ---------------------------------------------------------
    let statusFilter = 'all';      // all | Active | Inactive
    let term = '';

    function applyFilters() {
        const rows = allRows();
        let visible = 0;

        rows.forEach(row => {
            const d = row.dataset;
            const show = (statusFilter === 'all' || d.status === statusFilter)
                && (!term || (d.search || row.textContent.toLowerCase()).includes(term));
            row.hidden = !show;
            if (show) visible++;
        });

        if (emptyRow) {
            emptyRow.hidden = visible !== 0;
            if (emptyText) {
                emptyText.textContent = rows.length === 0
                    ? 'No leave types yet. Use Add Leave Type to create the first one.'
                    : 'No leave types match this view.';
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

    document.querySelectorAll('[data-lc-status]').forEach(button => {
        button.addEventListener('click', () => {
            statusFilter = button.dataset.lcStatus;
            button.parentElement.querySelectorAll('button').forEach(b => {
                b.classList.toggle('is-active', b === button);
                b.setAttribute('aria-pressed', String(b === button));
            });
            applyFilters();
        });
    });

    // ---------------------------------------------------------
    // Sort menu
    // ---------------------------------------------------------
    const sortButton = byId('lc-sort-button');
    const sortMenu = byId('lc-sort-menu');

    const original = (a, b) => Number(a.dataset.order) - Number(b.dataset.order);
    const byName = (a, b) => a.dataset.name.localeCompare(b.dataset.name);
    const comparers = {
        default: original,                                  // the order the server sent (Active first, biggest entitlement first)
        name: byName,
        nameDesc: (a, b) => byName(b, a),
        entitlement: (a, b) => Number(b.dataset.days) - Number(a.dataset.days) || byName(a, b),
        carryover: (a, b) => Number(b.dataset.carry) - Number(a.dataset.carry) || byName(a, b)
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

        sortMenu.querySelectorAll('[data-lc-sort]').forEach(item => {
            item.addEventListener('click', () => {
                sortMenu.querySelectorAll('[data-lc-sort]').forEach(i =>
                    i.setAttribute('aria-checked', String(i === item)));
                allRows().sort(comparers[item.dataset.lcSort]).forEach(row => tbody.insertBefore(row, emptyRow));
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
        const fallback = response.status === 404 ? 'That leave type no longer exists.' : 'Unable to save this change.';
        return {
            ok: response.ok,
            status: response.status,
            message: data.message || (response.ok ? 'Done.' : fallback)
        };
    }

    // The page is rebuilt from the database after a change, so the cards and the rows stay true.
    function reloadWithNotice(message) {
        try { sessionStorage.setItem('roka-admin-notice', message); } catch { /* optional */ }
        location.reload();
    }

    // ---------------------------------------------------------
    // Add / Edit popup
    // ---------------------------------------------------------
    const formDialog = byId('lc-form-dialog');
    const form = byId('lc-form');
    const formError = byId('lc-form-error');
    const saveButton = byId('lc-form-save');

    const f = {
        name: byId('lc-name-input'),
        desc: byId('lc-desc'),
        pay: byId('lc-pay'),
        days: byId('lc-days'),
        carry: byId('lc-carry'),
        adjust: byId('lc-adjust')
    };

    let mode = 'create';           // create | edit
    let editingId = null;
    let saving = false;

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

    function openCreate() {
        mode = 'create';
        editingId = null;
        byId('lc-form-title').textContent = 'Add leave type';
        byId('lc-form-intro').textContent = 'Employees can request it as soon as you save.';
        byId('lc-form-note').textContent =
            'Every employee gets a balance of this many days for this year and next year.';
        saveButton.textContent = 'Add leave type';

        f.name.value = '';
        f.desc.value = '';
        f.pay.value = 'Paid';
        f.days.value = '';
        f.carry.value = '0';
        f.adjust.value = 'true';

        clearFormError();
        setSaving(false);
        formDialog.showModal();
        f.name.focus();
    }

    function openEdit(row) {
        const d = row.dataset;
        mode = 'edit';
        editingId = Number(d.id);
        byId('lc-form-title').textContent = 'Edit leave type';
        byId('lc-form-intro').textContent = d.name;
        byId('lc-form-note').textContent =
            'A new entitlement is the default for balances created from now on. Balances that already exist are not changed.';
        saveButton.textContent = 'Save changes';

        f.name.value = d.name;
        f.desc.value = d.desc || '';
        f.pay.value = d.pay;
        f.days.value = d.days;
        f.carry.value = d.carry;
        f.adjust.value = d.adjust;

        clearFormError();
        setSaving(false);
        formDialog.showModal();
        f.name.focus();
    }

    byId('lc-add-button')?.addEventListener('click', openCreate);

    // ---- Check, then send ----
    const wholeDays = text => /^\d+$/.test(text.trim()) && Number(text) <= 365;

    function validate() {
        const name = f.name.value.trim();

        if (!name) return ['Enter the leave type name.', f.name];
        if (name.length > 50) return ['The name can be at most 50 characters.', f.name];
        if (f.desc.value.trim().length > 255) return ['The description can be at most 255 characters.', f.desc];
        if (!wholeDays(f.days.value)) return ['Enter the annual entitlement as whole days from 0 to 365.', f.days];
        if (!wholeDays(f.carry.value)) return ['Enter the carryover as whole days from 0 to 365 (0 means no carryover).', f.carry];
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
            name: f.name.value.trim(),
            description: f.desc.value.trim(),
            pay: f.pay.value,
            entitlementDays: String(Number(f.days.value)),
            maxCarryoverDays: String(Number(f.carry.value)),
            allowAdjustments: f.adjust.value
        };

        let url = directory.dataset.createUrl;
        if (mode === 'edit') {
            url = directory.dataset.updateUrl;
            body.leaveTypeId = String(editingId);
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

    formDialog.querySelectorAll('[data-lc-close]').forEach(button =>
        button.addEventListener('click', () => { if (!saving) formDialog.close(); }));
    formDialog.addEventListener('cancel', event => { if (saving) event.preventDefault(); });

    // ---------------------------------------------------------
    // View popup
    // ---------------------------------------------------------
    const viewDialog = byId('lc-view-dialog');
    let viewedRow = null;

    const plural = (n, one, many) => `${n} ${Number(n) === 1 ? one : many}`;

    function openView(row) {
        const d = row.dataset;
        viewedRow = row;

        byId('lc-view-summary').textContent = d.name;
        byId('lc-view-status').textContent = d.status === 'Active'
            ? 'Active (employees can request it)'
            : 'Inactive (cannot be requested)';
        byId('lc-view-pay').textContent = d.pay;
        byId('lc-view-days').textContent = d.daysLabel;
        byId('lc-view-carry').textContent = d.carryLabel;
        byId('lc-view-adjust').textContent = d.adjustLabel;
        byId('lc-view-employees').textContent = d.employees;
        byId('lc-view-total').textContent = plural(d.total, 'request', 'requests');
        byId('lc-view-pending').textContent = plural(d.pending, 'request', 'requests');
        byId('lc-view-desc').textContent = d.desc || '—';

        viewDialog.showModal();
    }

    byId('lc-view-edit')?.addEventListener('click', () => {
        const row = viewedRow;
        viewDialog.close();
        if (row) openEdit(row);
    });

    viewDialog.querySelectorAll('[data-lc-close]').forEach(button =>
        button.addEventListener('click', () => viewDialog.close()));

    // ---------------------------------------------------------
    // Activate / deactivate
    // ---------------------------------------------------------
    const confirmDialog = byId('lc-confirm-dialog');
    const confirmButton = byId('lc-confirm-ok');
    let pendingToggle = null;      // { row, switchButton, active }
    let toggling = false;

    function askToggle(row, switchButton) {
        const makeActive = switchButton.getAttribute('aria-checked') !== 'true';
        pendingToggle = { row, switchButton, active: makeActive };

        byId('lc-confirm-title').textContent = makeActive ? 'Activate leave type' : 'Deactivate leave type';
        byId('lc-confirm-text').textContent = makeActive
            ? `${row.dataset.name} can be requested again. Every employee who has no balance for it gets one for this year and next year.`
            : `${row.dataset.name} can no longer be requested. Existing requests and balances are kept, and you can activate it again at any time.`;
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

        const result = await post(directory.dataset.statusUrl, { leaveTypeId: row.dataset.id, active: String(active) });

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

    confirmDialog.querySelectorAll('[data-lc-close]').forEach(button =>
        button.addEventListener('click', () => { if (!toggling) confirmDialog.close(); }));
    confirmDialog.addEventListener('cancel', event => { if (toggling) event.preventDefault(); });

    // ---------------------------------------------------------
    // Row buttons
    // ---------------------------------------------------------
    tbody.addEventListener('click', event => {
        const button = event.target.closest('[data-lc-action]');
        if (!button || button.disabled) return;
        const row = button.closest('tr');

        switch (button.dataset.lcAction) {
            case 'view': openView(row); break;
            case 'edit': openEdit(row); break;
            case 'toggle': askToggle(row, button); break;
        }
    });
})();
