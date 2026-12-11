namespace ROKA_Employee_Management.Models;

/// <summary>What the "Change password" popup sends (the three password boxes).</summary>
public class PasswordInput
{
    public string? CurrentPassword { get; set; }
    public string? NewPassword { get; set; }
    public string? ConfirmPassword { get; set; }
}

/// <summary>The login of the person who is changing their own password (Dapper fills it from the SQL columns).</summary>
public class PasswordCredential
{
    public int EmployeeId { get; set; }
    public string EmploymentStatus { get; set; } = string.Empty;
    public string AccountStatus { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
}
