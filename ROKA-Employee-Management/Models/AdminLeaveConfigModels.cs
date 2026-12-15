using System.Globalization;

namespace ROKA_Employee_Management.Models;

/// <summary>Limits shared by the form and the rules in Services/AdminLeaveConfigService.cs.</summary>
public static class LeaveTypeRules
{
    public const int MaxNameLength = 50;            // leave_types.leave_type_name VARCHAR(50)
    public const int MaxDescriptionLength = 255;    // leave_types.description VARCHAR(255)
    public const int MaxDays = 365;                 // entitlement and carryover, in whole days
}

/// <summary>Everything Views/Admin/LeaveConfig.cshtml shows.</summary>
public class LeaveConfigViewModel
{
    // ---------------- Stat cards ----------------

    public int ActiveTypes { get; set; }
    public int InactiveTypes { get; set; }

    /// <summary>
    /// "Carryover to Apply" card: balances of <see cref="CarryoverYear"/> whose carryover differs from the
    /// previous year's unused days (rule R58). Same number as on the dashboard; applied on Leave Balances.
    /// </summary>
    public int PendingCarryovers { get; set; }

    public int CarryoverYear { get; set; }

    // ---------------- Notification bell ----------------

    public int PendingAdminReview { get; set; }
    public bool HasNotifications => PendingAdminReview > 0;

    // ---------------- Table ----------------

    public List<LeaveTypeRow> Rows { get; set; } = new();
}

/// <summary>One leave type (Dapper maps the columns by alias) plus what the page prints from it.</summary>
public class LeaveTypeRow
{
    public int LeaveTypeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsPaid { get; set; }
    public int EntitlementDays { get; set; }
    public int MaxCarryoverDays { get; set; }
    public bool AllowAdjustments { get; set; }
    public bool IsActive { get; set; }

    /// <summary>Requests of this type waiting for a decision (they block deactivation, rule R24).</summary>
    public int PendingRequests { get; set; }

    /// <summary>All requests ever filed with this type.</summary>
    public int TotalRequests { get; set; }

    /// <summary>Employees that have a balance of this type this year.</summary>
    public int EmployeesWithBalance { get; set; }

    // ---------------- Prepared for the page ----------------

    public string StatusLabel => IsActive ? "Active" : "Inactive";

    /// <summary>"15 Days / yr" ("1 Day / yr").</summary>
    public string EntitlementLabel =>
        $"{EntitlementDays.ToString("N0", CultureInfo.InvariantCulture)} {(EntitlementDays == 1 ? "Day" : "Days")} / yr";

    /// <summary>"Max 5 Days Carryover" or "No Carryover".</summary>
    public string CarryoverLabel => MaxCarryoverDays <= 0
        ? "No Carryover"
        : $"Max {MaxCarryoverDays.ToString("N0", CultureInfo.InvariantCulture)} {(MaxCarryoverDays == 1 ? "Day" : "Days")} Carryover";

    public string AdjustmentsLabel => AllowAdjustments ? "Allowed (Audited)" : "Not allowed";

    public string PaidLabel => IsPaid ? "Paid" : "Unpaid";

    /// <summary>Lower-case text the search box looks in.</summary>
    public string SearchText => string.Join(' ', new[]
    {
        Name, Description, PaidLabel, EntitlementLabel, CarryoverLabel, AdjustmentsLabel
    }.Where(s => !string.IsNullOrEmpty(s))).ToLowerInvariant();
}

/// <summary>The create / edit form exactly as the browser posts it. AdminLeaveConfigService validates every field.</summary>
public class LeaveTypeInput
{
    public int? LeaveTypeId { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }

    /// <summary>"Paid" or "Unpaid".</summary>
    public string? Pay { get; set; }

    /// <summary>Whole days as text, so "abc" or "1.5" is a friendly message instead of a binding error.</summary>
    public string? EntitlementDays { get; set; }
    public string? MaxCarryoverDays { get; set; }

    public bool AllowAdjustments { get; set; }
}

/// <summary>The checked values the repository saves.</summary>
public record LeaveTypeValues(string Name, string? Description, bool IsPaid, int EntitlementDays,
    int MaxCarryoverDays, bool AllowAdjustments);
