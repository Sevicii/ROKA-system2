/* =========================================================
   ROKA – Dashboard behavior
   Place at: wwwroot/js/dashboard.js
   - Profile menu (open / close / Esc / click outside)
   - Leave balance breakdown
   - Row action: View (details + tracker)
   Saved requests are read-only, so there is no edit or delete:
   a correction is submitted as a new request.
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
    var tbody = byId("dash-table-body");
    var viewDialog = byId("dash-view-dialog");
    if (!tbody || !viewDialog) return;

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

    viewDialog.addEventListener("click", function (event) {
        if (event.target === viewDialog || event.target.closest("[data-dialog-close]")) viewDialog.close();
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

    tbody.addEventListener("click", function (event) {
        var button = event.target.closest("[data-action='view']");
        if (!button) return;

        var row = button.closest("tr[data-request-id]");
        if (row) openView(row);
    });
})();
