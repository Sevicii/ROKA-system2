namespace ROKA_Employee_Management.Models;

/// <summary>Everything the Admin dashboard (Views/Admin/Index.cshtml) shows.</summary>
public class AdminDashboardViewModel
{
    // ---------------- Stat cards ----------------

    /// <summary>"Pending Admin Review" card: Pending Manager requests and requests of uncovered employees.</summary>
    public int PendingAdminReview { get; set; }

    /// <summary>"Active Accounts" card: Active employee records that also have an Active login.</summary>
    public int ActiveManagers { get; set; }
    public int ActiveEmployees { get; set; }
    public int ActiveAccounts => ActiveManagers + ActiveEmployees;

    /// <summary>"Department Coverage" card. Each active department is one team.</summary>
    public int TotalTeams { get; set; }
    public int CoveredTeams { get; set; }
    public int UncoveredTeams => Math.Max(0, TotalTeams - CoveredTeams);

    /// <summary>
    /// "Carryover to Apply" card: leave balances whose carryover differs from what the previous year's
    /// unused days allow (rule R58, Services/AdminLeaveBalanceService.cs). Applied on the Leave Balances page.
    /// </summary>
    public int PendingCarryovers { get; set; }

    /// <summary>The balance year the "Carryover to Apply" card links to.</summary>
    public int CarryoverYear { get; set; }

    // ---------------- Panels ----------------

    /// <summary>Coverage table rows: uncovered departments first, then A-Z.</summary>
    public List<DepartmentCoverageItem> Coverage { get; set; } = new();

    /// <summary>The review queue, NEWEST FIRST.</summary>
    public List<AdminQueueItem> Queue { get; set; } = new();

    public bool HasNotifications => PendingAdminReview > 0;
}

public class DepartmentCoverageItem
{
    public int DepartmentId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? FallbackManagerName { get; set; }

    /// <summary>Active employees in this department that have no manager (they report to the fallback).</summary>
    public int DirectReports { get; set; }

    /// <summary>
    /// A team is covered when it has an ELIGIBLE fallback Manager (workflow section 10): a Manager whose
    /// record and login are Active and who is not marked away. This is the same rule the Team Coverage page
    /// uses (Data/CoverageSql.cs). Without one, requests of employees who have no eligible direct Manager
    /// wait for an Admin.
    /// </summary>
    public bool IsCovered { get; set; }

    /// <summary>Why the configured fallback cannot review ('not a Manager', 'inactive', 'away'); null when fine or none.</summary>
    public string? FallbackIssue { get; set; }

    /// <summary>"Alex Mercer (Mgr)", "Alex Mercer (Mgr, away)" or "Unassigned".</summary>
    public string FallbackLabel => CoverageLabels.Fallback(FallbackManagerName, FallbackIssue);
}

public class AdminQueueItem
{
    public string RequestId { get; set; } = string.Empty;   // "#LV-005", "#OT-002", "#UT-001"
    public string RequestType { get; set; } = string.Empty; // see RequestTypes
    public string RequesterName { get; set; } = string.Empty;
    public string RequesterRole { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;     // "Dec 15, 2026 – Dec 18, 2026 (4 days)"
    public string Reason { get; set; } = string.Empty;
    public DateTime SubmittedAt { get; set; }

    public int? AssignedReviewerId { get; set; }
    public string? AssignedReviewerName { get; set; }

    /// <summary>True when the logged-in Admin has claimed this request.</summary>
    public bool ClaimedByMe { get; set; }

    // Personal requests (Manager, HR Admin, Super Admin) and requests of employees without any reviewer
    // reach the Admin queue.
    public bool IsPersonalRequest => RequesterRole != Services.Roles.Employee;
    public string ScopeKey => IsPersonalRequest ? "manager" : "uncovered";
    public string ScopeLabel => IsPersonalRequest ? Services.Roles.Label(RequesterRole) : "Employee (Uncovered)";

    public bool IsUnclaimed => AssignedReviewerId == null;
    public bool ClaimedByOther => AssignedReviewerId != null && !ClaimedByMe;

    public string ClaimState => IsUnclaimed ? "none" : ClaimedByMe ? "me" : "other";
    public string AssignedLabel => IsUnclaimed
        ? "Unassigned (Claimable)"
        : ClaimedByMe ? "Claimed by Admin (Me)" : "Claimed by " + AssignedReviewerName;
}

/// <summary>Raw counts for the stat cards (one row, filled by Data/AdminRepository.cs).</summary>
public class AdminStats
{
    public long PendingAdminReview { get; set; }
    public long ActiveManagers { get; set; }
    public long ActiveEmployees { get; set; }
    public long TotalTeams { get; set; }
    public long CoveredTeams { get; set; }
}

/// <summary>One department row from Data/AdminRepository.cs.</summary>
public class DepartmentCoverageRow
{
    public int DepartmentId { get; set; }
    public string DepartmentName { get; set; } = string.Empty;
    public string? FallbackManagerName { get; set; }
    public string? FallbackIssue { get; set; }   // see Data/CoverageSql.cs
    public long DirectReports { get; set; }
}
