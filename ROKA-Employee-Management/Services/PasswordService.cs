using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// The rules for "Change password" in the profile menu (every role: Employee, Manager and HR Admin change their OWN
    /// password here; an HR Admin setting a password for somebody else is the Edit popup on Accounts &amp; Profiles, R16).
    ///
    /// R45 Active person    The employee record AND the login must be Active (same as logging in).
    /// R46 Current password The current password must be typed correctly (checked against the stored BCrypt hash).
    /// R47 New password     8-64 characters with at least one letter and one number (same limits as AccountRules).
    /// R48 Really new       The new password cannot be the same as the current one.
    /// R49 Confirmed        The "confirm" box must repeat the new password.
    /// R50 Saved safely     Only a BCrypt hash is stored. It replaces the old hash only if that hash did not change
    ///                      meanwhile, in one transaction with an "account.password_changed" audit entry, which never
    ///                      holds a password or a hash. The person stays logged in on this device; other devices keep
    ///                      their login until they log out (the login cookie does not store the password).
    ///
    /// Every method returns the same RequestResult as the other services plus the name of the box to highlight
    /// (currentPassword, newPassword, confirmPassword or null).
    /// </summary>
    public class PasswordService
    {
        // Same cost as the demo hashes in the seed scripts ($2a$11$...).
        private const int PasswordWorkFactor = 11;

        // Only so a huge request body is not hashed; real passwords are far shorter.
        private const int MaxCurrentPasswordLength = 256;

        private readonly PasswordRepository _passwords;

        public PasswordService(PasswordRepository passwords)
        {
            _passwords = passwords;
        }

        public async Task<(RequestResult Result, string? Field)> ChangeAsync(int employeeId, PasswordInput? input)
        {
            var current = input?.CurrentPassword ?? string.Empty;
            var newPassword = input?.NewPassword ?? string.Empty;
            var confirm = input?.ConfirmPassword ?? string.Empty;

            var credential = await _passwords.GetCredentialAsync(employeeId);
            if (credential == null)
                return (RequestResult.Forbidden("Your login account could not be found. Log in again."), null);

            // R45
            if (credential.EmploymentStatus != "Active" || credential.AccountStatus != "Active")
                return (RequestResult.Forbidden("Your account is inactive. Contact your HR administrator."), null);

            // Input that can be checked without the database hash comes first (BCrypt is slow on purpose).
            if (current.Length == 0)
                return (RequestResult.Invalid("Enter your current password."), "currentPassword");

            // R47
            if (newPassword.Length < AccountRules.MinPasswordLength
                || newPassword.Length > AccountRules.MaxPasswordLength
                || !newPassword.Any(char.IsLetter)
                || !newPassword.Any(char.IsDigit))
            {
                return (RequestResult.Invalid(
                    $"The new password needs {AccountRules.MinPasswordLength}-{AccountRules.MaxPasswordLength} characters with at least one letter and one number."),
                    "newPassword");
            }

            // R49
            if (!string.Equals(newPassword, confirm, StringComparison.Ordinal))
                return (RequestResult.Invalid("The two new passwords don't match."), "confirmPassword");

            // R46
            if (current.Length > MaxCurrentPasswordLength || !PasswordMatches(current, credential.PasswordHash))
                return (RequestResult.Invalid("Your current password is not correct."), "currentPassword");

            // R48
            if (string.Equals(newPassword, current, StringComparison.Ordinal))
                return (RequestResult.Invalid("The new password must be different from your current password."), "newPassword");

            // R50
            var newHash = BCrypt.Net.BCrypt.HashPassword(newPassword, PasswordWorkFactor);
            var saved = await _passwords.ChangePasswordAsync(employeeId, credential.PasswordHash, newHash);
            if (!saved)
                return (RequestResult.Conflict("Your password was changed somewhere else a moment ago. Close this window and try again."), null);

            return (RequestResult.Success("Your password was changed. Use the new password the next time you log in."), null);
        }

        private static bool PasswordMatches(string password, string passwordHash)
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
}
