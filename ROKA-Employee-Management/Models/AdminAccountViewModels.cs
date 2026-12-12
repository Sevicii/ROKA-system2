using System.Globalization;

namespace ROKA_Employee_Management.Models;

/// <summary>Limits and choices shared by the Accounts &amp; Profiles page and Services/AdminAccountService.cs.</summary>
public static class AccountRules
{
    /// <summary>employees.employment_type is free text in the database; the form offers these.</summary>
    public static readonly string[] EmploymentTypes = { "Regular", "Probationary", "Contractual", "Part-time" };

    public const int MaxNameLength = 100;
    public const int MaxEmailLength = 254;
    public const decimal MaxWagePerDay = 1_000_000m;
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 64;
}

/// <summary>Everything the Accounts &amp; Profiles page (Views/Admin/Accounts.cshtml) shows.</summary>
public class AdminAccountsViewModel
{
    // ---------------- Stat cards ----------------
    // "Active" = the employee record AND the login are both Active (same meaning as the dashboard).

    public int ActiveManagers { get; set; }
    public int ActiveEmployees { get; set; }
    public int ActiveStaff => ActiveManagers + ActiveEmployees + ActiveHrAdmins;

    /// <summary>Active HR Admin accounts. Always 0 for an HR Admin viewer (HR Admins are only listed for a Super Admin).</summary>
    public int ActiveHrAdmins { get; set; }

    /// <summary>
    /// True when the person viewing the page is a Super Admin. Only then does the page offer
    /// the "HR Admin" role, the HR Admins filter tab and HR Admin rows (workflow section 12).
    /// The server checks the same rule again on every save (AdminAccountService R15).
    /// </summary>
    public bool CanManageHrAdmins { get; set; }

    /// <summary>Employees and Managers who cannot log in (record or login is Inactive).</summary>
    public int InactiveAccounts { get; set; }

    /// <summary>Only used for the notification bell in the layout.</summary>
    public int PendingAdminReview { get; set; }
    public bool HasNotifications => PendingAdminReview > 0;

    // ---------------- Directory + form choices ----------------

    public List<AccountRow> Rows { get; set; } = new();
    public List<AccountDepartmentOption> Departments { get; set; } = new();
    public List<AccountManagerOption> Managers { get; set; } = new();
    public IReadOnlyList<string> EmploymentTypes => AccountRules.EmploymentTypes;
}

