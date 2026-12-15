namespace ROKA_Employee_Management.Models;

/// <summary>Limits shared by the form and the rules in Services/AdminCoverageService.cs.</summary>
public static class CoverageRules
{
    public const int MaxReasonLength = 500;
    public const int MaxDepartmentName = 100;        // departments.department_name VARCHAR(100)
    public const int MaxDepartmentDescription = 255; // departments.description VARCHAR(255)
}

/// <summary>How a fallback manager is written on the Team Coverage page and on the dashboard.</summary>
public static class CoverageLabels
{
    /// <summary>
    /// "Alex Mercer (Mgr)", "Alex Mercer (Mgr, away)" or "Unassigned".
    /// issue is null for an eligible fallback, otherwise 'not a Manager' / 'inactive' / 'away'.
    /// </summary>
    public static string Fallback(string? name, string? issue)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Unassigned";
        if (issue == null) return name + " (Mgr)";
        return issue == "not a Manager" ? $"{name} ({issue})" : $"{name} (Mgr, {issue})";
    }

    /// <summary>The sentence behind the label, shown as a tooltip.</summary>
    public static string? FallbackProblem(string? name, string? issue) => issue switch
    {
        "not a Manager" => $"{name} is no longer a Manager, so this team routes to the Admin queue.",
        "inactive" => $"{name} is not active, so this team routes to the Admin queue.",
        "away" => $"{name} is marked as unavailable for review, so this team routes to the Admin queue.",
        _ => null
    };
}

/// <summary>Everything Views/Admin/Coverage.cshtml shows.</summary>
public class CoverageViewModel
{
    // ---------------- Stat cards (counted from the rows, so they always agree with the table) ----------------

    /// <summary>"Total Departments": every active department is one team.</summary>
    public int TotalTeams => Rows.Count;

    /// <summary>"Covered Teams": teams that have an ELIGIBLE fallback Manager (see Data/CoverageSql.cs).</summary>
    public int CoveredTeams => Rows.Count(r => r.IsCovered);

    /// <summary>"Uncovered Teams": requests of employees without an eligible direct Manager go to the Admin queue.</summary>
    public int UncoveredTeams => TotalTeams - CoveredTeams;

    /// <summary>"Multi-Team Managers": Managers who are the fallback of two or more teams.</summary>
    public int MultiTeamManagers => Rows
        .Where(r => r.FallbackManagerId != null && r.IsMultiTeam)
        .Select(r => r.FallbackManagerId)
        .Distinct()
        .Count();

    // ---------------- Notification bell ----------------

    public int PendingAdminReview { get; set; }
    public bool HasNotifications => PendingAdminReview > 0;

    // ---------------- Table and popup ----------------

    /// <summary>Teams that need attention first (uncovered), then A-Z.</summary>
    public List<CoverageRow> Rows { get; set; } = new();

    /// <summary>The Managers the popup lets you choose from (eligible ones only).</summary>
    public List<CoverageManagerOption> Managers { get; set; } = new();

    /// <summary>Inactive departments, A-Z, so they can be reactivated (R60).</summary>
    public List<CoverageRow> InactiveDepartments { get; set; } = new();

    /// <summary>Every active Manager with their availability and review load (R61).</summary>
    public List<ManagerAvailabilityRow> ManagerAvailability { get; set; } = new();

    public int AwayManagers => ManagerAvailability.Count(m => !m.ReviewAvailable);
}

/// <summary>One row of the "Manager Availability" panel.</summary>
public class ManagerAvailabilityRow
{
    public int EmployeeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string DepartmentName { get; set; } = string.Empty;
    public bool ReviewAvailable { get; set; }

    /// <summary>Active people whose manager_id is this Manager.</summary>
    public int DirectReports { get; set; }

    /// <summary>Active departments where this Manager is the fallback.</summary>
    public int CoversTeams { get; set; }

    /// <summary>Pending requests assigned to this Manager right now.</summary>
    public int PendingReviews { get; set; }

    public string StatusLabel => ReviewAvailable ? "Available" : "Away";
    public string ActionLabel => ReviewAvailable ? "Mark away" : "Mark available";
}

/// <summary>The New / Edit department popup exactly as the browser posts it. AdminCoverageService checks every field.</summary>
public class DepartmentInput
{
    public int? DepartmentId { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
}

/// <summary>One active department (Dapper maps the columns by alias) plus what the page prints from it.</summary>
public class CoverageRow
{
    public int DepartmentId { get; set; }
    public string DepartmentName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; }

    /// <summary>departments.fallback_manager_id and that person's name (null = nobody configured).</summary>
    public int? FallbackManagerId { get; set; }
    public string? FallbackName { get; set; }

    /// <summary>Why the configured fallback cannot review: 'not a Manager', 'inactive' or 'away'. Null = fine.</summary>
    public string? FallbackIssue { get; set; }

    /// <summary>How many active teams this fallback Manager covers (1 = only this one).</summary>
    public int FallbackCoversTeams { get; set; }

    /// <summary>Eligible Managers who have active direct reports in this department, separated by '|'.</summary>
    public string? DirectManagerNames { get; set; }

    /// <summary>Employees and Managers of this department whose record and login are both Active.</summary>
    public int ActiveStaff { get; set; }

    // ---------------- Prepared for the page ----------------

    /// <summary>Covered = an eligible fallback Manager is configured. Otherwise requests route to the Admin queue.</summary>
    public bool IsCovered => FallbackManagerId != null && FallbackIssue == null;

