namespace ROKA_Employee_Management.Services;

/// <summary>
/// The four access roles, exactly as stored in employees.access_role and in the login cookie.
/// "Admin" is the HR Admin role (shown to people as "HR Admin").
/// HR Admin and Super Admin share the Admin pages; only a Super Admin may create or
/// maintain HR Admin accounts and decide HR Admin / Super Admin requests.
/// </summary>
public static class Roles
{
    public const string Employee = "Employee";
    public const string Manager = "Manager";
    public const string HrAdmin = "Admin";
    public const string SuperAdmin = "Super Admin";

    /// <summary>For [Authorize(Roles = ...)]: either admin role.</summary>
    public const string AdminRoles = HrAdmin + "," + SuperAdmin;

    public static bool IsAdmin(string? role) => role is HrAdmin or SuperAdmin;

    public static bool IsSuperAdmin(string? role) => role == SuperAdmin;

    public static bool IsKnown(string? role) => role is Employee or Manager or HrAdmin or SuperAdmin;

    /// <summary>The name people see: "Admin" is shown as "HR Admin".</summary>
    public static string Label(string? role) => role switch
    {
        HrAdmin => "HR Admin",
        null or "" => "Unknown",
        _ => role
    };
}
