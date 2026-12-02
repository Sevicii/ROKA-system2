/* =========================================================
   ROKA – Leave Requests page
   Place at: wwwroot/js/leave-requests.js
   - Live duration / allowance / remaining-days preview
   - Submit a new application, or edit a pending one (the form switches to "edit mode")
   - Row actions: View (details + tracker + attachment), Edit, Delete
   Every element is looked up by the same id used in the view.
   (The profile menu is handled by dashboard.js, which every employee page loads.)
   ========================================================= */
(function () {
    "use strict";

    function byId(id) { return document.getElementById(id); }

    var form = byId("lv-form");
    if (!form) return;

    /* ---------- elements ---------- */
    var panel = byId("lv-form-panel");
    var titleEl = byId("lv-form-title");
    var formError = byId("lv-form-error");
    var requestIdInput = byId("lv-request-id");
    var typeSelect = byId("lv-type");
    var startInput = byId("lv-start");
    var endInput = byId("lv-end");
    var reasonInput = byId("lv-reason");
    var fileInput = byId("lv-attachment");
    var fileText = byId("lv-file-text");
    var submitButton = byId("lv-submit");
    var cancelButton = byId("lv-cancel");
    var durationEl = byId("lv-duration");
    var remainingEl = byId("lv-remaining");
    var allowanceEl = byId("lv-allowance");
    var rateEl = byId("lv-rate");
    var toastEl = byId("dash-toast");

    var DAILY_RATE = parseFloat(form.getAttribute("data-daily-rate")) || 0;
    var DEFAULT_TITLE = titleEl.textContent;
    var DEFAULT_SUBMIT = submitButton.textContent;
    var DEFAULT_FILE_TEXT = fileText.textContent;
    var MAX_FILE_BYTES = 5 * 1024 * 1024;
    var FILE_PATTERN = /\.(pdf|jpe?g|png)$/i;

    var editing = null;   // { code, typeId, days } while a pending request is being edited

    /* ---------- small helpers ---------- */
    function fmt(n) { return String(Math.round(n * 100) / 100); }
    function plural(n) { return n === 1 ? "day" : "days"; }
    function peso(n) {
        return "₱" + n.toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    }

    function pad(n) { return (n < 10 ? "0" : "") + n; }
    function toIso(date) { return date.getFullYear() + "-" + pad(date.getMonth() + 1) + "-" + pad(date.getDate()); }
    var TODAY = toIso(new Date());

    function parseDate(value) {
        if (!value) return null;
        var p = value.split("-");
        return new Date(Number(p[0]), Number(p[1]) - 1, Number(p[2]));
    }

    // Calendar days, both ends included. KEEP IN SYNC with LeaveCalculator.CountDays (C#).
    function countDays(start, end) {
        return Math.round((end - start) / 86400000) + 1;
    }

    function token() {
        var input = form.querySelector('input[name="__RequestVerificationToken"]');
        return input ? input.value : "";
    }

    function post(url, body, isFormData) {
        var headers = { "RequestVerificationToken": token() };
        if (!isFormData) headers["Content-Type"] = "application/x-www-form-urlencoded";

        return fetch(url, { method: "POST", credentials: "same-origin", headers: headers, body: body })
            .then(function (response) {
                return response.json().catch(function () { return {}; }).then(function (json) {
                    if (!response.ok) {
                        var error = new Error(json.message || "Something went wrong. Please try again.");
                        error.status = response.status;
                        error.errors = json.errors || null;
                        throw error;
                    }
                    return json;
                });
            });
    }

    var toastTimer = null;
    function toast(message, isError) {
        toastEl.textContent = message;
        toastEl.classList.toggle("dash-toast--error", !!isError);
        toastEl.hidden = false;
        window.clearTimeout(toastTimer);
        toastTimer = window.setTimeout(function () { toastEl.hidden = true; }, 3500);
    }

    // A message saved by the server before the page reloaded (e.g. "Request submitted").
    if (!toastEl.hidden) toast(toastEl.textContent.trim());

    // 409 = the manager already decided this request: reload so the page shows its real status.
    function reloadIfConflict(error) {
        if (error && error.status === 409) window.setTimeout(function () { window.location.reload(); }, 1800);
    }

    /* =========================================================
       Balances (read from the cards at the top of the page)
       ========================================================= */
    var balances = {};
    Array.prototype.forEach.call(document.querySelectorAll(".lv-card[data-type-id]"), function (card) {
        balances[card.getAttribute("data-type-id")] = {
            name: card.querySelector(".lv-card-name").textContent.trim(),
            available: parseFloat(card.getAttribute("data-available")) || 0,
            total: parseFloat(card.getAttribute("data-total")) || 0
        };
    });

    // While editing, the request's own held days are given back before checking.
    function availableFor(typeId) {
        var b = balances[typeId];
        if (!b) return 0;
        var back = editing && String(editing.typeId) === String(typeId) ? editing.days : 0;
        return b.available + back;
    }

    /* =========================================================
       Field errors
       ========================================================= */
    var FIELDS = {
        leaveTypeId: { input: typeSelect, error: byId("lv-error-type") },
        startDate: { input: startInput, error: byId("lv-error-start") },
        endDate: { input: endInput, error: byId("lv-error-end") },
        reason: { input: reasonInput, error: byId("lv-error-reason") },
        attachment: { input: fileInput, error: byId("lv-error-attachment") }
    };

    function setFieldError(field, message) {
        var f = FIELDS[field];
        if (!f) return;
        f.error.textContent = message || "";
        f.error.hidden = !message;
        if (message) f.input.setAttribute("aria-invalid", "true");
        else f.input.removeAttribute("aria-invalid");
    }

    function clearErrors() {
        Object.keys(FIELDS).forEach(function (field) { setFieldError(field, ""); });
        formError.textContent = "";
        formError.hidden = true;
    }

    /* =========================================================
       Live preview: duration, remaining days, allowance
       ========================================================= */
    function syncPlaceholder(input) {
        input.parentNode.classList.toggle("lv-input-wrap--empty", !input.value);
    }

    function updateSummary() {
        startInput.min = TODAY;
        endInput.min = startInput.value || TODAY;
        syncPlaceholder(startInput);
        syncPlaceholder(endInput);

        var start = parseDate(startInput.value);
        var end = parseDate(endInput.value);
        var days = start && end && end >= start ? countDays(start, end) : 0;

        durationEl.textContent = days ? days + " " + (days === 1 ? "Day" : "Days") : "—";
        allowanceEl.textContent = peso(days * DAILY_RATE);
        rateEl.textContent = peso(DAILY_RATE) + "/day daily rate based on dates selected";

        var b = balances[typeSelect.value];
        remainingEl.classList.remove("lv-sub--error");
        if (!b) { remainingEl.textContent = ""; return; }

        var available = availableFor(typeSelect.value);
        remainingEl.textContent = fmt(available) + "/" + fmt(b.total) + " days remaining";
        if (days > available) {
            remainingEl.textContent += " — not enough days for this request";
            remainingEl.classList.add("lv-sub--error");
        }
    }

    [typeSelect, startInput, endInput].forEach(function (el) {
        el.addEventListener("input", function () { updateSummary(); });
        el.addEventListener("change", function () { updateSummary(); });
    });

    startInput.addEventListener("change", function () {
        // keep the end date from sitting before the start date
        if (endInput.value && endInput.value < startInput.value) endInput.value = "";
        updateSummary();
    });

    Object.keys(FIELDS).forEach(function (field) {
        var input = FIELDS[field].input;
        input.addEventListener("input", function () { setFieldError(field, ""); });
        input.addEventListener("change", function () { setFieldError(field, ""); });
    });

    /* ---------- attachment picker ---------- */
    fileInput.addEventListener("change", function () {
        var file = fileInput.files[0];
        if (!file) { fileText.textContent = editing && editing.attachmentName ? currentFileText() : DEFAULT_FILE_TEXT; return; }

        fileText.textContent = file.name;
        if (!FILE_PATTERN.test(file.name)) setFieldError("attachment", "Attach a PDF, JPG or PNG file.");
        else if (file.size > MAX_FILE_BYTES) setFieldError("attachment", "The file must be 5 MB or smaller.");
    });

    function currentFileText() {
        return "Current: " + editing.attachmentName + " (choose a file to replace it)";
    }

    /* =========================================================
       Validation (the server checks everything again)
       ========================================================= */
    function validate() {
        clearErrors();
        var firstBad = null;

        function bad(field, message) {
            setFieldError(field, message);
            if (!firstBad) firstBad = FIELDS[field].input;
        }

        var typeId = typeSelect.value;
        if (!typeId || !balances[typeId]) bad("leaveTypeId", "Select a leave type.");

        var start = parseDate(startInput.value);
        var end = parseDate(endInput.value);

        if (!startInput.value) bad("startDate", "Start date is required.");
        else if (startInput.value < TODAY) bad("startDate", "Start date can't be in the past.");

        if (!endInput.value) bad("endDate", "End date is required.");
        else if (start && end < start) bad("endDate", "End date can't be before the start date.");
        else if (start && end.getFullYear() !== start.getFullYear()) bad("endDate", "Leave must start and end in the same year.");

        if (!FIELDS.endDate.error.textContent && start && end && balances[typeId]) {
            var days = countDays(start, end);
            var available = availableFor(typeId);
            if (days > available) {
                bad("endDate", available <= 0
                    ? "You have no " + balances[typeId].name + " days left."
                    : "You only have " + fmt(available) + " " + plural(available) + " of " + balances[typeId].name + " left.");
            }
        }

        var reason = reasonInput.value.trim();
        if (!reason) bad("reason", "Reason is required.");
        else if (reason.length > 250) bad("reason", "Reason must be 250 characters or fewer.");

        var file = fileInput.files[0];
        if (file && !FILE_PATTERN.test(file.name)) bad("attachment", "Attach a PDF, JPG or PNG file.");
        else if (file && file.size > MAX_FILE_BYTES) bad("attachment", "The file must be 5 MB or smaller.");

        if (firstBad) firstBad.focus();
        return !firstBad;
    }

    /* =========================================================
       Submit (new application or saving an edit)
       ========================================================= */
    form.addEventListener("submit", function (event) {
        event.preventDefault();
        if (!validate()) return;

        var url = editing ? form.getAttribute("data-update-url") : form.getAttribute("data-create-url");
        submitButton.disabled = true;
        submitButton.setAttribute("aria-busy", "true");

        post(url, new FormData(form), true)
            .then(function () {
                // The server saved a confirmation message; the reload shows it.
                window.location.reload();
            })
            .catch(function (error) {
                if (error.errors) {
                    Object.keys(error.errors).forEach(function (field) { setFieldError(field, error.errors[field]); });
                } else {
                    formError.textContent = error.message;
                    formError.hidden = false;
                }
                reloadIfConflict(error);
                submitButton.disabled = false;
                submitButton.removeAttribute("aria-busy");
            });
    });

    /* =========================================================
       Edit mode
       ========================================================= */
    function enterEditMode(row) {
        editing = {
            code: row.getAttribute("data-request-id"),
            typeId: row.getAttribute("data-leave-type-id"),
            days: parseFloat(row.getAttribute("data-days")) || 0,
            attachmentName: row.getAttribute("data-attachment-name")
        };

        clearErrors();
        requestIdInput.value = editing.code;
        typeSelect.value = editing.typeId;
        startInput.value = row.getAttribute("data-start");
        endInput.value = row.getAttribute("data-end");
        reasonInput.value = row.getAttribute("data-reason");
        fileInput.value = "";
        fileText.textContent = editing.attachmentName ? currentFileText() : DEFAULT_FILE_TEXT;

        titleEl.textContent = "Edit Leave Application (" + editing.code + ")";
        submitButton.textContent = "Save Changes";
        panel.classList.add("lv-form-panel--editing");

        updateSummary();
        panel.scrollIntoView({ behavior: "smooth", block: "nearest" });
        typeSelect.focus();
    }

    function resetForm() {
        editing = null;
        form.reset();
        requestIdInput.value = "";
        clearErrors();
        titleEl.textContent = DEFAULT_TITLE;
        submitButton.textContent = DEFAULT_SUBMIT;
        fileText.textContent = DEFAULT_FILE_TEXT;
        panel.classList.remove("lv-form-panel--editing");
        updateSummary();
    }

    cancelButton.addEventListener("click", resetForm);

    /* =========================================================
       Popups
       ========================================================= */
    var viewDialog = byId("lv-view-dialog");
    var deleteDialog = byId("lv-delete-dialog");
    var currentRow = null;

    [viewDialog, deleteDialog].forEach(function (dialog) {
        dialog.addEventListener("click", function (event) {
            if (event.target === dialog || event.target.closest("[data-dialog-close]")) dialog.close();
        });
    });

    /* ---------- tracker ---------- */
    var ICON_CHECK = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M5 12.5l4.5 4.5L19 7.5" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"/></svg>';
    var ICON_X = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M7 7l10 10M17 7 7 17" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round"/></svg>';

    function buildSteps(d) {
        var reviewMeta = d.reviewed ? d.reviewed + (d.reviewer ? " · " + d.reviewer : "") : "";
        var steps = [{ label: "Submitted", meta: d.submitted, state: "done" }];

        if (d.status === "Pending") {
            steps.push({ label: "Manager review", meta: "Awaiting manager", state: "current" });
            steps.push({ label: "Decision", meta: "Not yet decided", state: "upcoming" });
        } else {
            steps.push({ label: "Manager review", meta: "Completed", state: "done" });
            steps.push({ label: d.status, meta: reviewMeta, state: d.status === "Rejected" ? "rejected" : "done" });
        }
        return steps;
    }

    function renderTracker(d) {
        var list = byId("lv-tracker");
        list.textContent = "";

        buildSteps(d).forEach(function (step) {
            var li = document.createElement("li");
            li.className = "dash-tracker-step dash-tracker-step--" + step.state;
            if (step.state === "current") li.setAttribute("aria-current", "step");

            var dot = document.createElement("span");
            dot.className = "dash-tracker-dot";
            if (step.state === "done") dot.innerHTML = ICON_CHECK;
            else if (step.state === "rejected") dot.innerHTML = ICON_X;

            var label = document.createElement("span");
            label.className = "dash-tracker-label";
            label.textContent = step.label;

            var meta = document.createElement("span");
            meta.className = "dash-tracker-meta";
            meta.textContent = step.meta || "";

            li.appendChild(dot);
            li.appendChild(label);
            li.appendChild(meta);
            list.appendChild(li);
        });
    }

    /* ---------- view ---------- */
    function rowData(row) {
        return {
            id: row.getAttribute("data-request-id"),
            type: row.getAttribute("data-leave-type"),
            dates: row.getAttribute("data-dates"),
            days: parseFloat(row.getAttribute("data-days")) || 0,
            allowance: row.getAttribute("data-allowance"),
            reason: row.getAttribute("data-reason"),
            status: row.getAttribute("data-status"),
            submitted: row.getAttribute("data-submitted"),
            reviewer: row.getAttribute("data-reviewer"),
            reviewed: row.getAttribute("data-reviewed"),
            remarks: row.getAttribute("data-remarks"),
            attachmentName: row.getAttribute("data-attachment-name"),
            attachmentUrl: row.getAttribute("data-attachment-url")
        };
    }

    function openView(row) {
        var d = rowData(row);
        byId("lv-view-id").textContent = d.id;
        byId("lv-view-type").textContent = d.type;
        byId("lv-view-dates").textContent = d.dates;
        byId("lv-view-duration").textContent = fmt(d.days) + " " + plural(d.days);
        byId("lv-view-allowance").textContent = d.allowance;
        byId("lv-view-reason").textContent = d.reason;

        var statusCell = byId("lv-view-status");
        statusCell.textContent = "";
        var pill = document.createElement("span");
        pill.className = "dash-status dash-status--" + d.status.toLowerCase();
        pill.textContent = d.status;
        statusCell.appendChild(pill);

        var attachmentWrap = byId("lv-view-attachment-wrap");
        attachmentWrap.hidden = !d.attachmentName;
        if (d.attachmentName) {
            var link = byId("lv-view-attachment");
            link.textContent = d.attachmentName;
            link.setAttribute("href", d.attachmentUrl);
        }

        byId("lv-view-remarks-wrap").hidden = !d.remarks;
        byId("lv-view-remarks").textContent = d.remarks || "";

        renderTracker(d);
        viewDialog.showModal();
    }

    /* ---------- delete ---------- */
    var deleteConfirm = byId("lv-delete-confirm");

    function openDelete(row) {
        var d = rowData(row);
        byId("lv-delete-text").textContent =
            d.id + " (" + d.type + ", " + d.dates + ") will be permanently removed and its " +
            fmt(d.days) + " " + plural(d.days) + " returned to your balance. This can't be undone.";
        deleteDialog.showModal();
    }

    deleteConfirm.addEventListener("click", function () {
        var id = currentRow.getAttribute("data-request-id");
        var url = byId("lv-list").getAttribute("data-delete-url");
        deleteConfirm.disabled = true;

        post(url, new URLSearchParams({ requestId: id }).toString(), false)
            .then(function () {
                window.location.reload();      // the server saved "Request ... deleted." for the toast
            })
            .catch(function (error) {
                deleteDialog.close();
                toast(error.message, true);
                reloadIfConflict(error);
                deleteConfirm.disabled = false;
            });
    });

    /* ---------- row action buttons ---------- */
    byId("lv-table-body").addEventListener("click", function (event) {
        var button = event.target.closest("[data-action]");
        if (!button || button.disabled) return;

        currentRow = button.closest("tr[data-request-id]");
        if (!currentRow) return;

        var action = button.getAttribute("data-action");
        if (action === "view") openView(currentRow);
        else if (action === "edit") enterEditMode(currentRow);
        else if (action === "delete") openDelete(currentRow);
    });

    updateSummary();
})();