    public bool IsMultiTeam => FallbackManagerId != null && FallbackCoversTeams >= 2;

    public string StatusKey => IsCovered ? "covered" : "uncovered";
    public string StatusLabel => IsCovered ? "Covered" : "Uncovered → Admin Queue";

    public string FallbackLabel => CoverageLabels.Fallback(FallbackName, FallbackIssue);

    /// <summary>"Sarah Jenkins is not active, so ..." (empty when the fallback is fine).</summary>
    public string FallbackProblem => CoverageLabels.FallbackProblem(FallbackName, FallbackIssue) ?? string.Empty;

    public List<string> DirectManagers => string.IsNullOrEmpty(DirectManagerNames)
        ? new List<string>()
        : DirectManagerNames.Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>"Alex Mercer (Mgr)", "Alex Mercer (Mgr) +1" or "None Eligible".</summary>
    public string DirectLabel
    {
        get
        {
            var names = DirectManagers;
            if (names.Count == 0) return "None Eligible";
            return names.Count == 1 ? names[0] + " (Mgr)" : $"{names[0]} (Mgr) +{names.Count - 1}";
        }
    }

    /// <summary>All direct managers, for the tooltip and the search box.</summary>
    public string DirectTitle => DirectManagers.Count == 0 ? "No eligible Manager has direct reports here" : string.Join(", ", DirectManagers);

    public string StaffLabel => $"{ActiveStaff} Staff";

    /// <summary>"Edit" when the team is covered, "Assign" when it still needs a fallback.</summary>
    public string ActionLabel => IsCovered ? "Edit" : "Assign";

    /// <summary>Lower-case text the search box looks in.</summary>
    public string SearchText => string.Join(' ', new[]
    {
        DepartmentName, FallbackLabel, string.Join(' ', DirectManagers), StatusLabel
    }.Where(s => !string.IsNullOrEmpty(s))).ToLowerInvariant();
}

/// <summary>One choice in the "Fallback Manager" list of the popup.</summary>
public class CoverageManagerOption
{
    public int EmployeeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string DepartmentName { get; set; } = string.Empty;

    /// <summary>How many active teams this Manager already covers as fallback.</summary>
    public int CoversTeams { get; set; }

    /// <summary>"Alex Mercer · Engineering Dept" or "Alex Mercer · Engineering Dept · covers 2 teams".</summary>
    public string Label => CoversTeams <= 0
        ? $"{Name} · {DepartmentName}"
        : $"{Name} · {DepartmentName} · covers {CoversTeams} {(CoversTeams == 1 ? "team" : "teams")}";
}

/// <summary>The facts about a chosen Manager that rule R30 needs.</summary>
public class CoverageManager
{
    public int EmployeeId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string AccessRole { get; set; } = string.Empty;
    public string EmploymentStatus { get; set; } = string.Empty;
    public string? AccountStatus { get; set; }
    public bool ReviewAvailable { get; set; }
}

/// <summary>The popup exactly as the browser posts it. AdminCoverageService validates every field.</summary>
public class CoverageInput
{
    public int? DepartmentId { get; set; }

    /// <summary>The chosen Manager's employee id as text. Empty = remove the fallback (the team routes to the Admin queue).</summary>
    public string? FallbackManagerId { get; set; }

    /// <summary>Optional note that is saved in the audit event.</summary>
    public string? Reason { get; set; }
}

/// <summary>
/// One Pending request whose reviewer would change (or changed) because a team's coverage changed.
/// Filled by Data/AdminCoverageRepository.cs (the SQL decides, this is only the answer).
/// </summary>
public class ReroutePlanRow
{
    public string RequestType { get; set; } = string.Empty;   // Leave / Overtime / Undertime
    public int RequestId { get; set; }
    public int? CurrentReviewerId { get; set; }                // null = nobody (waits for an Admin)
    public string? CurrentReviewerRole { get; set; }           // access role of the current reviewer, if any
    public int? DirectManagerId { get; set; }                  // the requester's manager_id
    public int? TargetReviewerId { get; set; }                 // null = back to the Admin queue

    public bool FromAdminClaim => CurrentReviewerRole is "Admin" or "Super Admin";
}

/// <summary>How many Pending requests a coverage change moves, and where they go.</summary>
public class CoverageImpact
{
    /// <summary>To the new fallback Manager.</summary>
    public int ToFallback { get; set; }

    /// <summary>To the employee's own eligible direct Manager.</summary>
    public int ToDirectManager { get; set; }

    /// <summary>Back to the Admin queue (nobody eligible).</summary>
    public int ToAdminQueue { get; set; }

    /// <summary>Of the moved requests, how many an Admin had claimed (the claim ends because a Manager now covers them).</summary>
    public int AdminClaimsReleased { get; set; }

    public int Total => ToFallback + ToDirectManager + ToAdminQueue;

    public static CoverageImpact From(IEnumerable<ReroutePlanRow> plan)
    {
        var impact = new CoverageImpact();
        foreach (var row in plan)
        {
            if (row.TargetReviewerId == null) impact.ToAdminQueue++;
            else if (row.TargetReviewerId == row.DirectManagerId) impact.ToDirectManager++;
            else impact.ToFallback++;

            if (row.FromAdminClaim && row.TargetReviewerId != null) impact.AdminClaimsReleased++;
        }
        return impact;
    }
}

/// <summary>What the confirm step of the popup shows before anything is saved.</summary>
public record CoveragePreview(string Title, List<string> Lines, CoverageImpact Impact, bool NoChange);
