/* =========================================================
   ROKA – Admin pages (shared)
   Place at: wwwroot/js/admin.js

   Runs on every Admin page:
   - the "decision saved" toast that follows a page reload,
   - the notification bell,
   - on the dashboard, the header search: Enter opens the Admin Review Queue
     page with the search term filled in.
   Claiming and deciding requests lives in reviewqueue.js.
   (The profile menu is handled by Dashboard.js, like on the other pages.)
   ========================================================= */
(() => {
    'use strict';

    const byId = id => document.getElementById(id);

    const toastEl = byId('admin-toast');

    // The Admin Review Queue page, taken from the sidebar link so the route is defined once.
    // (An older layout still links to the dashboard table, so only a link to the page itself is used.)
    const navHref = byId('dash-nav-queue')?.getAttribute('href') || '';
    const queuePage = /reviewqueue\/?$/i.test(navHref) ? navHref : '/Admin/ReviewQueue';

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

    // A decision reloads the page, so the confirmation is passed through sessionStorage.
    try {
        const notice = sessionStorage.getItem('roka-admin-notice');
        if (notice) {
            sessionStorage.removeItem('roka-admin-notice');
            toast(notice);
        }
    } catch { /* storage can be blocked; the page still works */ }

    // ---------------------------------------------------------
    // Notification bell
    // ---------------------------------------------------------
    const bell = byId('dash-notification-button');
    if (bell) {
        const pending = Number(document.body.dataset.pendingCount || 0);
        const panel = document.createElement('div');
        panel.id = 'admin-notifications';
        panel.className = 'portal-notifications';
        panel.hidden = true;

        if (pending > 0) {
            const link = document.createElement('a');
            // On the Admin Review Queue page the link jumps to its table; everywhere else it opens that page.
            link.href = byId('rq-directory') ? '#rq-directory' : queuePage;
            link.className = 'admin-link';
            link.textContent = 'Open the review queue';
            panel.append(`${pending} request${pending === 1 ? '' : 's'} waiting for Admin review. `, link);
        } else {
            panel.textContent = 'Nothing is waiting for Admin review.';
        }

        bell.parentElement.append(panel);
        bell.setAttribute('aria-expanded', 'false');
        bell.setAttribute('aria-controls', panel.id);
        bell.addEventListener('click', () => {
            panel.hidden = !panel.hidden;
            bell.setAttribute('aria-expanded', String(!panel.hidden));
        });
        document.addEventListener('click', event => {
            if (!bell.contains(event.target) && !panel.contains(event.target)) {
                panel.hidden = true;
                bell.setAttribute('aria-expanded', 'false');
            }
        });
    }

    // ---------------------------------------------------------
    // Dashboard header search -> Admin Review Queue page
    // The dashboard lists only the newest requests, so a search there would miss most of them.
    // ---------------------------------------------------------
    const search = byId('dash-search-input');
    if (search && byId('admin-queue')) {
        search.addEventListener('keydown', event => {
            if (event.key !== 'Enter') return;
            event.preventDefault();
            const term = search.value.trim();
            if (!term) return;
            location.href = `${queuePage}?q=${encodeURIComponent(term)}`;
        });
    }
})();
