using System.Globalization;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// The rules for the Leave Balances page (HR maintains entitlement, carryover and adjustments).
    /// Same idea as the other Admin services: the database checks nothing except UNIQUE / FOREIGN KEY,
    /// controllers call these methods, and these methods call the repository only after the rules pass.
    ///
    /// R45 Active Admin   Only an HR Admin or Super Admin whose employee record AND login are Active.
    /// R46 Year           This year or one of the next two (past years are closed history).
    /// R47 Whose balance  HR Admins maintain Employee and Manager balances; a Super Admin also maintains
    ///                    HR Admin balances. Super Admin balances are not maintained here, the employee must
    ///                    be Active, and nobody edits their own balance.
    /// R48 Valid numbers  Entitlement 0-365 whole days; carryover 0 up to the leave type's maximum carryover;
    ///                    adjustment a signed whole number from -365 to +365.
    /// R49 Adjustments    Only leave types with "allow adjustments" take a new adjustment. For other types the
    ///                    adjustment can only stay as it is or be set back to 0. Likewise a carryover above the
    ///                    type's current maximum may stay as it is but not be raised.
    /// R50 Reason         Every change needs a reason (1-500 characters); it is kept in the Audit Log.
    /// R51 Never negative The new total cannot be lower than the days already Approved from this balance.
    ///                    Checked again inside the transaction, under the balance-row lock.
    /// </summary>
    public class AdminLeaveBalanceService
    {
        private readonly AdminLeaveBalanceRepository _balances;
        private readonly AdminRepository _admin;
        private readonly RequestRepository _requests;

        public AdminLeaveBalanceService(AdminLeaveBalanceRepository balances, AdminRepository admin, RequestRepository requests)
        {
            _balances = balances;
            _admin = admin;
            _requests = requests;
        }

        // =====================================================================
        // Page data (read only)
        // =====================================================================

        public async Task<LeaveBalancesViewModel> BuildPageAsync(int adminId, int? year)
        {
            var admin = await _requests.GetRequesterAsync(adminId);
            var includeHrAdmins = admin != null && Roles.IsSuperAdmin(admin.AccessRole);

            var years = AllowedYears();
            var shown = year is int y && years.Contains(y) ? y : years[0];

            var rows = await _balances.GetRowsAsync(shown, includeHrAdmins);
            rows.RemoveAll(r => r.EmployeeId == adminId);                     // R47: own balance is not listed
            var missing = await _balances.CountMissingAsync(shown, includeHrAdmins);
            var dashboard = await _admin.GetStatsAsync(adminId);              // only for the notification bell

            return new LeaveBalancesViewModel
            {
                Year = shown,
                Years = years,
                Rows = rows,
                Departments = rows.Select(r => r.DepartmentName).Distinct().OrderBy(d => d).ToList(),
                MissingBalances = missing,
                CanManageHrAdmins = includeHrAdmins,
                PendingAdminReview = (int)dashboard.PendingAdminReview
            };
        }

        // =====================================================================
        // Edit one balance
        // =====================================================================

        public async Task<RequestResult> UpdateAsync(int adminId, LeaveBalanceInput input)
        {
            var (denied, actorRole) = await CheckAdminAsync(adminId);              // R45
            if (denied != null) return denied;

            if (input.EmployeeId == null || input.LeaveTypeId == null || input.Year == null)
                return BalanceNotFound();

            if (!AllowedYears().Contains(input.Year.Value))                         // R46
                return RequestResult.Invalid(YearMessage());

            var targetDenied = await CheckTargetAsync(actorRole, adminId, input.EmployeeId.Value);   // R47
            if (targetDenied != null) return targetDenied;

            var current = await _balances.GetRowAsync(input.EmployeeId.Value, input.LeaveTypeId.Value, input.Year.Value);
            if (current == null) return BalanceNotFound();

            var (values, error) = ValidateFields(input, current);                   // R48, R49, R50
            if (error != null || values == null) return error ?? RequestResult.Invalid("Check the form and try again.");

            var (outcome, used) = await _balances.UpdateAsync(values, adminId);     // R51 (under the row lock)
            return outcome switch
            {
                AdminLeaveBalanceRepository.BalanceWrite.NotFound => BalanceNotFound(),
                AdminLeaveBalanceRepository.BalanceWrite.BelowUsed when used == 0 => RequestResult.Invalid(
                    $"The total for {current.FullName}'s {current.LeaveTypeName} cannot be below 0 days."),
                AdminLeaveBalanceRepository.BalanceWrite.BelowUsed => RequestResult.Conflict(
                    $"{current.FullName} has already used {Days(used)} of {current.LeaveTypeName} in {current.BalanceYear}. " +
                    $"The new total ({Days(values.Entitlement + values.Carryover + values.Adjustment)}) cannot be lower than that."),
                AdminLeaveBalanceRepository.BalanceWrite.Unchanged => RequestResult.Success(
                    $"Nothing changed for {current.FullName}'s {current.LeaveTypeName} balance."),
                _ => RequestResult.Success(
                    $"{current.FullName}'s {current.LeaveTypeName} balance for {current.BalanceYear} is now " +
                    $"{Days(values.Entitlement + values.Carryover + values.Adjustment)} in total.")
            };
        }

        // =====================================================================
        // Create the missing balances of a year
        // =====================================================================

        public async Task<RequestResult> CreateMissingAsync(int adminId, int year)
        {
            var (denied, actorRole) = await CheckAdminAsync(adminId);              // R45
            if (denied != null) return denied;

            if (!AllowedYears().Contains(year))                                     // R46
                return RequestResult.Invalid(YearMessage());

            var created = await _balances.CreateMissingAsync(year, Roles.IsSuperAdmin(actorRole), adminId);
            return RequestResult.Success(created == 0
                ? $"Every active employee already has a balance for each active leave type in {year}."
                : $"{created} balance{(created == 1 ? "" : "s")} created for {year} with each leave type's default entitlement.");
        }

        // =====================================================================
        // The rules, one small method each
        // =====================================================================

        /// <summary>R45: the caller must be an HR Admin or Super Admin whose employee record and login are both Active.</summary>
        private async Task<(RequestResult? Denied, string Role)> CheckAdminAsync(int adminId)
        {
            var admin = await _requests.GetRequesterAsync(adminId);
            if (admin == null || !Roles.IsAdmin(admin.AccessRole))
                return (RequestResult.Forbidden("Only an HR Admin or Super Admin can do this."), string.Empty);
            if (admin.EmploymentStatus != "Active" || admin.AccountStatus != "Active")
                return (RequestResult.Forbidden("Your account is inactive."), admin.AccessRole);
            return (null, admin.AccessRole);
        }

        private static RequestResult BalanceNotFound() =>
            new(false, 404, "That leave balance no longer exists. Reload the page and try again.");

        /// <summary>R47: whose balances the caller may change.</summary>
        private async Task<RequestResult?> CheckTargetAsync(string actorRole, int actorId, int employeeId)
        {
            if (employeeId == actorId)
                return RequestResult.Forbidden("You cannot change your own leave balance. Ask another HR Admin or a Super Admin.");

            var target = await _requests.GetRequesterAsync(employeeId);
            if (target == null) return BalanceNotFound();
            if (!CanMaintain(actorRole, target.AccessRole))
            {
                return RequestResult.Forbidden(target.AccessRole == Roles.HrAdmin
                    ? "Only a Super Admin can change an HR Admin's leave balance."
                    : "This account's leave balance is not maintained here.");
            }
            if (target.EmploymentStatus != "Active")
                return RequestResult.Conflict("This employee is not active, so the balance can no longer be changed.");
            return null;
        }

        /// <summary>R47 as a plain rule (also handy for tests).</summary>
        public static bool CanMaintain(string actorRole, string targetRole) => targetRole switch
        {
            Roles.Employee or Roles.Manager => Roles.IsAdmin(actorRole),
            Roles.HrAdmin => Roles.IsSuperAdmin(actorRole),
            _ => false
        };

        /// <summary>R48-R50: checks every field of the popup and builds the values to save.</summary>
        private static (LeaveBalanceValues? Values, RequestResult? Error) ValidateFields(LeaveBalanceInput input, LeaveBalanceAdminRow current)
        {
            if (!TryWhole(input.Entitlement, allowSign: false, LeaveBalanceRules.MaxDays, out var entitlement))
                return (null, RequestResult.Invalid($"Enter the entitlement as whole days from 0 to {LeaveBalanceRules.MaxDays}."));

            if (!TryWhole(input.Carryover, allowSign: false, LeaveBalanceRules.MaxDays, out var carryover))
                return (null, RequestResult.Invalid($"Enter the carryover as whole days from 0 to {current.MaxCarryoverDays}."));
            if (carryover > current.MaxCarryoverDays && carryover > current.CarryoverDays)      // R49
            {
                return (null, RequestResult.Invalid(current.MaxCarryoverDays == 0
                    ? $"{current.LeaveTypeName} has no carryover, so the carryover must be 0."
                    : $"{current.LeaveTypeName} allows at most {Days(current.MaxCarryoverDays)} of carryover."));
            }

            var adjustmentText = string.IsNullOrWhiteSpace(input.Adjustment) ? "0" : input.Adjustment;
            if (!TryWhole(adjustmentText, allowSign: true, LeaveBalanceRules.MaxAdjustment, out var adjustment))
            {
                return (null, RequestResult.Invalid(
                    $"Enter the adjustment as a whole number from -{LeaveBalanceRules.MaxAdjustment} to +{LeaveBalanceRules.MaxAdjustment}."));
            }
            if (!current.AllowAdjustments && adjustment != 0 && adjustment != current.AdjustmentDays)   // R49
                return (null, RequestResult.Invalid($"{current.LeaveTypeName} does not allow manual adjustments, so the adjustment must be 0."));

            var reason = (input.Reason ?? string.Empty).Trim();                                  // R50
            if (reason.Length == 0)
                return (null, RequestResult.Invalid("Enter the reason for this change. It is kept in the Audit Log."));
            if (reason.Length > LeaveBalanceRules.MaxReasonLength)
                return (null, RequestResult.Invalid($"The reason can be at most {LeaveBalanceRules.MaxReasonLength} characters."));

            return (new LeaveBalanceValues(current.EmployeeId, current.LeaveTypeId, current.BalanceYear,
                entitlement, carryover, adjustment, reason), null);
        }

        /// <summary>Digits only ("12"; with allowSign also "+3" / "-3"), no decimals, |value| up to max.</summary>
        private static bool TryWhole(string? text, bool allowSign, int max, out int value)
        {
            value = 0;
            var s = (text ?? string.Empty).Trim();
            var negative = false;
            if (allowSign && s.Length > 0 && (s[0] == '+' || s[0] == '-'))
            {
                negative = s[0] == '-';
                s = s[1..];
            }
            if (s.Length == 0 || !s.All(char.IsAsciiDigit)
                || !int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var magnitude)
                || magnitude > max)
                return false;
            value = negative ? -magnitude : magnitude;
            return true;
        }

        /// <summary>R46: this year and the next <see cref="LeaveBalanceRules.YearsAhead"/>.</summary>
        private static List<int> AllowedYears()
        {
            var year = DateTime.Today.Year;
            return Enumerable.Range(year, LeaveBalanceRules.YearsAhead + 1).ToList();
        }

        private static string YearMessage()
        {
            var year = DateTime.Today.Year;
            return $"Choose a year from {year} to {year + LeaveBalanceRules.YearsAhead}.";
        }

        private static string Days(int n) => $"{n} day{(n == 1 || n == -1 ? "" : "s")}";
    }
}
