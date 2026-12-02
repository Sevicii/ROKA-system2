/* =========================================================
   ROKA – Dashboard behavior
   Place at: wwwroot/js/dashboard.js
   - Profile menu (open / close / Esc / click outside)
   - Row actions: View (details + tracker), Edit, Delete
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
       Leave balances  (Available = Total - Used - Pending)
       ========================================================= */
    var balanceEls = document.querySelectorAll(".dash-balance[data-type]");
    var balanceDialog = byId("dash-balance-dialog");

    function num(el, attr) { return parseFloat(el.getAttribute(attr)) || 0; }
    function fmt(n) { return String(Math.round(n * 10) / 10); }
    function plural(n) { return n === 1 ? "day" : "days"; }

    function availableOf(el) {
        return Math.max(0, num(el, "data-total") - num(el, "data-used") - num(el, "data-pending"));
    }

    function renderBalance(el) {
        var total = num(el, "data-total");
        var available = availableOf(el);
        var percent = total > 0 ? Math.round(available / total * 100) : 0;

        el.querySelector(".dash-balance-amount").textContent = fmt(available) + "/" + fmt(total) + " days";
        el.querySelector(".dash-progress-fill").style.width = percent + "%";
        el.classList.toggle("dash-balance--empty", available <= 0);
        el.classList.toggle("dash-balance--low", available > 0 && percent <= 25);
        el.setAttribute("aria-label",
            el.getAttribute("data-type") + ": " + fmt(available) + " of " + fmt(total) + " days available. View breakdown");
    }

    // "Remaining Leave" card = total available across every leave type
    function renderRemainingCard() {
        var card = byId("dash-stat-leave-value");
        if (!card) return;
        var sum = 0;
        balanceEls.forEach(function (el) { sum += availableOf(el); });
        card.textContent = fmt(sum) + " " + (sum === 1 ? "Day" : "Days");
    }

    // Called when a Pending leave request is deleted: its held days become available again.
    function releasePending(leaveType, days) {
        var released = false;
        balanceEls.forEach(function (el) {
            if (el.getAttribute("data-type") !== leaveType) return;
            var pending = Math.max(0, num(el, "data-pending") - days);
            el.setAttribute("data-pending", fmt(pending));
            renderBalance(el);
            released = true;
        });
        if (released) renderRemainingCard();
        return released;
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
    if (!section || !tbody) return;

    var DELETE_URL = section.getAttribute("data-delete-url");
    var UPDATE_URL = section.getAttribute("data-update-url");

    var viewDialog = byId("dash-view-dialog");
    var editDialog = byId("dash-edit-dialog");
    var deleteDialog = byId("dash-delete-dialog");
    var toastEl = byId("dash-toast");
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

    // 409 = the manager already decided this request: reload so the page shows its real status.
    function reloadIfConflict(error) {
        if (error && error.status === 409) window.setTimeout(function () { window.location.reload(); }, 1800);
    }

    var toastTimer = null;
    function toast(message, isError) {
        toastEl.textContent = message;
        toastEl.classList.toggle("dash-toast--error", !!isError);
        toastEl.hidden = false;
        window.clearTimeout(toastTimer);
        toastTimer = window.setTimeout(function () { toastEl.hidden = true; }, 3500);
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
            remarks: row.getAttribute("data-remarks")
        };
    }

    /* ---------- dialogs: close buttons + click on backdrop ---------- */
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
            steps.push({ label: "Manager review", meta: "Awaiting manager", state: "current" });
            steps.push({ label: "Decision", meta: "Not yet decided", state: "upcoming" });
        } else {
            steps.push({ label: "Manager review", meta: "Completed", state: "done" });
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

    /* ---------- Edit ---------- */
    var editForm = byId("dash-edit-form");
    var editReason = byId("dash-edit-reason");
    var editError = byId("dash-edit-error");
    var editSave = byId("dash-edit-save");

    function setEditError(message) {
        editError.textContent = message || "";
        editError.hidden = !message;
        if (message) editReason.setAttribute("aria-invalid", "true");
        else editReason.removeAttribute("aria-invalid");
    }

    function openEdit(row) {
        var d = rowData(row);
        byId("dash-edit-summary").textContent = d.id + " · " + d.type + " · " + d.date;
        editReason.value = d.reason;
        setEditError("");
        editDialog.showModal();
        editReason.focus();
        editReason.setSelectionRange(editReason.value.length, editReason.value.length);
    }

    editReason.addEventListener("input", function () { setEditError(""); });

    editForm.addEventListener("submit", function (event) {
        event.preventDefault();
        var reason = editReason.value.trim();

        if (!reason) { setEditError("Reason is required."); editReason.focus(); return; }
        if (reason.length > 250) { setEditError("Reason must be 250 characters or fewer."); return; }

        var row = currentRow;
        var id = row.getAttribute("data-request-id");
        editSave.disabled = true;

        post(UPDATE_URL, { requestId: id, reason: reason })
            .then(function (result) {
                var saved = result.reason || reason;
                row.setAttribute("data-reason", saved);
                row.querySelector(".dash-cell-reason").textContent = saved;
                editDialog.close();
                toast("Request " + id + " updated.");
            })
            .catch(function (error) { setEditError(error.message); reloadIfConflict(error); })
            .then(function () { editSave.disabled = false; });
    });

    /* ---------- Delete ---------- */
    var deleteConfirm = byId("dash-delete-confirm");

    function openDelete(row) {
        var d = rowData(row);
        byId("dash-delete-text").textContent =
            d.id + " (" + d.type + ", " + d.date + ") will be permanently removed. This can't be undone.";
        deleteDialog.showModal();
    }

    function adjustCount(id, delta) {
        var el = byId(id);
        if (!el) return;
        var n = parseInt(el.textContent, 10);
        if (!isNaN(n)) el.textContent = String(Math.max(0, n + delta));
    }

    // Deleting a Pending request updates the cards the same way the server calculates them:
    //   Pending Requests   counts every Pending request   -> -1
    //   Overtime Hours     counts Approved overtime only  -> unchanged
    //   Undertime Requests counts Approved undertime only -> unchanged
    //   Remaining Leave    gives the held days back       -> handled by releasePending()
    function updateCardsAfterDelete() {
        adjustCount("dash-stat-pending-value", -1);
    }

    function showEmptyRow() {
        var tr = document.createElement("tr");
        tr.className = "dash-empty-row";
        var td = document.createElement("td");
        td.colSpan = 6;
        td.className = "dash-empty";
        td.textContent = "No requests yet. Select New Request to file one.";
        tr.appendChild(td);
        tbody.appendChild(tr);
    }

    deleteConfirm.addEventListener("click", function () {
        var row = currentRow;
        var id = row.getAttribute("data-request-id");
        var wasPending = row.getAttribute("data-status") === "Pending";
        var leaveType = row.getAttribute("data-leave-type");
        var leaveDays = parseFloat(row.getAttribute("data-days")) || 0;
        deleteConfirm.disabled = true;

        post(DELETE_URL, { requestId: id })
            .then(function () {
                deleteDialog.close();
                row.classList.add("dash-row--removing");
                window.setTimeout(function () {
                    row.remove();
                    if (!tbody.querySelector("tr[data-request-id]")) showEmptyRow();
                }, 250);
                if (wasPending) updateCardsAfterDelete();

                // A deleted Pending leave request gives its held days back to that leave type.
                var released = wasPending && leaveType && leaveDays > 0 && releasePending(leaveType, leaveDays);
                toast(released
                    ? "Request " + id + " deleted. " + fmt(leaveDays) + " " + plural(leaveDays) + " returned to " + leaveType + "."
                    : "Request " + id + " deleted.");
            })
            .catch(function (error) {
                deleteDialog.close();
                toast(error.message, true);
                reloadIfConflict(error);
            })
            .then(function () { deleteConfirm.disabled = false; });
    });

    /* ---------- Row action buttons (event delegation) ---------- */
    tbody.addEventListener("click", function (event) {
        var button = event.target.closest("[data-action]");
        if (!button) return;

        currentRow = button.closest("tr[data-request-id]");
        if (!currentRow) return;

        var action = button.getAttribute("data-action");
        if (action === "view") openView(currentRow);
        else if (action === "edit") openEdit(currentRow);
        else if (action === "delete") openDelete(currentRow);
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
