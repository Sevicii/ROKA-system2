/* =========================================================
   ROKA – Dashboard behavior
   Place at: wwwroot/js/dashboard.js
   - Profile menu (open / close / Esc / click outside)
   - Leave balance breakdown
   - Row actions: View (details + tracker), Edit, Delete
   Edit and Delete work only while a request is Pending; the
   server and database check this again.
   Every element is looked up by the same id used in the views.
   ========================================================= */
(function () {
    "use strict";

    function byId(id) { return document.getElementById(id); }

    /* =========================================================
       Profile menu
       ========================================================= */
    var profile = byId("dash-profile");
    var profileButton = byId("dash-profile-button");
    var profileMenu = byId("dash-profile-menu");

    function setMenu(open) {
        profileMenu.hidden = !open;
        profileButton.setAttribute("aria-expanded", String(open));
    }

    if (profile && profileButton && profileMenu) {
        profileButton.addEventListener("click", function () {
            setMenu(profileMenu.hidden);
        });

        document.addEventListener("click", function (event) {
            if (!profileMenu.hidden && !profile.contains(event.target)) setMenu(false);
        });

        document.addEventListener("keydown", function (event) {
            if (event.key === "Escape" && !profileMenu.hidden) {
                setMenu(false);
                profileButton.focus();
            }
        });
    }

    /* =========================================================
       Leave balances  (Available = Total - Used)
       Pending days are shown for information only: Pending
       requests do not reserve credits.
       ========================================================= */
    var balanceEls = document.querySelectorAll(".dash-balance[data-type]");
    var balanceDialog = byId("dash-balance-dialog");

    function num(el, attr) { return parseFloat(el.getAttribute(attr)) || 0; }
    function fmt(n) { return String(Math.round(n * 10) / 10); }
    function plural(n) { return n === 1 ? "day" : "days"; }

    function availableOf(el) {
        return Math.max(0, num(el, "data-total") - num(el, "data-used"));
    }

    function openBalance(el) {
        var total = num(el, "data-total");
        var used = num(el, "data-used");
        var pending = num(el, "data-pending");
        var available = availableOf(el);
        var percent = total > 0 ? Math.round(available / total * 100) : 0;

        byId("dash-balance-title").textContent = el.getAttribute("data-type");
        byId("dash-balance-summary").textContent = fmt(available) + " of " + fmt(total) + " " + plural(total) + " available";
        byId("dash-balance-total").textContent = fmt(total) + " " + plural(total);
        byId("dash-balance-used").textContent = fmt(used) + " " + plural(used);
        byId("dash-balance-pending").textContent = fmt(pending) + " " + plural(pending);
        byId("dash-balance-available").textContent = fmt(available) + " " + plural(available);

        var fill = byId("dash-balance-fill");
        fill.style.width = percent + "%";
        fill.className = "dash-progress-fill" +
            (available <= 0 ? " dash-progress-fill--empty" : percent <= 25 ? " dash-progress-fill--low" : "");

        balanceDialog.showModal();
    }

    if (balanceDialog) {
        balanceDialog.addEventListener("click", function (event) {
            if (event.target === balanceDialog || event.target.closest("[data-dialog-close]")) balanceDialog.close();
        });
    }

    balanceEls.forEach(function (el) {
        el.addEventListener("click", function () { openBalance(el); });
        el.addEventListener("keydown", function (event) {
            if (event.key === "Enter" || event.key === " ") {
                event.preventDefault();
                openBalance(el);
            }
        });
    });

    /* =========================================================
       Row actions (only on pages that have the requests table)
       ========================================================= */
    var section = byId("dash-recent");
    var tbody = byId("dash-table-body");
    var viewDialog = byId("dash-view-dialog");
    var editDialog = byId("dash-edit-dialog");
    var deleteDialog = byId("dash-delete-dialog");
    var toastEl = byId("dash-toast");
    if (!section || !tbody || !viewDialog || !editDialog || !deleteDialog) return;

    var UPDATE_URL = section.getAttribute("data-update-url");
    var DELETE_URL = section.getAttribute("data-delete-url");
    var TOAST_KEY = "roka-dash-toast";
    var currentRow = null;

    /* ---------- helpers ---------- */
    function token() {
        var input = document.querySelector('input[name="__RequestVerificationToken"]');
        return input ? input.value : "";
    }

    function post(url, data) {
        return fetch(url, {
            method: "POST",
            credentials: "same-origin",
            headers: {
                "Content-Type": "application/x-www-form-urlencoded",
                "RequestVerificationToken": token()
            },
            body: new URLSearchParams(data).toString()
        }).then(function (response) {
            return response.json().catch(function () { return {}; }).then(function (json) {
                if (!response.ok) {
                    var error = new Error(json.message || "Something went wrong. Please try again.");
                    error.status = response.status;
                    throw error;
                }
                return json;
            });
        });
    }

    var toastTimer = null;
    function toast(message, isError) {
        if (!toastEl || !message) return;
        toastEl.textContent = message;
        toastEl.classList.toggle("dash-toast--error", !!isError);
        toastEl.hidden = false;
        window.clearTimeout(toastTimer);
        toastTimer = window.setTimeout(function () { toastEl.hidden = true; }, 3500);
    }

    // Balances, cards and the table are all calculated by the server, so after a
    // change the page reloads and shows the message afterwards.
    function reloadWithToast(message, isError) {
        try { window.sessionStorage.setItem(TOAST_KEY, JSON.stringify({ message: message, error: !!isError })); } catch (e) { /* storage blocked */ }
        window.location.reload();
    }

    (function showPendingToast() {
        try {
            var saved = window.sessionStorage.getItem(TOAST_KEY);
            if (!saved) return;
            window.sessionStorage.removeItem(TOAST_KEY);
            var parsed = JSON.parse(saved);
            toast(parsed.message, parsed.error);
        } catch (e) { /* storage blocked */ }
    })();

    // 404 / 409: the request is gone or was reviewed meanwhile; reload to show its real state.
    function handleChangeError(error, dialog, showInline) {
        if (error.status === 404 || error.status === 409) {
            dialog.close();
            reloadWithToast(error.message, true);
            return;
        }
        if (showInline) showInline(error.message);
        else { dialog.close(); toast(error.message, true); }
    }

    function statusPill(status) {
        var span = document.createElement("span");
        span.className = "dash-status dash-status--" + status.toLowerCase();
        span.textContent = status;
        return span;
    }

    function rowData(row) {
        return {
            id: row.getAttribute("data-request-id"),
            type: row.getAttribute("data-type"),
            date: row.getAttribute("data-date"),
            reason: row.getAttribute("data-reason"),
            status: row.getAttribute("data-status"),
            submitted: row.getAttribute("data-submitted"),
            reviewer: row.getAttribute("data-reviewer"),
            reviewed: row.getAttribute("data-reviewed"),
            remarks: row.getAttribute("data-remarks"),
            leaveType: row.getAttribute("data-leave-type"),
            leaveTypeId: row.getAttribute("data-leave-type-id"),
            start: row.getAttribute("data-start"),
            end: row.getAttribute("data-end")
        };
    }

    [viewDialog, editDialog, deleteDialog].forEach(function (dialog) {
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
            steps.push({ label: "Review", meta: "Awaiting reviewer", state: "current" });
            steps.push({ label: "Decision", meta: "Not yet decided", state: "upcoming" });
        } else {
            steps.push({ label: "Review", meta: "Completed", state: "done" });
            steps.push({
                label: d.status,                       // Approved / Rejected
                meta: reviewMeta,
                state: d.status === "Rejected" ? "rejected" : "done"
            });
        }
        return steps;
    }

    function renderTracker(d) {
        var list = byId("dash-tracker");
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

    /* ---------- View ---------- */
    function openView(row) {
        var d = rowData(row);
        byId("dash-view-id").textContent = d.id;
        byId("dash-view-type").textContent = d.type;
        byId("dash-view-date").textContent = d.date;
        byId("dash-view-reason").textContent = d.reason;

        var statusCell = byId("dash-view-status");
        statusCell.textContent = "";
        statusCell.appendChild(statusPill(d.status));

        var remarksWrap = byId("dash-view-remarks-wrap");
        remarksWrap.hidden = !d.remarks;
        byId("dash-view-remarks").textContent = d.remarks || "";

        renderTracker(d);
        viewDialog.showModal();
    }

    /* ---------- Edit (Pending only) ---------- */
    var editForm = byId("dash-edit-form");
    var editError = byId("dash-edit-error");
    var editSave = byId("dash-edit-save");
    var editReason = byId("dash-edit-reason");
    var leaveFields = byId("dash-edit-leave-fields");
    var timeFields = byId("dash-edit-time-fields");
    var leaveTypeSelect = byId("dash-edit-leave-type");
    var startDate = byId("dash-edit-start-date");
    var endDate = byId("dash-edit-end-date");
    var startAt = byId("dash-edit-start-at");
    var endAt = byId("dash-edit-end-at");

    function setEditError(message, field) {
        editError.textContent = message || "";
        editError.hidden = !message;
        editForm.querySelectorAll("[aria-invalid]").forEach(function (el) { el.removeAttribute("aria-invalid"); });
        if (message && field) {
            field.setAttribute("aria-invalid", "true");
            field.focus();
        }
    }

    // Keep the request's current leave type selectable even if it is no longer active.
    function selectLeaveType(id, name) {
        leaveTypeSelect.querySelectorAll("option[data-inactive]").forEach(function (o) { o.remove(); });
        if (id && !leaveTypeSelect.querySelector('option[value="' + id + '"]')) {
            var option = document.createElement("option");
            option.value = id;
            option.textContent = name || "Current leave type";
            option.setAttribute("data-inactive", "");
            leaveTypeSelect.insertBefore(option, leaveTypeSelect.firstChild);
        }
        leaveTypeSelect.value = id || "";
    }

    function openEdit(row) {
        var d = rowData(row);
        var isLeave = d.type === "Leave";

        byId("dash-edit-summary").textContent = d.id + " · " + d.type + " · Pending";
        leaveFields.hidden = !isLeave;
        timeFields.hidden = isLeave;

        if (isLeave) {
            selectLeaveType(d.leaveTypeId, d.leaveType);
            startDate.value = d.start;
            endDate.value = d.end;
        } else {
            startAt.value = d.start;
            endAt.value = d.end;
        }
        editReason.value = d.reason || "";
        setEditError("");
        editDialog.showModal();
        (isLeave ? leaveTypeSelect : startAt).focus();
    }

    function editData() {
        var data = { requestId: currentRow.getAttribute("data-request-id"), reason: editReason.value.trim() };
        if (!leaveFields.hidden) {
            data.leaveTypeId = leaveTypeSelect.value;
            data.startDate = startDate.value;
            data.endDate = endDate.value;
        } else {
            data.startAt = startAt.value;
            data.endAt = endAt.value;
        }
        return data;
    }

    // Quick checks for a friendly message; the server checks everything again.
    function validateEdit(data) {
        if (!leaveFields.hidden) {
            if (!data.leaveTypeId) return ["Choose a leave type.", leaveTypeSelect];
            if (!data.startDate) return ["Enter a start date.", startDate];
            if (!data.endDate) return ["Enter an end date.", endDate];
            if (data.endDate < data.startDate) return ["The end date cannot be before the start date.", endDate];
            if (data.endDate.slice(0, 4) !== data.startDate.slice(0, 4))
                return ["An edited leave request must stay within one calendar year.", endDate];
        } else {
            if (!data.startAt) return ["Enter a start date and time.", startAt];
            if (!data.endAt) return ["Enter an end date and time.", endAt];
            if (data.endAt <= data.startAt) return ["The end time must be after the start time.", endAt];
        }
        if (!data.reason) return ["Reason is required.", editReason];
        return null;
    }

    editForm.addEventListener("input", function () { if (!editError.hidden) setEditError(""); });

    editForm.addEventListener("submit", function (event) {
        event.preventDefault();
        var data = editData();
        var problem = validateEdit(data);
        if (problem) { setEditError(problem[0], problem[1]); return; }

        editSave.disabled = true;
        post(UPDATE_URL, data)
            .then(function (result) {
                editDialog.close();
                reloadWithToast(result.message || "Request " + data.requestId + " updated.");
            })
            .catch(function (error) {
                handleChangeError(error, editDialog, function (message) { setEditError(message); });
            })
            .then(function () { editSave.disabled = false; });
    });

    /* ---------- Delete (Pending only) ---------- */
    var deleteConfirm = byId("dash-delete-confirm");

    function openDelete(row) {
        var d = rowData(row);
        byId("dash-delete-text").textContent =
            d.id + " (" + d.type + ", " + d.date + ") will be permanently removed. This can't be undone.";
        deleteDialog.showModal();
    }

    deleteConfirm.addEventListener("click", function () {
        var id = currentRow.getAttribute("data-request-id");
        deleteConfirm.disabled = true;

        post(DELETE_URL, { requestId: id })
            .then(function (result) {
                deleteDialog.close();
                currentRow.classList.add("dash-row--removing");
                reloadWithToast(result.message || "Request " + id + " deleted.");
            })
            .catch(function (error) { handleChangeError(error, deleteDialog); })
            .then(function () { deleteConfirm.disabled = false; });
    });

    /* ---------- row buttons ---------- */
    tbody.addEventListener("click", function (event) {
        var button = event.target.closest("[data-action]");
        if (!button || button.disabled) return;

        var row = button.closest("tr[data-request-id]");
        if (!row) return;
        currentRow = row;

        var action = button.getAttribute("data-action");
        if (action === "view") openView(row);
        else if (row.getAttribute("data-status") !== "Pending") return;
        else if (action === "edit") openEdit(row);
        else if (action === "delete") openDelete(row);
    });

    /* =========================================================
       Sort button (re-orders the rows already on the page)
       ========================================================= */
    var sortWrap = byId("dash-sort");
    var sortButton = byId("dash-sort-button");
    var sortMenu = byId("dash-sort-menu");

    function dataRows() {
        return Array.prototype.slice.call(tbody.querySelectorAll("tr[data-request-id]"));
    }

    // Remember the order the server sent (newest first) so every sort can fall back to it.
    dataRows().forEach(function (row, i) { row.setAttribute("data-order", String(i)); });

    function orderOf(row) { return parseInt(row.getAttribute("data-order"), 10); }

    var STATUS_RANK = { Pending: 0, Approved: 1, Rejected: 2 };

    var SORTERS = {
        newest: function (a, b) { return orderOf(a) - orderOf(b); },
        oldest: function (a, b) { return orderOf(b) - orderOf(a); },
        status: function (a, b) {
            return (STATUS_RANK[a.getAttribute("data-status")] - STATUS_RANK[b.getAttribute("data-status")]) ||
                (orderOf(a) - orderOf(b));
        },
        type: function (a, b) {
            return a.getAttribute("data-type").localeCompare(b.getAttribute("data-type")) ||
                (orderOf(a) - orderOf(b));
        }
    };

    function setSortMenu(open) {
        sortMenu.hidden = !open;
        sortButton.setAttribute("aria-expanded", String(open));
    }

    function applySort(key) {
        dataRows().sort(SORTERS[key]).forEach(function (row) { tbody.appendChild(row); });

        Array.prototype.forEach.call(sortMenu.querySelectorAll("[data-sort]"), function (item) {
            item.setAttribute("aria-checked", String(item.getAttribute("data-sort") === key));
        });
    }

    if (sortWrap && sortButton && sortMenu) {
        sortButton.addEventListener("click", function () { setSortMenu(sortMenu.hidden); });

        sortMenu.addEventListener("click", function (event) {
            var item = event.target.closest("[data-sort]");
            if (!item) return;
            applySort(item.getAttribute("data-sort"));
            setSortMenu(false);
            sortButton.focus();
        });

        document.addEventListener("click", function (event) {
            if (!sortMenu.hidden && !sortWrap.contains(event.target)) setSortMenu(false);
        });

        document.addEventListener("keydown", function (event) {
            if (event.key === "Escape" && !sortMenu.hidden) {
                setSortMenu(false);
                sortButton.focus();
            }
        });
    }
})();
