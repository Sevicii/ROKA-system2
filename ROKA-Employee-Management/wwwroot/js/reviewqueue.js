/* =========================================================
   ROKA – Admin "Admin Review Queue"
   Place at: wwwroot/js/reviewqueue.js

   Everything the Admin Review Queue page does in the browser: the five tabs, search, the sort menu,
   the read-only details popup and the Claim / Approve / Reject calls to AdminController.
   The dashboard only previews the newest requests and links here (?request=#LV-005 or ?q=term).
   The notification bell, the profile menu and the "decision saved" toast after a reload
   are handled by admin.js / Dashboard.js, like on the other Admin pages.
   The server repeats every check made here, so nothing in this file is a security rule.
   ========================================================= */
(() => {
    'use strict';

    const byId = id => document.getElementById(id);

    const directory = byId('rq-directory');
    const tbody = byId('rq-body');
    if (!directory || !tbody) return;

    const topSearch = byId('dash-search-input');          // the search box in the header
    const panelSearch = byId('rq-search');                // the search box in the panel
    const emptyRow = byId('rq-empty');
    const emptyText = byId('rq-empty-text');
    const toastEl = byId('admin-toast');

    const allRows = () => [...tbody.querySelectorAll('tr[data-id]')];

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
    // Tabs + search
    // ---------------------------------------------------------
    let tab = 'pending';      // pending | manager | uncovered | approved | rejected
    let term = '';

    const inTab = row => {
        const d = row.dataset;
        switch (tab) {
            case 'pending': return d.status === 'Pending';
            case 'manager': return d.status === 'Pending' && d.scope === 'manager';
            case 'uncovered': return d.status === 'Pending' && d.scope === 'uncovered';
            case 'approved': return d.status === 'Approved';
            case 'rejected': return d.status === 'Rejected';
            default: return true;
        }
    };

    const emptyMessages = {
        pending: 'No requests are waiting for Admin review.',
        manager: 'No Manager requests are waiting for Admin review.',
        uncovered: 'No requests from uncovered teams are waiting.',
        approved: 'No approved requests to show yet.',
        rejected: 'No rejected requests to show yet.'
    };

    function applyFilters() {
        let visible = 0;

        allRows().forEach(row => {
            const show = inTab(row) && (!term || (row.dataset.search || '').includes(term));
            row.hidden = !show;
            if (show) visible++;
        });

        if (emptyRow) {
            emptyRow.hidden = visible !== 0;
            if (emptyText) emptyText.textContent = term ? 'No requests match your search.' : emptyMessages[tab];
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

    document.querySelectorAll('[data-rq-tab]').forEach(button => {
        button.addEventListener('click', () => {
            tab = button.dataset.rqTab;
            button.parentElement.querySelectorAll('button').forEach(b => {
                b.classList.toggle('is-active', b === button);
                b.setAttribute('aria-pressed', String(b === button));
            });
            applyFilters();
        });
    });

    applyFilters();   // starts on "All Pending": decided rows are hidden until their tab is chosen

    // ---------------------------------------------------------
    // Sort menu
    // ---------------------------------------------------------
    const sortButton = byId('rq-sort-button');
    const sortMenu = byId('rq-sort-menu');

    const byTicks = (a, b) => {
        const diff = BigInt(a.dataset.sort) - BigInt(b.dataset.sort);
        return diff < 0n ? -1 : diff > 0n ? 1 : 0;
    };
    const comparers = {
        newest: (a, b) => byTicks(b, a),
        oldest: byTicks,
        requester: (a, b) => a.dataset.requester.localeCompare(b.dataset.requester) || byTicks(b, a),
        type: (a, b) => a.dataset.type.localeCompare(b.dataset.type) || byTicks(b, a)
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

        sortMenu.querySelectorAll('[data-rq-sort]').forEach(item => {
            item.addEventListener('click', () => {
                sortMenu.querySelectorAll('[data-rq-sort]').forEach(i =>
                    i.setAttribute('aria-checked', String(i === item)));
                allRows().sort(comparers[item.dataset.rqSort]).forEach(row => tbody.insertBefore(row, emptyRow));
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
        const fallback = response.status === 404 ? 'This request no longer exists.' : 'Unable to save this change.';
        return {
            ok: response.ok,
            status: response.status,
            message: data.message || (response.ok ? 'Done.' : fallback)
        };
    }

    // The page is rebuilt from the database after a decision, so the cards and the rows stay true.
    function reloadWithNotice(message) {
        try { sessionStorage.setItem('roka-admin-notice', message); } catch { /* optional */ }
        location.reload();
    }

    // ---------------------------------------------------------
    // Review popup: Claim & Review / Review & Decide
    // ---------------------------------------------------------
    const dialog = byId('rq-review-dialog');
    const remarks = byId('rq-review-remarks');
    const errorEl = byId('rq-review-error');
    const approveButton = byId('rq-review-approve');
    const rejectButton = byId('rq-review-reject');

    let currentRow = null;
    let busy = false;

    function setBusy(value) {
        busy = value;
        approveButton.disabled = value;
        rejectButton.disabled = value;
    }

    function showError(message) {
        errorEl.textContent = message;
        errorEl.hidden = false;
    }

    function clearError() {
        errorEl.hidden = true;
        remarks.setAttribute('aria-invalid', 'false');
    }

    function openReview(row) {
        const d = row.dataset;
        currentRow = row;
        byId('rq-review-title').textContent = `Review ${d.type.toLowerCase()} request`;
        byId('rq-review-summary').textContent = `${d.requester} · ${d.reason}`;
        byId('rq-review-id').textContent = d.id;
        byId('rq-review-type').textContent = d.type;
        byId('rq-review-requester').textContent = d.requester;
        byId('rq-review-dept').textContent = d.dept;
        byId('rq-review-route').textContent = d.route;
        byId('rq-review-details').textContent = d.details;
        byId('rq-review-reason').textContent = d.reason;
        remarks.value = '';
        clearError();
        setBusy(false);
        dialog.showModal();
        remarks.focus();
    }

    // After a successful claim the row becomes "Claimed by Me" without a reload.
    function markClaimed(row, button) {
        row.dataset.claim = 'me';
        row.dataset.search = (row.dataset.search || '').replace('unassigned (claimable)', 'claimed by me');
        row.querySelector('.rq-claim').textContent = 'Claimed by Me';

        button.dataset.rqAction = 'decide';
        button.className = 'rq-button rq-button--decide';
        button.textContent = 'Review & Decide';
        button.setAttribute('aria-label', `Review and decide ${row.dataset.id}`);
        button.disabled = false;
    }

    async function decide(decision) {
        if (busy || !currentRow) return;

        const text = remarks.value.trim();
        if (decision === 'Rejected' && !text) {
            remarks.setAttribute('aria-invalid', 'true');
            showError('Enter a reason for the rejection.');
            remarks.focus();
            return;
        }

        clearError();
        setBusy(true);
        const result = await post(directory.dataset.decisionUrl, {
            requestId: currentRow.dataset.id,
            decision,
            remarks: text
        });

        if (!result.ok) {
            setBusy(false);
            showError(result.message);
            // Already decided (409) or the login ended (401): show the current state.
            if (result.status === 409 || result.status === 401) setTimeout(() => location.reload(), 2500);
            return;
        }

        reloadWithNotice(result.message);
    }

    approveButton?.addEventListener('click', () => decide('Approved'));
    rejectButton?.addEventListener('click', () => decide('Rejected'));
    remarks?.addEventListener('input', clearError);

    // ---------------------------------------------------------
    // Details popup (View)
    // ---------------------------------------------------------
    const viewDialog = byId('rq-view-dialog');

    function show(id, value) { byId(id).textContent = value || '–'; }

    function openView(row) {
        const d = row.dataset;
        const decided = d.status !== 'Pending';

        byId('rq-view-title').textContent = `${d.type} request details`;
        byId('rq-view-summary').textContent = `${d.requester} · ${d.reason}`;
        show('rq-view-id', d.id);
        show('rq-view-type', d.type);
        show('rq-view-requester', d.requester);
        show('rq-view-dept', d.dept);
        show('rq-view-route', d.route);
        show('rq-view-details', d.details);
        show('rq-view-reason', d.reason);
        show('rq-view-submitted', d.submitted);
        show('rq-view-claim', row.querySelector('.rq-claim')?.textContent);

        byId('rq-view-by-wrap').hidden = !decided;
        byId('rq-view-on-wrap').hidden = !decided;
        byId('rq-view-remarks-wrap').hidden = !decided;
        byId('rq-view-final').hidden = !decided;
        if (decided) {
            show('rq-view-by', d.reviewer);
            show('rq-view-on', d.reviewed);
            byId('rq-view-remarks').textContent = d.remarks || 'No remarks.';
        }

        viewDialog.showModal();
    }

    // ---------------------------------------------------------
    // Row buttons
    // ---------------------------------------------------------
    tbody.addEventListener('click', async event => {
        const button = event.target.closest('[data-rq-action]');
        if (!button || busy) return;
        const row = button.closest('tr');
        const action = button.dataset.rqAction;

        if (action === 'view') {
            openView(row);
            return;
        }

        if (action === 'claim') {
            busy = true;
            button.disabled = true;
            const result = await post(directory.dataset.claimUrl, { requestId: row.dataset.id });
            busy = false;

            if (!result.ok) {
                button.disabled = false;
                toast(result.message, true);
                // Someone else got it first (409) or the login ended (401): show the current state.
                if (result.status === 409 || result.status === 401) setTimeout(() => location.reload(), 2000);
                return;
            }
            markClaimed(row, button);
            toast(result.message);
        }

        openReview(row);
    });

    // ---------------------------------------------------------
    // Closing the popups
    // ---------------------------------------------------------
    [dialog, viewDialog].forEach(d => {
        d?.querySelectorAll('[data-rq-close]').forEach(button =>
            button.addEventListener('click', () => { if (!busy) d.close(); }));
        d?.addEventListener('cancel', event => { if (busy) event.preventDefault(); });
    });

    // ---------------------------------------------------------
    // Links from the dashboard: ?request=%23LV-005 and ?q=mark
    // Opening a link only finds the row. It never claims or decides anything.
    // ---------------------------------------------------------
    (function openFromLink() {
        const params = new URLSearchParams(location.search);
        const wantedTerm = (params.get('q') || '').trim();
        const wantedRaw = (params.get('request') || '').trim();
        if (!wantedTerm && !wantedRaw) return;

        // The address is cleaned up, so a reload (for example after a decision) does not repeat this.
        try { history.replaceState(null, '', location.pathname + location.hash); } catch { /* optional */ }

        if (wantedTerm && !wantedRaw) {
            setTerm(wantedTerm, null);
            return;
        }

        const wanted = (wantedRaw.startsWith('#') ? wantedRaw : '#' + wantedRaw).toLowerCase();
        const row = allRows().find(r => (r.dataset.id || '').toLowerCase() === wanted);
        if (!row) {
            toast(`${wantedRaw.replace(/^#?/, '#')} is no longer in the queue. It may have been decided already.`, true);
            return;
        }

        // Show the row: drop the search, then switch to the tab of its status if it is still hidden.
        setTerm('', null);
        if (row.hidden) {
            const tabName = row.dataset.status === 'Approved' ? 'approved'
                : row.dataset.status === 'Rejected' ? 'rejected' : 'pending';
            document.querySelector(`[data-rq-tab="${tabName}"]`)?.click();
        }

        const reduce = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
        row.scrollIntoView({ block: 'center', behavior: reduce ? 'auto' : 'smooth' });
        row.classList.add('rq-row--focus');
        row.querySelector('[data-rq-action]')?.focus({ preventScroll: true });
        setTimeout(() => row.classList.remove('rq-row--focus'), 3200);
    })();
})();
