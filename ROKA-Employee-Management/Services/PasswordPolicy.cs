using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services;

/// <summary>
/// The one place that knows what a valid password is and how it is hashed.
/// Used by account creation and password reset (AdminAccountService) and by the
/// login / Change Password pages (AccountController).
/// </summary>
public static class PasswordPolicy
{
    // Same cost as the demo hashes in the seed scripts ($2a$11$...).
    private const int WorkFactor = 11;

    public static string Requirement =>
        $"{AccountRules.MinPasswordLength}-{AccountRules.MaxPasswordLength} characters with at least one letter and one number";

    /// <summary>Returns null when the password is acceptable, otherwise the reason it is not.</summary>
    public static string? Validate(string? password)
    {
        password ??= string.Empty;
        if (password.Length < AccountRules.MinPasswordLength
            || password.Length > AccountRules.MaxPasswordLength
            || !password.Any(char.IsLetter)
            || !password.Any(char.IsDigit))
        {
            return $"The password needs {Requirement}.";
        }
        return null;
    }

    public static string Hash(string password) => BCrypt.Net.BCrypt.HashPassword(password, WorkFactor);

    /// <summary>True when the password matches the stored BCrypt hash. A damaged hash never matches.</summary>
    public static bool Verify(string password, string passwordHash)
    {
        try
        {
            return BCrypt.Net.BCrypt.Verify(password, passwordHash);
        }
        catch (BCrypt.Net.SaltParseException)
        {
            return false;
        }
    }
}