/// <summary>
/// One directory row. Dapper fills the settable properties from Data/AdminAccountRepository.cs;
/// the read-only properties below only prepare text for the page.
/// </summary>
public class AccountRow
{
    public int EmployeeId { get; set; }
    public string EmployeeNo { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string AccessRole { get; set; } = string.Empty;
    public string JobTitle { get; set; } = string.Empty;
    public int DepartmentId { get; set; }
    public string DepartmentName { get; set; } = string.Empty;
    public int? ManagerId { get; set; }
    public string? ManagerName { get; set; }

    /// <summary>Departments this person is the fallback manager of (comma separated), if any.</summary>
    public string? FallbackForNames { get; set; }

    public decimal WagePerDay { get; set; }
    public string EmploymentType { get; set; } = string.Empty;
    public DateTime HireDate { get; set; }
    public string EmploymentStatus { get; set; } = string.Empty;

    /// <summary>NULL when the employee has no login account at all.</summary>
    public string? AccountStatus { get; set; }
    public DateTime? CreatedAt { get; set; }

    // ---------------- Set by Services/AdminAccountService.cs (not read from SQL) ----------------

    /// <summary>True when the viewer may reset this person's password (AdminAccountService R57).</summary>
    public bool CanResetPassword { get; set; }

    /// <summary>A Super Admin row: listed for Super Admins, but profile, role and status can't be changed here (R15).</summary>
    public bool IsProtected { get; set; }

    // ---------------- Prepared for the page ----------------

    public string FullName => $"{FirstName} {LastName}";

    /// <summary>Same rule as login: both the employee record and the login must be Active.</summary>
    public bool IsActive => EmploymentStatus == "Active" && AccountStatus == "Active";
    public string StatusLabel => IsActive ? "Active" : "Inactive";

    /// <summary>"Employee", "Manager", "HR Admin" or "Super Admin" (the stored value "Admin" is shown as HR Admin).</summary>
    public string RoleLabel => ROKA_Employee_Management.Services.Roles.Label(AccessRole);

    /// <summary>"Engineering · Fallback: Engineering" for a Manager, "Engineering · Mgr: Alex Mercer" for an Employee.</summary>
    public string DepartmentAndManager
    {
        get
        {
            const string dot = " · ";
            if (AccessRole == ROKA_Employee_Management.Services.Roles.SuperAdmin)
                return DepartmentName + dot + "Super Admin";
            if (AccessRole == ROKA_Employee_Management.Services.Roles.HrAdmin)
                return DepartmentName + dot + "HR Admin";
            if (AccessRole == "Manager")
                return string.IsNullOrWhiteSpace(FallbackForNames) ? DepartmentName : DepartmentName + dot + "Fallback: " + FallbackForNames;
            return string.IsNullOrWhiteSpace(ManagerName) ? DepartmentName + dot + "No manager" : DepartmentName + dot + "Mgr: " + ManagerName;
        }
    }

    /// <summary>"₱1,200/day" (centavos only when there are some).</summary>
    public string WageLabel =>
        "₱" + (WagePerDay == decimal.Truncate(WagePerDay)
            ? WagePerDay.ToString("N0", CultureInfo.InvariantCulture)
            : WagePerDay.ToString("N2", CultureInfo.InvariantCulture)) + "/day";

    /// <summary>Plain number for the edit form ("1200.00").</summary>
    public string WageRaw => WagePerDay.ToString("0.00", CultureInfo.InvariantCulture);

    public string HireDateIso => HireDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string HireDateLabel => HireDate.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
    public string CreatedLabel => CreatedAt?.ToString("MMM d, yyyy", CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Lower-case text the search box looks in.</summary>
    public string SearchText => string.Join(' ', new[]
    {
        FullName, Email, EmployeeNo, AccessRole, RoleLabel, DepartmentName, ManagerName, JobTitle
    }.Where(s => !string.IsNullOrEmpty(s))).ToLowerInvariant();
}

public class AccountDepartmentOption
{
    public int DepartmentId { get; set; }
    public string DepartmentName { get; set; } = string.Empty;
}

/// <summary>An Active Manager an Employee can report to.</summary>
public class AccountManagerOption
{
    public int EmployeeId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public int DepartmentId { get; set; }
}

/// <summary>Raw counts for the stat cards (one row, filled by Data/AdminAccountRepository.cs).</summary>
public class AccountStats
{
    public long ActiveManagers { get; set; }
    public long ActiveEmployees { get; set; }
    public long ActiveHrAdmins { get; set; }
    public long InactiveAccounts { get; set; }
}

/// <summary>What still depends on a Manager (checked before a Manager is moved, demoted or deactivated).</summary>
public class AccountManagerLoad
{
    public long ActiveReports { get; set; }
    public string? FallbackFor { get; set; }
    public long PendingAssigned { get; set; }
}

/// <summary>The create / edit form exactly as the browser posts it. AdminAccountService validates every field.</summary>
public class AccountInput
{
    public int? EmployeeId { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Email { get; set; }
    public string? JobTitle { get; set; }
    public string? Role { get; set; }
    public int? DepartmentId { get; set; }
    public int? ManagerId { get; set; }

    /// <summary>Text, parsed with the invariant culture ("1200.50").</summary>
    public string? WagePerDay { get; set; }
    public string? EmploymentType { get; set; }

    /// <summary>yyyy-MM-dd</summary>
    public string? HireDate { get; set; }

    /// <summary>Temporary password, only used when creating an account.</summary>
    public string? Password { get; set; }
}

/// <summary>The checked values that are written to the database.</summary>
public record AccountValues(
    string FirstName,
    string LastName,
    string Email,
    string JobTitle,
    string AccessRole,
    int DepartmentId,
    int? ManagerId,
    decimal WagePerDay,
    string EmploymentType,
    DateTime HireDate);
