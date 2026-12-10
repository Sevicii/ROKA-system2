/* =========================================================
   ROKA – Admin "Audit Log"
   Place at: wwwroot/js/auditlog.js

   Everything the Audit Log page does in the browser: the event tabs (All Events / Decisions /
   Accounts / Coverage / Leave Credits), search, the Sort menu, the read-only View popup and the
   Export CSV link (it adds the selected tab and the search text to the address).
   The page never writes anything: the log is append-only and is filled by the server.
   The notification bell, the profile menu and the "saved" toast after a reload
   are handled by admin.js / Dashboard.js, like on the other Admin pages.
   The server repeats every check made here, so nothing in this file is a security rule.
   ========================================================= */
(() => {
    'use strict';

    const byId = id => document.getElementById(id);

    const directory = byId('al-directory');
    const tbody = byId('al-body');
    if (!directory || !tbody) return;

    const topSearch = byId('dash-search-input');          // the search box in the header
    const panelSearch = byId('al-search');                // the search box in the panel
    const emptyRow = byId('al-empty');
    const emptyText = byId('al-empty-text');
    const exportLink = byId('al-export');

    const allRows = () => [...tbody.querySelectorAll('tr[data-id]')];
    allRows().forEach((row, index) => { row.dataset.order = String(index); });

    // ---------------------------------------------------------
    // Tabs + search
    // ---------------------------------------------------------
    let filter = 'all';        // all | decisions | accounts | coverage | leave
    let term = '';

    const matchesFilter = row => filter === 'all' || row.dataset.tab === filter;

    function emptyMessage(total) {
        if (total === 0) return 'No audit entries have been recorded yet.';
        if (term) return 'No audit entries match this search.';
        return 'No audit entries match this view.';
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

        updateExportLink();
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

    document.querySelectorAll('[data-al-filter]').forEach(button => {
        button.addEventListener('click', () => {
            filter = button.dataset.alFilter;
            button.parentElement.querySelectorAll('button').forEach(b => {
                b.classList.toggle('is-active', b === button);
                b.setAttribute('aria-pressed', String(b === button));
            });
            applyFilters();
        });
    });

    // ---------------------------------------------------------
    // Export CSV: the file has what the selected tab and the search show, but from the whole log
    // (the table only holds the newest entries).
    // ---------------------------------------------------------
    const exportBase = directory.dataset.exportUrl || (exportLink ? exportLink.getAttribute('data-base') || '' : '');

    function updateExportLink() {
        if (!exportLink || !exportBase) return;
        const params = new URLSearchParams();
        if (filter !== 'all') params.set('category', filter);
        const q = term.trim();
        if (q) params.set('q', q);
        const query = params.toString();
        exportLink.setAttribute('href', query ? `${exportBase}?${query}` : exportBase);
    }

    // ---------------------------------------------------------
    // Sort menu
    // ---------------------------------------------------------
    const sortButton = byId('al-sort-button');
    const sortMenu = byId('al-sort-menu');

    const order = row => Number(row.dataset.order);
    const text = (row, key) => (row.dataset[key] || '').toLowerCase();

    const comparers = {
        default: (a, b) => order(a) - order(b),                       // the order the server sent: newest first
        oldest: (a, b) => order(b) - order(a),
        category: (a, b) => text(a, 'category').localeCompare(text(b, 'category')) || order(a) - order(b),
        actor: (a, b) => text(a, 'actor').localeCompare(text(b, 'actor')) || order(a) - order(b)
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

        sortMenu.querySelectorAll('[data-al-sort]').forEach(item => {
            item.addEventListener('click', () => {
                sortMenu.querySelectorAll('[data-al-sort]').forEach(i =>
                    i.setAttribute('aria-checked', String(i === item)));
                allRows().sort(comparers[item.dataset.alSort]).forEach(row => tbody.insertBefore(row, emptyRow));
                closeSort();
            });
        });
    }

    // ---------------------------------------------------------
    // View popup (read only)
    // ---------------------------------------------------------
    const viewDialog = byId('al-view-dialog');
    const changesBody = byId('al-view-changes');

    function parseChanges(raw) {
        try {
            const list = JSON.parse(raw || '[]');
            return Array.isArray(list) ? list : [];
        } catch {
            return [];
        }
    }

    function fillChanges(raw) {
        const changes = parseChanges(raw);
        const rows = changes.map(change => {
            const tr = document.createElement('tr');
            [change.field, change.before, change.after].forEach(value => {
                const td = document.createElement('td');
                td.textContent = value ?? '';      // textContent: nothing from the log is ever treated as HTML
                tr.appendChild(td);
            });
            return tr;
        });

        changesBody.replaceChildren(...rows);
        byId('al-view-changes-wrap').hidden = rows.length === 0;
    }

    function openView(row) {
        const d = row.dataset;

        byId('al-view-title').textContent = `Audit entry #${d.id}`;
        byId('al-view-when').textContent = d.when;
        byId('al-view-actor').textContent = d.actor;
        byId('al-view-category').textContent = d.category;
        byId('al-view-event').textContent = d.event;
        byId('al-view-target').textContent = d.target;
        byId('al-view-summary').textContent = d.summary;

        const reason = (d.reason || '').trim();
        byId('al-view-reason').textContent = reason;
        byId('al-view-reason-wrap').hidden = !reason;

        fillChanges(d.changes);
        viewDialog.showModal();
    }

    tbody.addEventListener('click', event => {
        const button = event.target.closest('[data-al-action="view"]');
        if (!button) return;
        openView(button.closest('tr'));
    });

    viewDialog.querySelectorAll('[data-al-close]').forEach(button =>
        button.addEventListener('click', () => viewDialog.close()));

    // Initial state
    applyFilters();
})();
