/* =========================================================
   ROKA – Overtime Requests page
   Place at: wwwroot/js/overtime-requests.js
   - Live "Calculated Duration" while picking the start / end time
   - Submit a new request, or edit a pending one (the form switches to "edit mode")
   - Row actions: View (details + tracker), Edit, Delete - edit and delete are disabled
     (in the markup) once the manager has approved or rejected the request
   Every element is looked up by the same id used in the view.
   (The profile menu is handled by dashboard.js, which every employee page loads.)
   ========================================================= */
(function () {
    "use strict";

    function byId(id) { return document.getElementById(id); }

    var form = byId("ot-form");
    if (!form) return;

    /* ---------- rules: KEEP IN SYNC with OvertimeRules (C#, Services/OvertimeRequestService.cs) ---------- */
    var MIN_MINUTES = 15;
    var MAX_MINUTES = 12 * 60;
    var WINDOW_DAYS = 30;

    /* ---------- elements ---------- */
    var panel = byId("ot-form-panel");
    var titleEl = byId("ot-form-title");
    var formError = byId("ot-form-error");
    var requestIdInput = byId("ot-request-id");
    var startInput = byId("ot-start");
    var endInput = byId("ot-end");
    var reasonInput = byId("ot-reason");
    var submitButton = byId("ot-submit");
    var cancelButton = byId("ot-cancel");
    var durationEl = byId("ot-duration");
    var hintEl = byId("ot-hint");
    var toastEl = byId("dash-toast");

    var DEFAULT_TITLE = titleEl.textContent;
    var DEFAULT_SUBMIT = submitButton.textContent;
    var DEFAULT_HINT = hintEl.textContent;

    var editing = null;   // { code } while a pending request is being edited

    /* ---------- small helpers ---------- */
    function pad(n) { return (n < 10 ? "0" : "") + n; }

    // "2026-05-22T18:00" (what <input type="datetime-local"> uses)
    function toLocalValue(date) {
        return date.getFullYear() + "-" + pad(date.getMonth() + 1) + "-" + pad(date.getDate()) +
            "T" + pad(date.getHours()) + ":" + pad(date.getMinutes());
    }

    function parseLocal(value) {
        var m = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})/.exec(value || "");
        return m ? new Date(+m[1], +m[2] - 1, +m[3], +m[4], +m[5], 0) : null;
    }

    function dayStart(date) { return new Date(date.getFullYear(), date.getMonth(), date.getDate()); }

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

    /* ---------- allowed window for the date pickers ---------- */
    (function setPickerLimits() {
        var today = dayStart(new Date());
        var first = new Date(today); first.setDate(first.getDate() - WINDOW_DAYS);
        var last = new Date(today); last.setDate(last.getDate() + WINDOW_DAYS + 1); last.setMinutes(-1); // 23:59
        var min = toLocalValue(first);
        var max = toLocalValue(last);
        startInput.min = min; startInput.max = max;
        endInput.max = toLocalValue(new Date(last.getTime() + 86400000));   // an overnight shift may end the next day
    })();

    /* =========================================================
       Field errors
       ========================================================= */
    var FIELDS = {
        startAt: { input: startInput, error: byId("ot-error-start") },
        endAt: { input: endInput, error: byId("ot-error-end") },
        reason: { input: reasonInput, error: byId("ot-error-reason") }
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

    Object.keys(FIELDS).forEach(function (field) {
        var input = FIELDS[field].input;
        input.addEventListener("input", function () { setFieldError(field, ""); });
        input.addEventListener("change", function () { setFieldError(field, ""); });
    });

    /* =========================================================
       Live preview: "2 hrs 0 mins (120 mins)"
       ========================================================= */
    function syncPlaceholder(input) {
        input.parentNode.classList.toggle("lv-input-wrap--empty", !input.value);
    }

    function describe(minutes) {
        var h = Math.floor(minutes / 60);
        var m = minutes % 60;
        return h + (h === 1 ? " hr " : " hrs ") + m + (m === 1 ? " min" : " mins") + " (" + minutes + " mins)";
    }

    // Returns an error message, or "" when the pair of times is fine.
    function checkInterval(start, end) {
        if (!start || !end) return "";
        var minutes = Math.round((end - start) / 60000);
        if (minutes <= 0) return "End time must be after the start time.";
        if (minutes < MIN_MINUTES) return "Overtime must be at least " + MIN_MINUTES + " minutes.";
        if (minutes > MAX_MINUTES) return "Overtime can't be longer than " + (MAX_MINUTES / 60) + " hours in one request.";
        return "";
    }

    function updateSummary() {
        syncPlaceholder(startInput);
        syncPlaceholder(endInput);
        if (startInput.value) endInput.min = startInput.value;
        else endInput.removeAttribute("min");

        var start = parseLocal(startInput.value);
        var end = parseLocal(endInput.value);

        hintEl.classList.remove("lv-sub--error");

        if (!start || !end) {
            durationEl.textContent = "—";
            hintEl.textContent = DEFAULT_HINT;
            return;
        }

        var problem = checkInterval(start, end);
        if (problem) {
            durationEl.textContent = "—";
            hintEl.textContent = problem;
            hintEl.classList.add("lv-sub--error");
            return;
        }

        durationEl.textContent = describe(Math.round((end - start) / 60000));
        hintEl.textContent = DEFAULT_HINT;
    }

    [startInput, endInput].forEach(function (el) {
        el.addEventListener("input", updateSummary);
        el.addEventListener("change", updateSummary);
    });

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

        var start = parseLocal(startInput.value);
        var end = parseLocal(endInput.value);
        var today = dayStart(new Date());

        if (!start) bad("startAt", "Start date & time is required.");
        else if (dayStart(start) < new Date(today.getTime() - WINDOW_DAYS * 86400000))
            bad("startAt", "Overtime can only be filed for the last " + WINDOW_DAYS + " days.");
        else if (dayStart(start) > new Date(today.getTime() + WINDOW_DAYS * 86400000))
            bad("startAt", "Overtime can't be filed more than " + WINDOW_DAYS + " days ahead.");

        if (!end) bad("endAt", "End date & time is required.");
        else {
            var problem = checkInterval(start, end);
            if (problem) bad("endAt", problem);
        }

        var reason = reasonInput.value.trim();
        if (!reason) bad("reason", "Reason is required.");
        else if (reason.length > 250) bad("reason", "Reason must be 250 characters or fewer.");

        if (firstBad) firstBad.focus();
        return !firstBad;
    }

    /* =========================================================
       Submit (new request or saving an edit)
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
        editing = { code: row.getAttribute("data-request-id") };

        clearErrors();
        requestIdInput.value = editing.code;
        startInput.value = row.getAttribute("data-start-at");
        endInput.value = row.getAttribute("data-end-at");
        reasonInput.value = row.getAttribute("data-reason");

        titleEl.textContent = "Edit Overtime Request (" + editing.code + ")";
        submitButton.textContent = "Save Changes";
        panel.classList.add("lv-form-panel--editing");

        updateSummary();
        panel.scrollIntoView({ behavior: "smooth", block: "nearest" });
        startInput.focus();
    }

    function resetForm() {
        editing = null;
        form.reset();
        requestIdInput.value = "";
        clearErrors();
        titleEl.textContent = DEFAULT_TITLE;
        submitButton.textContent = DEFAULT_SUBMIT;
        panel.classList.remove("lv-form-panel--editing");
        updateSummary();
    }

    cancelButton.addEventListener("click", resetForm);

    /* =========================================================
       Popups
       ========================================================= */
    var viewDialog = byId("ot-view-dialog");
    var deleteDialog = byId("ot-delete-dialog");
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
        var list = byId("ot-tracker");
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
            date: row.getAttribute("data-date"),
            interval: row.getAttribute("data-interval"),
            duration: row.getAttribute("data-duration"),
            reason: row.getAttribute("data-reason"),
            status: row.getAttribute("data-status"),
            submitted: row.getAttribute("data-submitted"),
            reviewer: row.getAttribute("data-reviewer"),
            reviewed: row.getAttribute("data-reviewed"),
            remarks: row.getAttribute("data-remarks")
        };
    }

    function openView(row) {
        var d = rowData(row);
        byId("ot-view-id").textContent = d.id;
        byId("ot-view-date").textContent = d.date;
        byId("ot-view-interval").textContent = d.interval;
        byId("ot-view-duration").textContent = d.duration;
        byId("ot-view-reason").textContent = d.reason;

        var statusCell = byId("ot-view-status");
        statusCell.textContent = "";
        var pill = document.createElement("span");
        pill.className = "dash-status dash-status--" + d.status.toLowerCase();
        pill.textContent = d.status;
        statusCell.appendChild(pill);

        byId("ot-view-remarks-wrap").hidden = !d.remarks;
        byId("ot-view-remarks").textContent = d.remarks || "";

        renderTracker(d);
        viewDialog.showModal();
    }

    /* ---------- delete ---------- */
    var deleteConfirm = byId("ot-delete-confirm");

    function openDelete(row) {
        var d = rowData(row);
        byId("ot-delete-text").textContent =
            d.id + " (" + d.date + ", " + d.interval + ") will be permanently removed. This can't be undone.";
        deleteDialog.showModal();
    }

    deleteConfirm.addEventListener("click", function () {
        var id = currentRow.getAttribute("data-request-id");
        var url = byId("ot-list").getAttribute("data-delete-url");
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
    byId("ot-table-body").addEventListener("click", function (event) {
        var button = event.target.closest("[data-action]");
        if (!button || button.disabled) return;      // edit / delete are disabled after the manager decides

        currentRow = button.closest("tr[data-request-id]");
        if (!currentRow) return;

        var action = button.getAttribute("data-action");
        if (action === "view") openView(currentRow);
        else if (action === "edit") enterEditMode(currentRow);
        else if (action === "delete") openDelete(currentRow);
    });

    updateSummary();
})();
