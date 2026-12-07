(() => {
    'use strict';
    const byId = id => document.getElementById(id);
    const body = byId('manager-table-body') || byId('dash-table-body');
    let type = '', status = '';
    const search = byId('dash-search-input');
    function filter() {
        if (!body) return;
        let count = 0;
        const term = (search?.value || '').trim().toLowerCase();
        body.querySelectorAll('tr[data-request-id]').forEach(row => {
            row.hidden = !!((type && row.dataset.type !== type) || (status && row.dataset.status !== status) || (term && !row.textContent.toLowerCase().includes(term)));
            if (!row.hidden) count++;
        });
        const empty = body.querySelector('.portal-empty');
        if (empty) empty.hidden = count !== 0;
    }
    search?.addEventListener('input', filter);
    document.querySelectorAll('[data-filter-type],[data-filter-status]').forEach(button => button.addEventListener('click', () => {
        if ('filterType' in button.dataset) type = button.dataset.filterType;
        else status = button.dataset.filterStatus;
        button.parentElement.querySelectorAll('button').forEach(b => { b.classList.toggle('is-active', b === button); b.setAttribute('aria-pressed', String(b === button)); });
        filter();
    }));
    document.querySelector('.portal-sort')?.addEventListener('change', event => {
        const ascending = event.target.value === 'oldest';
        [...body.querySelectorAll('tr[data-request-id]')].sort((a, b) => {
            const delta = Number(a.dataset.sort) - Number(b.dataset.sort);
            return ascending ? delta : -delta;
        }).forEach(row => body.append(row));
    });
    const requestForm = byId('new-request-form');
    function calculate() {
        const leave = requestForm.dataset.kind === 'Leave';
        const a = byId('Input_Start').value, b = byId('Input_End').value;
        const duration = byId('calculated-duration');
        const allowance = byId('calculated-allowance');
        if (allowance) allowance.textContent = '—';
        if (!a || !b) { duration.textContent = 'Select dates to calculate duration.'; return; }
        // datetime-local represents wall-clock time. UTC parsing avoids DST changing minute totals.
        const start = Date.parse(leave ? a + 'T00:00:00Z' : a + 'Z');
        const end = Date.parse(leave ? b + 'T00:00:00Z' : b + 'Z');
        if (!Number.isFinite(start) || !Number.isFinite(end) || end < start || (!leave && end === start)) {
            duration.textContent = 'Enter a valid start and end range.'; return;
        }
        const minutes = Math.round((end - start) / 60000);
        const days = Math.round(minutes / 1440) + 1;
        duration.textContent = leave ? `Calculated Duration: ${days} ${days === 1 ? 'Day' : 'Days'}` : `Calculated Duration: ${Math.floor(minutes / 60)} hrs ${minutes % 60} mins (${minutes} mins)`;
        if (allowance) allowance.textContent = new Intl.NumberFormat('en-PH', {style:'currency',currency:'PHP'}).format(days * Number(requestForm.dataset.wage));
    }
    if (requestForm) {
        requestForm.addEventListener('input', calculate);
        requestForm.addEventListener('reset', () => setTimeout(calculate, 0));
        requestForm.addEventListener('submit', event => {
            const reason = byId('Input_Reason');
            reason.setCustomValidity(reason.value.trim() ? '' : 'Enter a reason.');
            if (!requestForm.reportValidity()) event.preventDefault();
        });
        byId('Input_Reason').addEventListener('input', event => event.target.setCustomValidity(''));
        calculate();
    }
    const notificationButton = byId('dash-notification-button');
    if (notificationButton) {
        const panel = document.createElement('div'); panel.className = 'portal-notifications'; panel.hidden = true; panel.id = 'portal-notifications';
        panel.textContent = 'Check Request History for your latest request status and reviewer remarks.';
        notificationButton.parentElement.append(panel); notificationButton.setAttribute('aria-expanded','false'); notificationButton.setAttribute('aria-controls',panel.id);
        notificationButton.addEventListener('click', () => { panel.hidden = !panel.hidden; notificationButton.setAttribute('aria-expanded',String(!panel.hidden)); });
        document.addEventListener('click', event => { if (!notificationButton.contains(event.target) && !panel.contains(event.target)) { panel.hidden = true; notificationButton.setAttribute('aria-expanded','false'); } });
    }
    const dialog = byId('review-dialog');
    if (!dialog) return;
    let currentRow, decision, busy = false;
    const reason = byId('rejection-reason'), submit = byId('review-submit'), error = byId('review-error');
    function validate(showError) {
        const valid = decision !== 'Rejected' || reason.value.trim().length > 0;
        submit.disabled = busy || !valid;
        reason.setAttribute('aria-invalid',String(showError && !valid));
        if (showError && !valid) { error.hidden = false; error.textContent = 'Enter a nonblank rejection reason to continue.'; }
        else { error.hidden = true; }
        return valid;
    }
    body.addEventListener('click', event => {
        const button = event.target.closest('[data-review]'); if (!button) return;
        currentRow = button.closest('tr'); const r = currentRow.dataset;
        decision = button.dataset.review === 'approve' ? 'Approved' : button.dataset.review === 'reject' ? 'Rejected' : '';
        byId('review-title').textContent = decision ? `${decision === 'Approved' ? 'Approve' : 'Reject'} ${r.type.toLowerCase()} request` : 'Request details';
        byId('review-summary').textContent = `${r.employee} · ${r.reason}`;
        byId('review-id').textContent = r.requestId; byId('review-status').textContent = r.status;
        byId('review-dates').textContent = r.date; byId('review-reason').textContent = r.reason;
        byId('review-remarks').textContent = r.remarks || 'No review remarks yet.';
        byId('review-details').hidden = decision === 'Rejected';
        byId('rejection-field').hidden = decision !== 'Rejected'; reason.value = '';
        submit.hidden = !decision; submit.textContent = decision === 'Rejected' ? 'Reject request' : 'Approve request';
        submit.classList.toggle('dash-button--danger',decision === 'Rejected');
        validate(false); dialog.showModal(); if (decision === 'Rejected') reason.focus();
    });
    reason.addEventListener('input', () => validate(false)); reason.addEventListener('blur', () => validate(true));
    dialog.querySelectorAll('[data-review-close]').forEach(button => button.addEventListener('click', () => { if (!busy) dialog.close(); }));
    dialog.addEventListener('cancel', event => { if (busy) event.preventDefault(); });
    byId('review-form').addEventListener('submit', async event => {
        event.preventDefault(); if (busy || !decision || !validate(true)) return;
        busy = true; submit.disabled = true;
        try {
            const token = document.querySelector('input[name="__RequestVerificationToken"]').value;
            const response = await fetch(document.querySelector('[data-decision-url]').dataset.decisionUrl, {
                method:'POST', headers:{'Content-Type':'application/x-www-form-urlencoded','RequestVerificationToken':token},
                body:new URLSearchParams({requestId:currentRow.dataset.requestId,decision,remarks:reason.value.trim()})
            });
            const data = await response.json(); if (!response.ok) throw new Error(data.message || 'Unable to save this decision.');
            sessionStorage.setItem('roka-review-notice',data.message); location.reload();
        } catch (ex) { error.textContent = ex.message; error.hidden = false; busy = false; submit.disabled = false; }
    });
    const notice = sessionStorage.getItem('roka-review-notice');
    if (notice) { sessionStorage.removeItem('roka-review-notice'); const toast = byId('portal-toast'); toast.textContent = notice; toast.hidden = false; setTimeout(() => toast.hidden = true, 5000); }
})();
