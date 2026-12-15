using System.Globalization;

namespace ROKA_Employee_Management.Models;

/// <summary>Limits for the Leave Balances page (checked again in AdminLeaveBalanceService).</summary>
public static class LeaveBalanceRules
{
    public const int MaxDays = 365;          // entitlement and carryover, whole days
    public const int MaxAdjustment = 365;    // signed adjustment: -365 to +365
    public const int MaxReasonLength = 500;
    public const int YearsAhead = 2;         // the page shows this year and the next two
}

/// <summary>Everything Views/Admin/LeaveBalances.cshtml shows.</summary>
public class LeaveBalancesViewModel
{
    public int Year { get; set; }
    public List<int> Years { get; set; } = new();
    public List<LeaveBalanceAdminRow> Rows { get; set; } = new();

    /// <summary>Department names that appear in the rows (for the filter).</summary>
    public List<string> Departments { get; set; } = new();

    /// <summary>Active employees x active leave types that have no balance row for <see cref="Year"/> yet.</summary>
    public int MissingBalances { get; set; }

    /// <summary>True for a Super Admin viewer: HR Admin balances are listed too.</summary>
    public bool CanManageHrAdmins { get; set; }

    /// <summary>R58: carryover into <see cref="Year"/> can be applied now (this year always, next year from December).</summary>
    public bool CarryoverAllowed { get; set; }

    /// <summary>R58: balances of <see cref="Year"/> whose carryover would change if it were applied now.</summary>
    public int CarryoverPending { get; set; }

    /// <summary>Why the Apply Carryover button is disabled, or what it will do (tooltip).</summary>
    public string CarryoverNote { get; set; } = string.Empty;

    /// <summary>Only used for the notification bell in the layout.</summary>
    public int PendingAdminReview { get; set; }
    public bool HasNotifications => PendingAdminReview > 0;

    public int EmployeesListed => Rows.Select(r => r.EmployeeId).Distinct().Count();
    public int AdjustedBalances => Rows.Count(r => r.AdjustmentDays != 0 || r.CarryoverDays != 0);
}

/// <summary>One employee x leave type x year. Dapper fills the settable properties.</summary>
public class LeaveBalanceAdminRow
{
    public int EmployeeId { get; set; }
    public string EmployeeNo { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string AccessRole { get; set; } = string.Empty;
    public string DepartmentName { get; set; } = string.Empty;
    public int LeaveTypeId { get; set; }
    public string LeaveTypeName { get; set; } = string.Empty;
    public int BalanceYear { get; set; }
    public int EntitlementDays { get; set; }
    public int CarryoverDays { get; set; }
    public int AdjustmentDays { get; set; }
    public int MaxCarryoverDays { get; set; }
    public bool AllowAdjustments { get; set; }
    public int UsedDays { get; set; }
    public int PendingDays { get; set; }

    // ---------------- Prepared for the page ----------------

    /// <summary>Entitlement + carryover + adjustment (same as v_employee_leave_balances.total_days).</summary>
    public int TotalDays => EntitlementDays + CarryoverDays + AdjustmentDays;

    /// <summary>Total minus Approved days. Pending requests do not reserve days.</summary>
    public int AvailableDays => TotalDays - UsedDays;

    public string RoleLabel => ROKA_Employee_Management.Services.Roles.Label(AccessRole);

    public string AdjustmentLabel => AdjustmentDays switch
    {
        > 0 => "+" + AdjustmentDays.ToString(CultureInfo.InvariantCulture),
        _ => AdjustmentDays.ToString(CultureInfo.InvariantCulture)
    };

    public string SearchText => string.Join(' ', FullName, EmployeeNo, DepartmentName, LeaveTypeName, RoleLabel).ToLowerInvariant();
}

/// <summary>
/// The Edit balance popup. Numbers arrive as text so "abc" gives a friendly message
/// instead of a model-binding error (same idea as LeaveTypeInput).
/// </summary>
public class LeaveBalanceInput
{
    public int? EmployeeId { get; set; }
    public int? LeaveTypeId { get; set; }
    public int? Year { get; set; }
    public string? Entitlement { get; set; }
    public string? Carryover { get; set; }
    public string? Adjustment { get; set; }
    public string? Reason { get; set; }
}

/// <summary>Validated values to save.</summary>
public record LeaveBalanceValues(int EmployeeId, int LeaveTypeId, int Year, int Entitlement, int Carryover, int Adjustment, string Reason);
