using System.Globalization;

namespace ROKA_Employee_Management.Models;

/// <summary>Everything the Admin Review Queue page (Views/Admin/ReviewQueue.cshtml) shows.</summary>
public class ReviewQueueViewModel
{
    // ---------------- Stat cards ----------------

    /// <summary>"Pending Admin Queue" card = PendingManager + PendingUncovered.</summary>
    public int PendingTotal => PendingManager + PendingUncovered;

    /// <summary>
    /// "Personal Requests" card: Pending requests filed by Managers, HR Admins and Super Admins
    /// (the HR Admin / Super Admin ones only for a Super Admin, rule R11).
    /// </summary>
    public int PendingManager { get; set; }

    /// <summary>
    /// "Uncovered Team Requests" card: Pending requests of Employees who have no manager
    /// and no fallback manager (rule R5 in RequestService), so nobody but an Admin can review them.
    /// </summary>
    public int PendingUncovered { get; set; }

    /// <summary>"Decided This Month" card: requests an Admin approved or rejected this calendar month.</summary>
    public int DecidedThisMonth { get; set; }

    // ---------------- Table ----------------

    /// <summary>Pending requests first (newest first), then the latest decisions.</summary>
    public List<ReviewQueueItem> Items { get; set; } = new();

    /// <summary>How many decided requests the table keeps (the newest ones). Shown in the footnote.</summary>
    public int DecisionLimit { get; set; }

    public bool HasNotifications => PendingTotal > 0;
}

/// <summary>One table row.</summary>
public class ReviewQueueItem
{
    public string RequestId { get; set; } = string.Empty;       // "#LV-005", "#OT-002", "#UT-001"
    public int? AttachmentLeaveId { get; set; }                 // leave_request_id when a file is attached (R10)
    public string RequestType { get; set; } = string.Empty;     // see RequestTypes
    public string RequesterName { get; set; } = string.Empty;
    public string RequesterRole { get; set; } = string.Empty;   // Employee / Manager / Admin / Super Admin
    public string DepartmentName { get; set; } = string.Empty;

    /// <summary>Short form for the table: "Dec 18–20 · 3 days" or "Nov 29 · 18:00–20:30 (2.5 hrs)".</summary>
    public string Interval { get; set; } = string.Empty;

    /// <summary>Long form with the year, for the popups: "Dec 18, 2026 – Dec 20, 2026 (3 days)".</summary>
    public string Details { get; set; } = string.Empty;

    public string Reason { get; set; } = string.Empty;
    public DateTime SubmittedAt { get; set; }

    /// <summary>Pending, Approved or Rejected.</summary>
    public string Status { get; set; } = RequestStatus.Pending.ToString();

    public int? AssignedReviewerId { get; set; }
    public string? AssignedReviewerName { get; set; }
    public bool ClaimedByMe { get; set; }

    public string? ReviewerName { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewRemarks { get; set; }

    // ---------------- Derived values the view uses ----------------

    public bool IsPending => Status == nameof(RequestStatus.Pending);
    /// <summary>
    /// A Manager's, HR Admin's or Super Admin's own request. These always go to an administrator (R5, R11),
    /// so they are counted on the "Personal Requests" card, never as an uncovered team.
    /// </summary>
    public bool IsPersonalRequest => RequesterRole != Services.Roles.Employee;

    /// <summary>manager = a personal request (Manager or above), uncovered = an Employee nobody else can review.</summary>
    public string ScopeKey => IsPersonalRequest ? "manager" : "uncovered";

    /// <summary>"Manager · Personal Request", "HR Admin · Personal Request" or "Employee · Uncovered Dept".</summary>
    public string RouteLabel => IsPersonalRequest
        ? $"{Services.Roles.Label(RequesterRole)} · Personal Request"
        : "Employee · Uncovered Dept";

    public bool IsUnclaimed => IsPending && AssignedReviewerId == null;
    public bool ClaimedByOther => IsPending && AssignedReviewerId != null && !ClaimedByMe;

    /// <summary>none / me / other / decided: drives the button in the Action column.</summary>
    public string ClaimState => !IsPending ? "decided" : IsUnclaimed ? "none" : ClaimedByMe ? "me" : "other";

    /// <summary>The "Claim Status" column.</summary>
    public string ClaimLabel => !IsPending
        ? Status + " (Immutable)"
        : IsUnclaimed ? "Unassigned (Claimable)"
        : ClaimedByMe ? "Claimed by Me"
        : "Claimed by " + (AssignedReviewerName ?? "another Admin");

    /// <summary>Everything the search box looks at (lower case).</summary>
    public string SearchText => string.Join(' ', new[]
    {
        RequestId, RequestType, RequesterName, RequesterRole, DepartmentName, RouteLabel,
        Interval, Reason, Status, ClaimLabel, ReviewerName ?? string.Empty
    }).ToLowerInvariant();

    /// <summary>
    /// What "Newest first" sorts by: when the request was decided, or when it was filed
    /// while it is still Pending (the tabs never mix the two).
    /// </summary>
    public long SortTicks => (IsPending ? SubmittedAt : ReviewedAt ?? SubmittedAt).Ticks;

    // ---------------- Date text ----------------

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    /// <summary>The short date text of one request, same wording as the mockup.</summary>
    public static string DescribeInterval(RequestOverview r)
    {
        if (r.IsLeave)
        {
            var days = $"{r.RequestedDays} {(r.RequestedDays == 1 ? "day" : "days")}";
            if (r.StartAt.Date == r.EndAt.Date) return $"{r.StartAt.ToString("MMM d", C)} · {days}";
            if (r.StartAt.Month == r.EndAt.Month && r.StartAt.Year == r.EndAt.Year)
                return $"{r.StartAt.ToString("MMM d", C)}–{r.EndAt.Day} · {days}";
            return $"{r.StartAt.ToString("MMM d", C)} – {r.EndAt.ToString("MMM d", C)} · {days}";
        }

        return Services.RequestService.DescribeTimeSpan(r.StartAt, r.EndAt, r.RequestedMinutes);
    }
}

/// <summary>One row of the review queue query: a request plus the requester's department.</summary>
public class ReviewQueueRow : RequestOverview
{
    public string DepartmentName { get; set; } = string.Empty;
}

/// <summary>Raw counts for the stat cards (one row, filled by Data/AdminRepository.cs).</summary>
public class ReviewQueueStats
{
    public long PendingManager { get; set; }
    public long PendingUncovered { get; set; }
    public long DecidedThisMonth { get; set; }
}
