using System.Globalization;
using System.Text.RegularExpressions;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// The rules for the Accounts &amp; Profiles page. Same idea as RequestService and AdminService:
    /// the database checks nothing except UNIQUE / FOREIGN KEY, controllers call these methods, and
    /// these methods call the repository only after the rules pass.
    ///
    /// R14 Active Admin   Only an Admin whose employee record AND login account are Active.
    /// R15 Scope          Permission matrix (workflow section 12), checked on every save:
    ///                      HR Admin    may create / change / (de)activate Employee and Manager accounts.
    ///                      Super Admin may also create and maintain HR Admin accounts.
    ///                      Nobody may assign the Super Admin role or change a Super Admin account here,
    ///                      and nobody may change their own account (role, status) on this page.
    ///                    The page hides the HR Admin choices from HR Admins (AdminAccountsViewModel.CanManageHrAdmins).
    /// R16 Valid fields   Names, job title, email, role (Employee / Manager / HR Admin), wage, employment type,
    ///                    hire date and the password (the temporary one when creating, or an optional new one
    ///                    when editing) follow the limits below. A new password is only ever stored as a BCrypt
    ///                    hash, is never written to the audit log (only the fact that it was changed) and needs
    ///                    the person to have a login account. Setting it needs the same permission as any other
    ///                    change of that account (R15), so nobody sets their own password here: that is
    ///                    "Change password" in the profile menu (PasswordService, R45-R50).
    /// R17 Reporting line A Manager or HR Admin reports to nobody. An Employee may report to one Active Manager
    ///                    of the SAME department, or to nobody (then the department's fallback manager
    ///                    reviews, see R5 in RequestService).
    /// R18 Unique email   One email = one person (employees.email and user_accounts.login_email).
    /// R19 Manager load   A Manager cannot be deactivated, demoted to Employee or moved to another
    ///                    department while they still have active direct reports, are the fallback
    ///                    manager of a department, or have Pending requests assigned to them.
    /// R20 Status         Activate / deactivate switches the login AND the employee record together,
    ///                    because login needs both to be Active (AccountController.Login).
    /// </summary>
    public class AdminAccountService
    {
        // Same cost as the demo hashes in the seed scripts ($2a$11$...).
        private const int PasswordWorkFactor = 11;

        private static readonly Regex EmailPattern = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

        private readonly AdminAccountRepository _accounts;
        private readonly AdminRepository _admin;
        private readonly RequestRepository _requests;

        public AdminAccountService(AdminAccountRepository accounts, AdminRepository admin, RequestRepository requests)
        {
            _accounts = accounts;
            _admin = admin;
            _requests = requests;
        }

        // =====================================================================
        // Page data (read only)
        // =====================================================================

        public async Task<AdminAccountsViewModel> BuildPageAsync(int adminId)
        {
            var actor = await _requests.GetRequesterAsync(adminId);
            var canManageHrAdmins = Roles.IsSuperAdmin(actor?.AccessRole);   // R15: HR Admin rows and choices for Super Admins only

            var stats = await _accounts.GetStatsAsync(canManageHrAdmins);
            var rows = await _accounts.GetDirectoryAsync(canManageHrAdmins);
            var departments = await _accounts.GetDepartmentsAsync();
            var managers = await _accounts.GetManagersAsync();
            var dashboard = await _admin.GetStatsAsync(adminId);   // only for the notification bell

            return new AdminAccountsViewModel
            {
                ActiveManagers = (int)stats.ActiveManagers,
                ActiveEmployees = (int)stats.ActiveEmployees,
                ActiveHrAdmins = (int)stats.ActiveHrAdmins,
                CanManageHrAdmins = canManageHrAdmins,
                InactiveAccounts = (int)stats.InactiveAccounts,
                PendingAdminReview = (int)dashboard.PendingAdminReview,
                Rows = rows,
                Departments = departments,
                Managers = managers
            };
        }

        // =====================================================================
        // Create
        // =====================================================================

        public async Task<RequestResult> CreateAsync(int adminId, AccountInput input)
        {
            var (denied, actorRole) = await CheckAdminAsync(adminId);             // R14
            if (denied != null) return denied;

            var (values, error) = ValidateFields(input);                           // R16
            if (error != null || values == null) return error ?? RequestResult.Invalid("Check the form and try again.");
            if (!CanAssignRole(actorRole, values.AccessRole))                      // R15
                return CannotAssign(values.AccessRole);

            var password = input.Password ?? string.Empty;
            var weak = CheckPassword(password, "The temporary password");          // R16
            if (weak != null) return weak;

            var department = await _accounts.GetActiveDepartmentAsync(values.DepartmentId);
            if (department == null) return RequestResult.Invalid("Choose an active department.");

            var reporting = await CheckReportingLineAsync(values);                 // R17
            if (reporting != null) return reporting;

            if (await _accounts.EmailInUseAsync(values.Email, 0))                  // R18
                return RequestResult.Conflict("That email address is already used by another account.");

            var hash = BCrypt.Net.BCrypt.HashPassword(password, PasswordWorkFactor);
            var created = await _accounts.CreateAccountAsync(values, hash, adminId);
            if (created == null)
                return RequestResult.Conflict("That email address or employee number was just taken. Please try again.");

            return RequestResult.Success(
                $"Account created for {values.FirstName} {values.LastName} ({created.EmployeeNo}). Give them the temporary password you set.");
        }

        // =====================================================================
        // Edit
        // =====================================================================

        public async Task<RequestResult> UpdateAsync(int adminId, AccountInput input)
        {
            var (denied, actorRole) = await CheckAdminAsync(adminId);             // R14
            if (denied != null) return denied;

            if (input.EmployeeId == null) return RequestResult.NotFound();
            var target = await _accounts.GetAccountAsync(input.EmployeeId.Value);
            if (target == null) return RequestResult.NotFound();
            var protectedError = CheckTarget(actorRole, adminId, target);          // R15
            if (protectedError != null) return protectedError;

            var (values, error) = ValidateFields(input);                           // R16
            if (error != null || values == null) return error ?? RequestResult.Invalid("Check the form and try again.");
            if (!CanAssignRole(actorRole, values.AccessRole))                      // R15
                return CannotAssign(values.AccessRole);

            // An empty password box means "keep the current password". Anything else is a new password.
            var newPassword = string.IsNullOrEmpty(input.Password) ? null : input.Password;
            if (newPassword != null)
            {
                var weak = CheckPassword(newPassword, "The new password");         // R16
                if (weak != null) return weak;

                if (target.AccountStatus == null)
                    return RequestResult.Invalid($"{target.FullName} has no login account, so there is no password to change.");
            }

            if (values.DepartmentId != target.DepartmentId)
            {
                var department = await _accounts.GetActiveDepartmentAsync(values.DepartmentId);
                if (department == null) return RequestResult.Invalid("Choose an active department.");
            }

            var reporting = await CheckReportingLineAsync(values);                 // R17
            if (reporting != null) return reporting;

            // A Manager who changes role or department must not leave people behind.   // R19
            if (target.AccessRole == "Manager"
                && (values.AccessRole != "Manager" || values.DepartmentId != target.DepartmentId))
            {
                var blocked = await CheckManagerLoadAsync(target, "be moved or changed to another role");
                if (blocked != null) return blocked;
            }

            if (await _accounts.EmailInUseAsync(values.Email, target.EmployeeId))  // R18
                return RequestResult.Conflict("That email address is already used by another account.");

            // Hash only now, after every other rule passed (BCrypt is slow on purpose).
            var newHash = newPassword == null ? null : BCrypt.Net.BCrypt.HashPassword(newPassword, PasswordWorkFactor);

            var outcome = await _accounts.UpdateAccountAsync(target.EmployeeId, values, adminId, newHash);
            if (outcome == AccountWrite.Duplicate)
                return RequestResult.Conflict("That email address is already used by another account.");

            return RequestResult.Success(newHash == null
                ? $"{values.FirstName} {values.LastName} updated."
                : $"{values.FirstName} {values.LastName} updated and the password was changed. Give them the new password yourself.");
        }

        // =====================================================================
        // Activate / deactivate
        // =====================================================================

        public async Task<RequestResult> SetActiveAsync(int adminId, int employeeId, bool active)
        {
            var (denied, actorRole) = await CheckAdminAsync(adminId);             // R14
            if (denied != null) return denied;

            var target = await _accounts.GetAccountAsync(employeeId);
            if (target == null) return RequestResult.NotFound();
            var protectedError = CheckTarget(actorRole, adminId, target);          // R15
            if (protectedError != null) return protectedError;

            if (target.AccountStatus == null)
                return RequestResult.Invalid($"{target.FullName} has no login account.");

            if (target.IsActive == active)
                return RequestResult.Success($"{target.FullName} is already {(active ? "active" : "inactive")}.");

            if (!active && target.AccessRole == "Manager")                         // R19
            {
                var blocked = await CheckManagerLoadAsync(target, "be deactivated");
                if (blocked != null) return blocked;
            }

            await _accounts.SetActiveAsync(target.EmployeeId, active, adminId);             // R20
            return RequestResult.Success(active
                ? $"{target.FullName} is active again and can log in."
                : $"{target.FullName} was deactivated. Login and access are disabled.");
        }

        // =====================================================================
        // The rules, one small method each
        // =====================================================================

        /// <summary>R14: the caller must be an HR Admin or Super Admin whose employee record and login are both Active.</summary>
        private async Task<(RequestResult? Denied, string Role)> CheckAdminAsync(int adminId)
        {
            var admin = await _requests.GetRequesterAsync(adminId);
            if (admin == null || !Roles.IsAdmin(admin.AccessRole))
                return (RequestResult.Forbidden("Only an HR Admin or Super Admin can do this."), string.Empty);
            if (admin.EmploymentStatus != "Active" || admin.AccountStatus != "Active")
                return (RequestResult.Forbidden("Your account is inactive."), string.Empty);
            return (null, admin.AccessRole);
        }

        /// <summary>R16: 8-64 characters with at least one letter and one number (same rule for a temporary and a new password).</summary>
        private static RequestResult? CheckPassword(string password, string label)
        {
            if (password.Length < AccountRules.MinPasswordLength
                || password.Length > AccountRules.MaxPasswordLength
                || !password.Any(char.IsLetter)
                || !password.Any(char.IsDigit))
            {
                return RequestResult.Invalid(
                    $"{label} needs {AccountRules.MinPasswordLength}-{AccountRules.MaxPasswordLength} characters with at least one letter and one number.");
            }
            return null;
        }

        /// <summary>R15: the roles this administrator may give to an account.</summary>
        public static bool CanAssignRole(string actorRole, string targetRole) => targetRole switch
        {
            Roles.Employee or Roles.Manager => Roles.IsAdmin(actorRole),
            Roles.HrAdmin => Roles.IsSuperAdmin(actorRole),
            _ => false   // Super Admin is never assigned here
        };

        /// <summary>R15: may this administrator change this existing account at all?</summary>
        private static RequestResult? CheckTarget(string actorRole, int actorId, AccountRow target)
        {
            if (target.EmployeeId == actorId)
                return RequestResult.Forbidden("You can't change your own account here. Ask another administrator.");
            return CanAssignRole(actorRole, target.AccessRole)
                ? null
                : RequestResult.Forbidden(target.AccessRole == Roles.HrAdmin
                    ? "Only a Super Admin can change HR Admin accounts."
                    : "Super Admin accounts are protected and can't be changed here.");
        }

        private static RequestResult CannotAssign(string role) =>
            RequestResult.Forbidden(role == Roles.HrAdmin
                ? "Only a Super Admin can create HR Admin accounts or give someone the HR Admin role."
                : "That role can't be given here.");

        /// <summary>R16: checks every field of the form and builds the values to save.</summary>
        private static (AccountValues? Values, RequestResult? Error) ValidateFields(AccountInput input)
        {
            var first = (input.FirstName ?? string.Empty).Trim();
            var last = (input.LastName ?? string.Empty).Trim();
            if (first.Length == 0 || last.Length == 0)
                return (null, RequestResult.Invalid("Enter the first name and the last name."));
            if (first.Length > AccountRules.MaxNameLength || last.Length > AccountRules.MaxNameLength)
                return (null, RequestResult.Invalid($"Names can be at most {AccountRules.MaxNameLength} characters."));

            var email = (input.Email ?? string.Empty).Trim();
            if (email.Length > AccountRules.MaxEmailLength || !EmailPattern.IsMatch(email))
                return (null, RequestResult.Invalid("Enter a valid email address."));

            var title = (input.JobTitle ?? string.Empty).Trim();
            if (title.Length == 0)
                return (null, RequestResult.Invalid("Enter the job title."));
            if (title.Length > AccountRules.MaxNameLength)
                return (null, RequestResult.Invalid($"The job title can be at most {AccountRules.MaxNameLength} characters."));

            var role = (input.Role ?? string.Empty).Trim();
            if (role != Roles.Employee && role != Roles.Manager && role != Roles.HrAdmin)
                return (null, RequestResult.Invalid("Choose the role: Employee, Manager or HR Admin."));

            if (input.DepartmentId == null)
                return (null, RequestResult.Invalid("Choose a department."));

            if (!decimal.TryParse(input.WagePerDay, NumberStyles.Number, CultureInfo.InvariantCulture, out var wage)
                || wage <= 0 || wage > AccountRules.MaxWagePerDay)
            {
                return (null, RequestResult.Invalid(
                    $"Enter a daily wage above 0 and up to {AccountRules.MaxWagePerDay.ToString("N0", CultureInfo.InvariantCulture)}."));
            }

            var type = (input.EmploymentType ?? string.Empty).Trim();
            if (!AccountRules.EmploymentTypes.Contains(type))
                return (null, RequestResult.Invalid("Choose the employment type."));

            if (!DateTime.TryParseExact(input.HireDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var hired)
                || hired < new DateTime(1990, 1, 1)
                || hired > DateTime.Today.AddYears(1))
            {
                return (null, RequestResult.Invalid("Enter a valid hire date (not more than a year ahead)."));
            }

            // R17: a Manager or HR Admin reports to nobody, whatever the form says.
            int? managerId = role == Roles.Manager || role == Roles.HrAdmin ? null : input.ManagerId;

            return (new AccountValues(first, last, email, title, role, input.DepartmentId.Value, managerId,
                Math.Round(wage, 2), type, hired.Date), null);
        }

        /// <summary>R17: an Employee's manager must be an Active Manager of the same department.</summary>
        private async Task<RequestResult?> CheckReportingLineAsync(AccountValues values)
        {
            if (values.ManagerId == null) return null;

            var manager = await _accounts.GetActiveManagerAsync(values.ManagerId.Value);
            if (manager == null)
                return RequestResult.Invalid("Choose an active Manager, or leave the manager empty.");
            if (manager.DepartmentId != values.DepartmentId)
                return RequestResult.Invalid("The manager must be in the same department.");
            return null;
        }

        /// <summary>R19: a Manager must not leave their reports, fallback role or pending reviews behind.</summary>
        private async Task<RequestResult?> CheckManagerLoadAsync(AccountRow manager, string action)
        {
            var load = await _accounts.GetManagerLoadAsync(manager.EmployeeId);

            if (load.ActiveReports > 0)
                return RequestResult.Conflict(
                    $"{manager.FullName} still has {load.ActiveReports} active direct report{(load.ActiveReports == 1 ? "" : "s")} and cannot {action}. Move them to another manager first.");
            if (!string.IsNullOrWhiteSpace(load.FallbackFor))
                return RequestResult.Conflict(
                    $"{manager.FullName} is the fallback manager of {load.FallbackFor} and cannot {action}. Choose a different fallback first.");
            if (load.PendingAssigned > 0)
                return RequestResult.Conflict(
                    $"{manager.FullName} still has {load.PendingAssigned} pending request{(load.PendingAssigned == 1 ? "" : "s")} to review and cannot {action}. They need to be decided first.");
            return null;
        }
    }
}
