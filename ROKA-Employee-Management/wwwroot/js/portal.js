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
    // The bell panel for Employee / Manager pages. On the Admin layout (Request History) admin.js adds its own.
    const notificationButton = byId('dash-notification-button');
    if (notificationButton && !document.querySelector('.dash-shell--admin')) {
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
        byId('review-employee').textContent = r.employee;
        byId('review-id').textContent = r.requestId; byId('review-status').textContent = r.status;
        byId('review-dates').textContent = r.date; byId('review-reason').textContent = r.reason;
        byId('review-remarks').textContent = r.remarks || 'No review remarks yet.';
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
