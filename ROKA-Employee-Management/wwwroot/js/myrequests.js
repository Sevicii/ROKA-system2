/* =========================================================
   ROKA – Admin "My Requests"
   Place at: wwwroot/js/myrequests.js

   Everything the My Requests page does in the browser: the status tabs (Pending / Approved /
   Rejected / All), search, the Sort menu, the View popup (details + tracker) and the New Request
   popup that calls AdminController.CreateMyRequest.
   The notification bell, the profile menu and the "saved" toast after a reload
   are handled by admin.js / Dashboard.js, like on the other Admin pages.
   The server repeats every check made here, so nothing in this file is a security rule.
   ========================================================= */
(() => {
    'use strict';

    const byId = id => document.getElementById(id);

    const directory = byId('mr-directory');
    const tbody = byId('mr-body');
    if (!directory || !tbody) return;

    const topSearch = byId('dash-search-input');          // the search box in the header
    const emptyRow = byId('mr-empty');
    const emptyText = byId('mr-empty-text');

    const allRows = () => [...tbody.querySelectorAll('tr[data-id]')];
    allRows().forEach((row, index) => { row.dataset.order = String(index); });

    // ---------------------------------------------------------
    // Status tabs + search
    // ---------------------------------------------------------
    let filter = 'pending';        // pending | approved | rejected | all
    let term = '';

    const matchesFilter = row => filter === 'all' || row.dataset.status === filter;

    function emptyMessage(total) {
        if (total === 0) return 'You have not filed any requests yet. Use New Request to file one.';
        if (term) return 'No requests match this search.';
        switch (filter) {
            case 'pending': return 'You have no pending requests.';
            case 'approved': return 'You have no approved requests.';
            case 'rejected': return 'You have no rejected requests.';
            default: return 'No requests match this view.';
        }
    }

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
            if (emptyText) emptyText.textContent = emptyMessage(rows.length);
        }
    }

    function setTerm(value) {
        term = value.trim().toLowerCase();
        applyFilters();
    }

    if (topSearch) {
        topSearch.addEventListener('input', () => setTerm(topSearch.value));
        topSearch.addEventListener('keydown', event => {
            if (event.key === 'Escape' && topSearch.value) {
                event.preventDefault();
                topSearch.value = '';
                setTerm('');
            }
        });
    }

    document.querySelectorAll('[data-mr-filter]').forEach(button => {
        button.addEventListener('click', () => {
            filter = button.dataset.mrFilter;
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
    const sortButton = byId('mr-sort-button');
    const sortMenu = byId('mr-sort-menu');

    const STATUS_ORDER = { pending: 0, approved: 1, rejected: 2 };
    const order = row => Number(row.dataset.order);

    const comparers = {
        default: (a, b) => order(a) - order(b),                       // the order the server sent: newest first
        oldest: (a, b) => order(b) - order(a),
        type: (a, b) => a.dataset.type.localeCompare(b.dataset.type) || order(a) - order(b),
        status: (a, b) => (STATUS_ORDER[a.dataset.status] ?? 9) - (STATUS_ORDER[b.dataset.status] ?? 9)
            || order(a) - order(b)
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

        sortMenu.querySelectorAll('[data-mr-sort]').forEach(item => {
            item.addEventListener('click', () => {
                sortMenu.querySelectorAll('[data-mr-sort]').forEach(i =>
                    i.setAttribute('aria-checked', String(i === item)));
                allRows().sort(comparers[item.dataset.mrSort]).forEach(row => tbody.insertBefore(row, emptyRow));
                closeSort();
            });
        });
    }

    // ---------------------------------------------------------
    // Talking to the server
    // ---------------------------------------------------------
    const antiForgeryToken = () =>
        document.querySelector('input[name="__RequestVerificationToken"]')?.value ?? '';

    function toFormData(values) {
        const data = new FormData();
        Object.entries(values).forEach(([key, value]) => data.append(key, value));
        return data;
    }

    async function post(url, values) {
        const hasFile = Object.values(values).some(value => value instanceof File);
        let response;
        try {
            response = await fetch(url, {
                method: 'POST',
                // A file goes as multipart (the browser sets the boundary); everything else url-encoded.
                headers: hasFile
                    ? { 'RequestVerificationToken': antiForgeryToken() }
                    : { 'Content-Type': 'application/x-www-form-urlencoded', 'RequestVerificationToken': antiForgeryToken() },
                body: hasFile ? toFormData(values) : new URLSearchParams(values)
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
            message: data.message || (response.ok ? 'Done.' : 'Unable to file this request.'),
            data
        };
    }

    // The page is rebuilt from the database after filing, so the cards and the rows stay true.
    function reloadWithNotice(message) {
        try { sessionStorage.setItem('roka-admin-notice', message); } catch { /* optional */ }
        location.reload();
    }

    // ---------------------------------------------------------
    // View popup (read-only details + tracker)
    // ---------------------------------------------------------
    const viewDialog = byId('mr-view-dialog');
    const tracker = byId('mr-tracker');

    const CHECK = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="m5 12.5 4.5 4.5L19 7.5" fill="none" stroke="currentColor" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round"/></svg>';
    const CROSS = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M7 7l10 10M17 7 7 17" fill="none" stroke="currentColor" stroke-width="2.6" stroke-linecap="round"/></svg>';

    function trackerStep(state, label, meta, icon) {
        const li = document.createElement('li');
        li.className = `mr-tracker-step mr-tracker-step--${state}`;
        if (state === 'current') li.setAttribute('aria-current', 'step');

        const dot = document.createElement('span');
        dot.className = 'mr-tracker-dot';
        dot.innerHTML = icon || '';

        const name = document.createElement('span');
        name.className = 'mr-tracker-label';
        name.textContent = label;

        const note = document.createElement('span');
        note.className = 'mr-tracker-meta';
        note.textContent = meta || '';

        li.append(dot, name, note);
        return li;
    }

    function fillTracker(d) {
        const decided = d.status !== 'pending';
        const steps = [trackerStep('done', 'Submitted', d.submitted, CHECK)];

        if (!decided) {
            steps.push(trackerStep('current', 'Under review', d.reviewerLabel, ''));
            steps.push(trackerStep('upcoming', 'Decision', '', ''));
        } else {
            steps.push(trackerStep('done', 'Reviewed', d.reviewedBy, CHECK));
            steps.push(d.status === 'approved'
                ? trackerStep('done', 'Approved', d.reviewedOn, CHECK)
                : trackerStep('rejected', 'Rejected', d.reviewedOn, CROSS));
        }

        tracker.replaceChildren(...steps);
    }

    function openView(row) {
        const d = row.dataset;
        const decided = d.status !== 'pending';

        byId('mr-view-id').textContent = d.id;
        byId('mr-view-type').textContent = d.leaveType ? `${d.type} · ${d.leaveType}` : d.type;
        byId('mr-view-date').textContent = d.date;
        byId('mr-view-submitted').textContent = d.submitted;
        byId('mr-view-reason').textContent = d.reason;

        const pill = document.createElement('span');
        pill.className = `mr-status mr-status--${d.status}`;
        pill.textContent = row.querySelector('.mr-status')?.textContent ?? d.status;
        byId('mr-view-status').replaceChildren(pill);

        byId('mr-view-reviewer-term').textContent = decided ? 'Decided by' : 'Reviewer';
        byId('mr-view-reviewer').textContent = decided
            ? (d.reviewedBy || '—') + (d.reviewedOn ? ` · ${d.reviewedOn}` : '')
            : d.reviewerLabel;

        const remarks = (d.remarks || '').trim();
        byId('mr-view-remarks').textContent = remarks;
        byId('mr-view-remarks-wrap').hidden = !decided || !remarks;

        fillTracker(d);
        viewDialog.showModal();
    }

    tbody.addEventListener('click', event => {
        const button = event.target.closest('[data-mr-action="view"]');
        if (!button) return;
        openView(button.closest('tr'));
    });

    viewDialog.querySelectorAll('[data-mr-close]').forEach(button =>
        button.addEventListener('click', () => viewDialog.close()));

    // ---------------------------------------------------------
    // New Request popup
    // ---------------------------------------------------------
    const dialog = byId('mr-new-dialog');
    const form = byId('mr-form');
    const formError = byId('mr-form-error');
    const submitButton = byId('mr-submit');

    const typeSelect = byId('mr-type');
    const leaveWrap = byId('mr-leave-wrap');
    const leaveSelect = byId('mr-leave-type');
    const startInput = byId('mr-start');
    const endInput = byId('mr-end');
    const startLabel = byId('mr-start-label');
    const endLabel = byId('mr-end-label');
    const reasonInput = byId('mr-reason');
    const attachmentWrap = byId('mr-attachment-wrap');
    const attachmentInput = byId('mr-attachment');
    const estimate = byId('mr-estimate');

    const minDate = dialog.dataset.minDate || '';
    const minDateTime = dialog.dataset.minDatetime || '';

    let busy = false;

    const isLeave = () => typeSelect.value === 'Leave';

    // Leave is booked by whole days; overtime and undertime by date and time.
    function applyType() {
        const leave = isLeave();
        leaveWrap.hidden = !leave;
        if (attachmentWrap) attachmentWrap.hidden = !leave;      // attachments are for leave only (R10)

        const kind = leave ? 'date' : 'datetime-local';
        const min = leave ? minDate : minDateTime;
        [startInput, endInput].forEach(input => {
            input.type = kind;
            input.min = min;
            input.value = '';
        });

        if (leave) {
            startLabel.textContent = 'Start date';
            endLabel.textContent = 'End date';
        } else if (typeSelect.value === 'Overtime') {
            startLabel.textContent = 'Start date & time';
            endLabel.textContent = 'End date & time';
        } else {
            startLabel.textContent = 'Absence start date & time';
            endLabel.textContent = 'Absence end date & time';
        }

        updateEstimate();
    }

    const toDate = value => {
        if (!value) return null;
        const d = new Date(value.length === 10 ? `${value}T00:00` : value);
        return Number.isNaN(d.getTime()) ? null : d;
    };

    function updateEstimate() {
        const start = toDate(startInput.value);
        const end = toDate(endInput.value);

        if (!start || !end) {
            estimate.textContent = isLeave()
                ? 'Select dates to calculate the duration.'
                : 'Select the start and end to calculate the duration.';
            return;
        }

        if (isLeave()) {
            const days = Math.round((end - start) / 86400000) + 1;
            estimate.replaceChildren(
                'Duration: ',
                strong(days >= 1 ? `${days} ${days === 1 ? 'day' : 'days'}` : '—'));
        } else {
            const hours = (end - start) / 3600000;
            estimate.replaceChildren(
                'Duration: ',
                strong(hours > 0 ? `${Math.round(hours * 100) / 100} ${hours === 1 ? 'hr' : 'hrs'}` : '—'));
        }
    }

    function strong(text) {
        const el = document.createElement('strong');
        el.textContent = text;
        return el;
    }

    function showError(message, field) {
        formError.textContent = message;
        formError.hidden = false;
        if (field) {
            field.setAttribute('aria-invalid', 'true');
            field.focus();
        }
    }

    function clearErrors() {
        formError.hidden = true;
        [typeSelect, leaveSelect, startInput, endInput, reasonInput].forEach(el => el.removeAttribute('aria-invalid'));
    }

    function setBusy(value) {
        busy = value;
        submitButton.disabled = value;
    }

    typeSelect.addEventListener('change', () => { clearErrors(); applyType(); });
    [startInput, endInput].forEach(input => input.addEventListener('input', updateEstimate));
    form.addEventListener('input', clearErrors);
    form.addEventListener('change', clearErrors);

    function openNew() {
        clearErrors();
        setBusy(false);
        typeSelect.value = 'Leave';
        leaveSelect.value = '';
        reasonInput.value = '';
        if (attachmentInput) { attachmentInput.value = ''; attachmentInput.dispatchEvent(new Event('change')); }
        applyType();
        dialog.showModal();
        typeSelect.focus();
    }

    byId('mr-new-button')?.addEventListener('click', openNew);

    // The same checks as RequestService (R2, R3, R4, R9), so most mistakes are caught before the call.
    function readValues() {
        const type = typeSelect.value;
        const reason = reasonInput.value.trim();

        if (type === 'Leave' && !leaveSelect.value)
            return { error: ['Choose a leave type.', leaveSelect] };

        const start = toDate(startInput.value);
        const end = toDate(endInput.value);

        if (!start) return { error: [isLeave() ? 'Enter a start date.' : 'Enter a start date and time.', startInput] };
        if (!end) return { error: [isLeave() ? 'Enter an end date.' : 'Enter an end date and time.', endInput] };

        if (type === 'Leave') {
            if (end < start) return { error: ['The end date cannot be before the start date.', endInput] };
            if (end.getFullYear() !== start.getFullYear())
                return { error: ['A leave request must stay within one calendar year. File one request up to Dec 31 and another from Jan 1.', endInput] };
            if (minDate && startInput.value < minDate) return { error: ['The start date cannot be in the past.', startInput] };
        } else {
            if (end <= start) return { error: ['The end time must be after the start time.', endInput] };
            if (minDateTime && startInput.value < minDateTime) return { error: ['The start time cannot be in the past.', startInput] };
        }

        if (!reason) return { error: ['Enter a reason.', reasonInput] };
        if (reason.length > 1000) return { error: ['The reason can be at most 1000 characters.', reasonInput] };

        const file = type === 'Leave' ? attachmentInput?.files?.[0] : null;
        if (file) {
            if (!/\.(pdf|jpe?g|png)$/i.test(file.name)) return { error: ['Attach a PDF, JPG or PNG file.', attachmentInput] };
            if (file.size === 0) return { error: ['The attached file is empty.', attachmentInput] };
            if (file.size > 5 * 1024 * 1024) return { error: ['The attachment can be at most 5 MB.', attachmentInput] };
        }

        const values = { type, start: startInput.value, end: endInput.value, reason };
        if (type === 'Leave') values.leaveTypeId = leaveSelect.value;
        if (file) values.attachment = file;
        return { value: values };
    }

    form.addEventListener('submit', async event => {
        event.preventDefault();
        if (busy) return;

        const result = readValues();
        if (result.error) { showError(result.error[0], result.error[1]); return; }

        clearErrors();
        setBusy(true);
        const response = await post(directory.dataset.createUrl, result.value);

        if (!response.ok) {
            setBusy(false);
            showError(response.message);
            if (response.status === 401 || response.status === 404) setTimeout(() => location.reload(), 2500);
            return;
        }

        dialog.close();
        reloadWithNotice(response.message);
    });

    dialog.querySelectorAll('[data-mr-close]').forEach(button =>
        button.addEventListener('click', () => { if (!busy) dialog.close(); }));
    dialog.addEventListener('cancel', event => { if (busy) event.preventDefault(); });

    // Initial state
    applyFilters();
})();
