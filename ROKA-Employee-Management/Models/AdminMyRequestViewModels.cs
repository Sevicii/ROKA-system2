using System.Globalization;

namespace ROKA_Employee_Management.Models;

/// <summary>
/// Who the "My Requests" page is for. The page is the same for everyone; only the wording (who reviews the
/// request) and the endpoints differ.
/// </summary>
public enum MyRequestsAudience
{
    /// <summary>/Admin/MyRequests: HR Admin or Super Admin, reviewed by a Super Admin.</summary>
    Admin,
    /// <summary>/Manager/MyRequests: reviewed by an HR Admin or Super Admin.</summary>
    Manager,
    /// <summary>/Requests/MyRequests: reviewed by the employee's Manager.</summary>
    Employee
}

/// <summary>
/// Everything Views/Shared/_MyRequestsPage.cshtml shows: the signed-in person's OWN leave, overtime and undertime
/// requests. Used by /Admin/MyRequests, /Manager/MyRequests and /Requests/MyRequests.
/// </summary>
public class MyRequestsViewModel
{
    public MyRequestsAudience Audience { get; set; } = MyRequestsAudience.Admin;

    // ---------------- Endpoints (set by each view; read by wwwroot/js/myrequests.js) ----------------

    public string CreateUrl { get; set; } = string.Empty;
    public string UpdateUrl { get; set; } = string.Empty;
    public string DeleteUrl { get; set; } = string.Empty;

    // ---------------- Stat cards ----------------

    /// <summary>"My Pending Requests": own requests still waiting for another Admin.</summary>
    public int PendingCount => Rows.Count(r => r.StatusKey == "pending");

    /// <summary>"Remaining Leave Balance": days still available this year, added up over the active leave types.</summary>
    public long RemainingLeaveDays { get; set; }

    /// <summary>"Sick Leave 10 · Vacation Leave 5" (tooltip of the leave card).</summary>
    public string LeaveBreakdown { get; set; } = string.Empty;

    /// <summary>"My Overtime (Month)": hours of APPROVED overtime that start in the current month.</summary>
    public decimal OvertimeHoursThisMonth { get; set; }

    // ---------------- Notification bell ----------------

    public int PendingAdminReview { get; set; }
    public bool HasNotifications => PendingAdminReview > 0;

    // ---------------- Table and popup ----------------

    /// <summary>Newest first (the page can re-sort).</summary>
    public List<MyRequestRow> Rows { get; set; } = new();

    /// <summary>Active leave types for the New Request popup.</summary>
    public List<LeaveTypeOption> LeaveTypes { get; set; } = new();

    /// <summary>Earliest date the New Request popup accepts (rule R9: no past dates; the server checks again).</summary>
    public string MinDate { get; set; } = string.Empty;

    /// <summary>Earliest date and time for overtime / undertime, "yyyy-MM-ddTHH:mm".</summary>
    public string MinDateTime { get; set; } = string.Empty;

    // ---------------- Prepared text ----------------

    public string LeaveLabel => $"{RemainingLeaveDays} {(RemainingLeaveDays == 1 ? "Day" : "Days")}";

    public string OvertimeLabel => OvertimeHoursThisMonth.ToString("0.0", CultureInfo.InvariantCulture) + " hrs";
}

/// <summary>One request of the signed-in Admin, already worded for the table and the details popup.</summary>
public class MyRequestRow
{
    /// <summary>"#LV-007", "#OT-003" or "#UT-002".</summary>
    public string RequestId { get; set; } = string.Empty;

    /// <summary>leave_request_id when a file is attached (RequestService R10), otherwise null.</summary>
    public int? AttachmentLeaveId { get; set; }

    /// <summary>Leave / Overtime / Undertime.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>The leave type ("Vacation Leave") for leave requests, otherwise empty.</summary>
    public string LeaveTypeName { get; set; } = string.Empty;

    public string DateAndDuration { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;

    /// <summary>pending / approved / rejected (used by the filter tabs and the pill colour).</summary>
    public string StatusKey { get; set; } = "pending";

    public string StatusLabel { get; set; } = "Pending";

    public string SubmittedOn { get; set; } = string.Empty;

    /// <summary>Who decided it (decided requests only).</summary>
    public string ReviewedBy { get; set; } = string.Empty;

    public string ReviewedOn { get; set; } = string.Empty;
    public string ReviewRemarks { get; set; } = string.Empty;

    /// <summary>"Waiting for another Admin or Super Admin", a reviewer's name, or the person who decided.</summary>
    public string ReviewerLabel { get; set; } = string.Empty;

    // ---------------- Edit popup (Pending requests only) ----------------

    /// <summary>The leave type id for leave requests, otherwise null.</summary>
    public int? LeaveTypeId { get; set; }

    /// <summary>"2026-12-22" for leave, "2026-12-22T18:00" for overtime / undertime (the input formats).</summary>
    public string StartValue { get; set; } = string.Empty;

    public string EndValue { get; set; } = string.Empty;

    public bool IsPending => StatusKey == "pending";

    /// <summary>Lower-case text the search box looks in.</summary>
    public string SearchText => string.Join(' ', new[]
    {
        RequestId, Type, LeaveTypeName, DateAndDuration, Reason, StatusLabel
    }.Where(s => !string.IsNullOrEmpty(s))).ToLowerInvariant();
}
