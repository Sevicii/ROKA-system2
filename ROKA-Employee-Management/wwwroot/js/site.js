// Shared by every signed-in layout (_DashboardLayout and _AdminLayout).

// Access-denied notice (Views/Shared/_AccessDeniedToast.cshtml): shown once after someone
// opened a page for another role and was sent back to their own dashboard.
// It closes by itself after a few seconds, or with its x button.
// The same partial also shows one-time account notices (for example "Your password was changed.").
(() => {
    ['access-denied-toast', 'account-notice-toast'].forEach(id => {
        const toast = document.getElementById(id);
        if (!toast) return;

        const close = () => { toast.hidden = true; };
        toast.querySelector('[data-toast-close]')?.addEventListener('click', close);
        window.setTimeout(close, 8000);
    });
})();

// Leave request attachments (RequestService R10, AttachmentService R10 / R11).
// 1. Every request row with a file carries data-attachment-url. When a request dialog that has an
//    "Attachment" line ([data-attachment-slot]) opens, that line shows the download link of the row
//    the dialog was opened from, or stays hidden when the request has no file.
// 2. A file input marked [data-attachment-input] is checked as soon as a file is chosen (type and
//    5 MB), so the person hears about a wrong file before sending the form. The server checks again.
(() => {
    let lastRow = null;
    document.addEventListener('click', event => {
        const row = event.target.closest?.('tr[data-request-id], tr[data-id]');
        if (row) lastRow = row;
    }, true);

    function fill(slot) {
        const url = lastRow?.dataset.attachmentUrl;
        const link = slot.querySelector('[data-attachment-link]');
        slot.hidden = !url;
        if (link) link.href = url || '#';
    }

    document.querySelectorAll('[data-attachment-slot]').forEach(slot => {
        const dialog = slot.closest('dialog');
        if (!dialog) return;
        new MutationObserver(() => { if (dialog.open) fill(slot); })
            .observe(dialog, { attributes: true, attributeFilter: ['open'] });
    });

    const maxBytes = 5 * 1024 * 1024;
    const allowed = /\.(pdf|jpe?g|png)$/i;

    document.querySelectorAll('input[type="file"][data-attachment-input]').forEach(input => {
        const note = input.getAttribute('aria-describedby') ? document.getElementById(input.getAttribute('aria-describedby')) : null;
        const defaultNote = note?.textContent ?? '';
        // Custom file pickers hide the native box, so the chosen file's name is shown next to the button.
        const nameLabel = input.parentElement?.querySelector('[data-attachment-name]');
        const defaultName = nameLabel?.textContent ?? '';

        // A form reset empties the file box but keeps the custom error, so clear it as well.
        input.form?.addEventListener('reset', () => setTimeout(() => input.dispatchEvent(new Event('change')), 0));

        input.addEventListener('change', () => {
            const file = input.files?.[0];
            if (nameLabel) {
                nameLabel.textContent = file ? file.name : defaultName;
                nameLabel.classList.toggle('has-file', !!file);
            }
            let problem = '';
            if (file && !allowed.test(file.name)) problem = 'Attach a PDF, JPG or PNG file.';
            else if (file && file.size === 0) problem = 'The attached file is empty.';
            else if (file && file.size > maxBytes) problem = 'The attachment can be at most 5 MB.';

            input.setCustomValidity(problem);
            input.toggleAttribute('aria-invalid', !!problem);
            if (note) {
                note.textContent = problem || defaultNote;
                note.style.color = problem ? '#a72626' : '';      // both layouts, so no page stylesheet is needed
            }
            if (problem) input.reportValidity();
        });
    });
})();
