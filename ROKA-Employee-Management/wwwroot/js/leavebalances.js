/* =========================================================
   ROKA – Admin "Leave Balances"
   Place at: wwwroot/js/leavebalances.js

   Everything the Leave Balances page does in the browser: year switch, search, department
   filter, the Edit balance popup and the "Create missing balances" button, which call
   AdminController (UpdateLeaveBalance, CreateMissingBalances).
   The notification bell, the profile menu and the "saved" toast after a reload
   are handled by admin.js / Dashboard.js, like on the other Admin pages.
   The server repeats every check made here (AdminLeaveBalanceService R45-R51),
   so nothing in this file is a security rule.
   ========================================================= */
(() => {
    'use strict';

    const byId = id => document.getElementById(id);

    const directory = byId('lb-directory');
    const tbody = byId('lb-body');
    if (!directory || !tbody) return;

    const topSearch = byId('dash-search-input');
    const panelSearch = byId('lb-search');
    const deptFilter = byId('lb-dept');
    const emptyRow = byId('lb-empty');
    const emptyText = byId('lb-empty-text');
    const toastEl = byId('admin-toast');

    const allRows = () => [...tbody.querySelectorAll('tr[data-id]')];
    const plural = (n, one, many) => `${n} ${Math.abs(Number(n)) === 1 ? one : many}`;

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
    // Year switch (reloads the page for the chosen year)
    // ---------------------------------------------------------
    const yearSelect = byId('lb-year');
    yearSelect?.addEventListener('change', () => byId('lb-year-form').submit());

    // ---------------------------------------------------------
    // Filter + search
    // ---------------------------------------------------------
    let term = '';

    function applyFilters() {
        const rows = allRows();
        const dept = deptFilter ? deptFilter.value : '';
        let visible = 0;

        rows.forEach(row => {
            const d = row.dataset;
            const show = (!dept || d.dept === dept) && (!term || (d.search || '').includes(term));
            row.hidden = !show;
            if (show) visible++;
        });

        if (emptyRow) {
            emptyRow.hidden = visible !== 0;
            if (emptyText && rows.length > 0) emptyText.textContent = 'No balances match this view.';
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

    deptFilter?.addEventListener('change', applyFilters);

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
        const fallback = response.status === 404 ? 'That balance no longer exists.' : 'Unable to save this change.';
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
    // Edit popup
    // ---------------------------------------------------------
    const formDialog = byId('lb-form-dialog');
    const form = byId('lb-form');
    const formError = byId('lb-form-error');
    const saveButton = byId('lb-form-save');

    const f = {
        entitlement: byId('lb-entitlement'),
        carry: byId('lb-carry'),
        adjust: byId('lb-adjust'),
        reason: byId('lb-reason')
    };

    let editing = null;          // the row's dataset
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

    function setSaving(value) {
        saving = value;
        saveButton.disabled = value;
    }

    const wholeDays = (text, max) => /^\d+$/.test(text.trim()) && Number(text) <= max;
    const signedDays = text => /^[+-]?\d+$/.test(text.trim()) && Math.abs(Number(text)) <= 365;
    const adjustValue = () => (f.adjust.value.trim() === '' ? 0 : Number(f.adjust.value.trim()));

    function updateTotal() {
        if (!editing) return;
        const ok = wholeDays(f.entitlement.value, 365) && wholeDays(f.carry.value, 365)
            && (f.adjust.value.trim() === '' || signedDays(f.adjust.value));
        const totalEl = byId('lb-total');
        if (!ok) { totalEl.textContent = '—'; totalEl.classList.remove('lb-neg'); return; }

        const total = Number(f.entitlement.value) + Number(f.carry.value) + adjustValue();
        const used = Number(editing.used);
        totalEl.textContent = `${plural(total, 'day', 'days')} (${plural(total - used, 'day', 'days')} available)`;
        totalEl.classList.toggle('lb-neg', total < used);
    }

    form.addEventListener('input', () => { clearFormError(); updateTotal(); });

    function openEdit(row) {
        const d = row.dataset;
        editing = d;

        byId('lb-form-intro').textContent =
            `${d.name} (${d.no}, ${d.dept}) · ${d.typeName} · ${d.year}`;

        f.entitlement.value = d.entitlement;
        f.carry.value = d.carry;
        f.carry.max = String(Math.max(Number(d.maxCarry), Number(d.carry)));
        f.adjust.value = Number(d.adjust) > 0 ? `+${d.adjust}` : d.adjust;
        f.reason.value = '';

        const allowAdjust = d.allowAdjust === 'true';
        // A type without adjustments can only keep its current value or go back to 0.
        f.adjust.readOnly = !allowAdjust && Number(d.adjust) === 0;
        byId('lb-adjust-hint').textContent = allowAdjust
            ? 'Use + to add days or - to remove days (-365 to +365).'
            : `${d.typeName} does not allow manual adjustments.`;
        byId('lb-carry-hint').textContent = Number(d.maxCarry) === 0
            ? `${d.typeName} has no carryover.`
            : `At most ${plural(d.maxCarry, 'day', 'days')} for ${d.typeName}.`;
        byId('lb-used-hint').textContent =
            `Already used: ${plural(d.used, 'day', 'days')} · Pending: ${plural(d.pending, 'day', 'days')}. The total cannot go below what is used.`;

        clearFormError();
        setSaving(false);
        updateTotal();
        formDialog.showModal();
        f.entitlement.focus();
    }

    function validate() {
        const d = editing;
        if (!wholeDays(f.entitlement.value, 365)) return ['Enter the entitlement as whole days from 0 to 365.', f.entitlement];
        if (!wholeDays(f.carry.value, 365)) return ['Enter the carryover as whole days.', f.carry];

        const carry = Number(f.carry.value);
        if (carry > Number(d.maxCarry) && carry > Number(d.carry)) {
            return [Number(d.maxCarry) === 0
                ? `${d.typeName} has no carryover, so the carryover must be 0.`
                : `${d.typeName} allows at most ${plural(d.maxCarry, 'day', 'days')} of carryover.`, f.carry];
        }

        if (f.adjust.value.trim() !== '' && !signedDays(f.adjust.value))
            return ['Enter the adjustment as a whole number from -365 to +365.', f.adjust];
        const adjust = adjustValue();
        if (d.allowAdjust !== 'true' && adjust !== 0 && adjust !== Number(d.adjust))
            return [`${d.typeName} does not allow manual adjustments, so the adjustment must be 0.`, f.adjust];

        const total = Number(f.entitlement.value) + carry + adjust;
        if (total < Number(d.used))
            return [`The new total (${plural(total, 'day', 'days')}) cannot be lower than the ${plural(d.used, 'day', 'days')} already used.`, f.entitlement];

        const reason = f.reason.value.trim();
        if (!reason) return ['Enter the reason for this change. It is kept in the Audit Log.', f.reason];
        if (reason.length > 500) return ['The reason can be at most 500 characters.', f.reason];
        return null;
    }

    form.addEventListener('submit', async event => {
        event.preventDefault();
        if (saving || !editing) return;

        const problem = validate();
        if (problem) { showFormError(problem[0], problem[1]); return; }

        clearFormError();
        setSaving(true);

        const result = await post(directory.dataset.updateUrl, {
            employeeId: editing.employee,
            leaveTypeId: editing.type,
            year: editing.year,
            entitlement: String(Number(f.entitlement.value)),
            carryover: String(Number(f.carry.value)),
            adjustment: String(adjustValue()),
            reason: f.reason.value.trim()
        });

        if (!result.ok) {
            setSaving(false);
            showFormError(result.message);
            if (result.status === 401 || result.status === 404) setTimeout(() => location.reload(), 2500);
            return;
        }

        reloadWithNotice(result.message);
    });

    formDialog.querySelectorAll('[data-lb-close]').forEach(button =>
        button.addEventListener('click', () => { if (!saving) formDialog.close(); }));
    formDialog.addEventListener('cancel', event => { if (saving) event.preventDefault(); });

    tbody.addEventListener('click', event => {
        const button = event.target.closest('[data-lb-action="edit"]');
        if (button && !button.disabled) openEdit(button.closest('tr'));
    });

    // ---------------------------------------------------------
    // Create missing balances
    // ---------------------------------------------------------
    const confirmDialog = byId('lb-confirm-dialog');
    const confirmButton = byId('lb-confirm-ok');
    let creating = false;

    byId('lb-create-button')?.addEventListener('click', () => {
        confirmButton.disabled = false;
        confirmDialog.showModal();
    });

    confirmButton?.addEventListener('click', async () => {
        if (creating) return;
        creating = true;
        confirmButton.disabled = true;

        const result = await post(directory.dataset.createUrl, { year: directory.dataset.year });
        creating = false;
        confirmDialog.close();

        if (!result.ok) {
            toast(result.message, true);
            if (result.status === 401) setTimeout(() => location.reload(), 2500);
            return;
        }
        reloadWithNotice(result.message);
    });

    confirmDialog?.querySelectorAll('[data-lb-close]').forEach(button =>
        button.addEventListener('click', () => { if (!creating) confirmDialog.close(); }));
    confirmDialog?.addEventListener('cancel', event => { if (creating) event.preventDefault(); });

    // ---------------------------------------------------------
    // Apply carryover (R58): the server works out every number again
    // ---------------------------------------------------------
    const carryDialog = byId('lb-carry-dialog');
    const carryButton = byId('lb-carry-ok');
    let carrying = false;

    byId('lb-carry-button')?.addEventListener('click', () => {
        carryButton.disabled = false;
        carryDialog.showModal();
    });

    carryButton?.addEventListener('click', async () => {
        if (carrying) return;
        carrying = true;
        carryButton.disabled = true;

        const result = await post(directory.dataset.carryUrl, { year: directory.dataset.year });
        carrying = false;
        carryDialog.close();

        if (!result.ok) {
            toast(result.message, true);
            if (result.status === 401) setTimeout(() => location.reload(), 2500);
            return;
        }
        reloadWithNotice(result.message);
    });

    carryDialog?.querySelectorAll('[data-lb-close]').forEach(button =>
        button.addEventListener('click', () => { if (!carrying) carryDialog.close(); }));
    carryDialog?.addEventListener('cancel', event => { if (carrying) event.preventDefault(); });
})();
