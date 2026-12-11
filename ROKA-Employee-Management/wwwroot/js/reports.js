/* =========================================================
   ROKA – Reports (Admin "Reports" and Manager "Team Report")
   Place at: wwwroot/js/reports.js

   The filters are a plain GET form handled by the server, so the page works without this file.
   This file only lets the header search box narrow the request table, and keeps "To" from
   being set before "From" in the date pickers.
   ========================================================= */
(() => {
    'use strict';

    const byId = id => document.getElementById(id);
    const table = byId('rp-rows');
    const search = byId('dash-search-input');
    const empty = byId('rp-rows-empty');

    if (table && search) {
        const rows = [...table.querySelectorAll('tbody tr[data-search]')];
        search.addEventListener('input', () => {
            const term = search.value.trim().toLowerCase();
            let visible = 0;
            rows.forEach(row => {
                row.hidden = !!term && !row.dataset.search.includes(term);
                if (!row.hidden) visible++;
            });
            if (empty) empty.hidden = visible !== 0;
        });
    }

    const from = byId('rp-from');
    const to = byId('rp-to');
    if (from && to) {
        const sync = () => { to.min = from.value || ''; };
        from.addEventListener('change', sync);
        sync();
    }
})();
