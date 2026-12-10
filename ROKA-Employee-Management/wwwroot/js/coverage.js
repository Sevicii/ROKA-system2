/* =========================================================
   ROKA – Admin "Team Coverage"
   Place at: wwwroot/js/coverage.js

   Everything the Team Coverage page does in the browser: the coverage filter, search, the sort
   menu, the Assign / Edit popup (choose a Manager, then confirm what will change) and the calls
   to AdminController (PreviewCoverage, SaveCoverage).
   The notification bell, the profile menu and the "saved" toast after a reload
   are handled by admin.js / Dashboard.js, like on the other Admin pages.
   The server repeats every check made here, so nothing in this file is a security rule.
   ========================================================= */
(() => {
    'use strict';

    const byId = id => document.getElementById(id);

    const directory = byId('cv-directory');
    const tbody = byId('cv-body');
    if (!directory || !tbody) return;

    const topSearch = byId('dash-search-input');          // the search box in the header
    const panelSearch = byId('cv-search');                // the search box in the panel
    const emptyRow = byId('cv-empty');
    const emptyText = byId('cv-empty-text');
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
    let filter = 'all';        // all | covered | uncovered | multi
    let term = '';

    const matchesFilter = row => {
        switch (filter) {
            case 'covered': return row.dataset.status === 'covered';
            case 'uncovered': return row.dataset.status === 'uncovered';
            case 'multi': return row.dataset.multi === 'true';
            default: return true;
        }
    };

    function applyFilters() {
        const rows = allRows();
        let visible = 0;

        rows.forEach(row => {
            const show = matchesFilter(row)
                && (!term || (row.dataset.search || row.textContent.toLowerCase()).includes(term));
            row.hidden = !show;
            if (show) visible++;
        });

        if (emptyRow) {
            emptyRow.hidden = visible !== 0;
            if (emptyText) {
                emptyText.textContent = rows.length === 0
                    ? 'No active departments yet.'
                    : 'No teams match this view.';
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

    document.querySelectorAll('[data-cv-filter]').forEach(button => {
        button.addEventListener('click', () => {
            filter = button.dataset.cvFilter;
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
    const sortButton = byId('cv-sort-button');
    const sortMenu = byId('cv-sort-menu');

    const original = (a, b) => Number(a.dataset.order) - Number(b.dataset.order);
    const byName = (a, b) => a.dataset.name.localeCompare(b.dataset.name);
    const comparers = {
        default: original,                                  // the order the server sent (uncovered teams first, then A-Z)
        name: byName,
        nameDesc: (a, b) => byName(b, a),
        staff: (a, b) => Number(b.dataset.staff) - Number(a.dataset.staff) || byName(a, b)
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

        sortMenu.querySelectorAll('[data-cv-sort]').forEach(item => {
            item.addEventListener('click', () => {
                sortMenu.querySelectorAll('[data-cv-sort]').forEach(i =>
                    i.setAttribute('aria-checked', String(i === item)));
                allRows().sort(comparers[item.dataset.cvSort]).forEach(row => tbody.insertBefore(row, emptyRow));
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
        const fallback = response.status === 404 ? 'That department no longer exists.' : 'Unable to save this change.';
        return {
            ok: response.ok,
            status: response.status,
            message: data.message || (response.ok ? 'Done.' : fallback),
            data
        };
    }

    // The page is rebuilt from the database after a change, so the cards and the rows stay true.
    function reloadWithNotice(message) {
        try { sessionStorage.setItem('roka-admin-notice', message); } catch { /* optional */ }
        location.reload();
    }

    // ---------------------------------------------------------
    // Assign / Edit popup
    // ---------------------------------------------------------
    const dialog = byId('cv-dialog');
    const form = byId('cv-form');
    const stepForm = byId('cv-step-form');
    const stepConfirm = byId('cv-step-confirm');
    const formError = byId('cv-form-error');
    const confirmError = byId('cv-confirm-error');
    const reviewButton = byId('cv-review');
    const confirmButton = byId('cv-confirm');
    const backButton = byId('cv-back');

    const departmentSelect = byId('cv-department');
    const managerSelect = byId('cv-manager');
    const reasonInput = byId('cv-reason');
    const currentNote = byId('cv-current');

    const CHOOSE = '__choose';      // the "Choose a Manager…" placeholder (an empty value means "no fallback")

    let lockedRow = null;           // set when the popup was opened from a row (the department cannot be changed)
    let busy = false;
    let pending = null;             // the change shown in step 2: { departmentId, fallbackManagerId, reason }

    const rowById = id => allRows().find(r => r.dataset.id === String(id)) ?? null;

    function showError(el, message, field) {
        el.textContent = message;
        el.hidden = false;
        if (field) {
            field.setAttribute('aria-invalid', 'true');
            field.focus();
        }
    }

    function clearErrors() {
        formError.hidden = true;
        confirmError.hidden = true;
        [departmentSelect, managerSelect, reasonInput].forEach(el => el.removeAttribute('aria-invalid'));
    }

    form.addEventListener('input', clearErrors);
    form.addEventListener('change', clearErrors);

    function setBusy(value) {
        busy = value;
        reviewButton.disabled = value;
        confirmButton.disabled = value;
        backButton.disabled = value;
    }

    let formTitle = 'Assign fallback Manager';

    function showStep(step) {
        stepForm.hidden = step !== 'form';
        stepConfirm.hidden = step !== 'confirm';
        byId('cv-dialog-title').textContent = step === 'confirm' ? 'Confirm coverage change' : formTitle;
    }

    // What the chosen department has today, and the Manager that should be pre-selected.
    function describeCurrent() {
        const row = rowById(departmentSelect.value);
        if (!row) { currentNote.textContent = ''; return; }

        const d = row.dataset;
        if (!d.fallbackId) {
            currentNote.textContent = 'Currently no fallback. Requests that need review wait in the Admin queue.';
        } else if (d.fallbackProblem) {
            currentNote.textContent = d.fallbackProblem;
        } else {
            currentNote.textContent = `Current fallback: ${d.fallbackLabel}.`;
        }
    }

    function preselectManager() {
        const row = rowById(departmentSelect.value);
        const wanted = row?.dataset.fallbackId ?? '';
        const exists = wanted && [...managerSelect.options].some(o => o.value === wanted);
        managerSelect.value = exists ? wanted : CHOOSE;
    }

    departmentSelect.addEventListener('change', () => {
        describeCurrent();
        preselectManager();
    });

    function openDialog(row) {
        lockedRow = row;
        pending = null;
        formTitle = row && row.dataset.status === 'covered'
            ? 'Edit fallback Manager'
            : 'Assign fallback Manager';

        clearErrors();
        setBusy(false);
        showStep('form');

        const firstUncovered = allRows().find(r => r.dataset.status === 'uncovered');
        const start = row ?? firstUncovered ?? null;

        byId('cv-form-intro').textContent = row
            ? row.dataset.name
            : 'Choose the team and the Manager who reviews its requests when the employee has no eligible direct Manager.';

        departmentSelect.value = start ? start.dataset.id : '';
        departmentSelect.disabled = !!row;          // opened from a row: the team is fixed
        reasonInput.value = '';

        describeCurrent();
        preselectManager();

        dialog.showModal();
        (row ? managerSelect : departmentSelect).focus();
    }

    byId('cv-assign-button')?.addEventListener('click', () => openDialog(null));

    tbody.addEventListener('click', event => {
        const button = event.target.closest('[data-cv-action]');
        if (!button || button.disabled) return;
        openDialog(button.closest('tr'));
    });

    // ---- Step 1: check, then ask the server what would change ----
    function readChoice() {
        const departmentId = departmentSelect.value;
        if (!departmentId) return { error: ['Choose a department.', departmentSelect] };
        if (managerSelect.value === CHOOSE)
            return { error: ['Choose a Manager, or choose "No fallback" to send this team to the Admin queue.', managerSelect] };
        if (reasonInput.value.trim().length > 500)
            return { error: ['The note can be at most 500 characters.', reasonInput] };

        return {
            value: {
                departmentId,
                fallbackManagerId: managerSelect.value,      // '' = no fallback
                reason: reasonInput.value.trim()
            }
        };
    }

    form.addEventListener('submit', async event => {
        event.preventDefault();
        if (busy || stepForm.hidden) return;

        const choice = readChoice();
        if (choice.error) { showError(formError, choice.error[0], choice.error[1]); return; }

        clearErrors();
        setBusy(true);
        const result = await post(directory.dataset.previewUrl, choice.value);
        setBusy(false);

        if (!result.ok) {
            showError(formError, result.message);
            if (result.status === 401 || result.status === 404) setTimeout(() => location.reload(), 2500);
            return;
        }

        pending = choice.value;
        byId('cv-confirm-title').textContent = result.data.message || '';

        const list = byId('cv-confirm-lines');
        list.replaceChildren(...(result.data.lines || []).map(text => {
            const li = document.createElement('li');
            li.textContent = text;
            return li;
        }));

        // Nothing to save when it is already the current setting.
        const noChange = !!result.data.noChange;
        confirmButton.hidden = noChange;

        showStep('confirm');
        (noChange ? backButton : confirmButton).focus();
    });

    // ---- Step 2: confirm or go back ----
    backButton.addEventListener('click', () => {
        if (busy) return;
        pending = null;
        clearErrors();
        showStep('form');
        (lockedRow ? managerSelect : departmentSelect).focus();
    });

    confirmButton.addEventListener('click', async () => {
        if (busy || !pending) return;

        confirmError.hidden = true;
        setBusy(true);
        const result = await post(directory.dataset.saveUrl, pending);

        if (!result.ok) {
            setBusy(false);
            showError(confirmError, result.message);
            // The Manager may have become unavailable meanwhile: go back so another one can be chosen.
            if (result.status === 409 || result.status === 400) { pending = null; confirmButton.disabled = true; backButton.focus(); }
            if (result.status === 401 || result.status === 404) setTimeout(() => location.reload(), 2500);
            return;
        }

        dialog.close();
        reloadWithNotice(result.message);
    });

    dialog.querySelectorAll('[data-cv-close]').forEach(button =>
        button.addEventListener('click', () => { if (!busy) dialog.close(); }));
    dialog.addEventListener('cancel', event => { if (busy) event.preventDefault(); });
})();
