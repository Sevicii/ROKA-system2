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
    ///                    HR Admin balances and the other Super Admins' balances (the same "another Super Admin"
    ///                    rule as R11 for requests). The employee must be Active, and nobody edits their own balance.
    /// R48 Valid numbers  Entitlement 0-365 whole days; carryover 0 up to the leave type's maximum carryover;
    ///                    adjustment a signed whole number from -365 to +365.
    /// R49 Adjustments    Only leave types with "allow adjustments" take a new adjustment. For other types the
    ///                    adjustment can only stay as it is or be set back to 0. Likewise a carryover above the
    ///                    type's current maximum may stay as it is but not be raised.
    /// R50 Reason         Every change needs a reason (1-500 characters); it is kept in the Audit Log.
    /// R51 Never negative The new total cannot be lower than the days already Approved from this balance.
    ///                    Checked again inside the transaction, under the balance-row lock.
    /// R58 Carryover      "Apply Carryover" moves the unused days of year Y-1 into the carryover of year Y, for every
    ///                    balance in the R47 scope (never your own), up to the leave type's maximum carryover:
    ///                      carryover(Y) = min(max carryover, max(0, total(Y-1) - approved(Y-1) - pending(Y-1)))
    ///                    Pending days count as used, so a later approval can never leave year Y-1 short. Allowed
    ///                    for this year at any time and for next year from December (year end). Applying again
    ///                    recalculates (after more approvals or rejections). A balance whose new total would drop
    ///                    below its approved days (R51) is skipped. One transaction; every changed balance is a
    ///                    "balance.updated" audit entry with the reason "Carryover of unused Y-1 days applied".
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

            var carryoverAllowed = CarryoverYears().Contains(shown);          // R58
            var carryoverPending = carryoverAllowed ? await _balances.CountCarryoverAsync(shown, includeHrAdmins, adminId) : 0;

            return new LeaveBalancesViewModel
            {
                Year = shown,
                Years = years,
                Rows = rows,
                Departments = rows.Select(r => r.DepartmentName).Distinct().OrderBy(d => d).ToList(),
                MissingBalances = missing,
                CanManageHrAdmins = includeHrAdmins,
                CarryoverAllowed = carryoverAllowed,
                CarryoverPending = carryoverPending,
                CarryoverNote = !carryoverAllowed
                    ? CarryoverYearMessage(shown)
                    : carryoverPending == 0
                        ? $"Every {shown} carryover already matches the unused days of {shown - 1}."
                        : $"Carry the unused days of {shown - 1} into {shown}, up to each leave type's maximum carryover.",
                PendingAdminReview = (int)dashboard.PendingAdminReview
            };
        }

        /// <summary>
        /// R58, for the "Carryover to Apply" cards on the dashboard and on Leave Configuration: the year whose
        /// carryover is due (next year in December, otherwise this year) and how many balances would change.
        /// </summary>
        public async Task<(int Year, int Pending)> GetCarryoverSummaryAsync(int adminId)
        {
            var admin = await _requests.GetRequesterAsync(adminId);
            var includeHrAdmins = admin != null && Roles.IsSuperAdmin(admin.AccessRole);
            var year = CarryoverYears().Max();
            return (year, await _balances.CountCarryoverAsync(year, includeHrAdmins, adminId));
        }

        // =====================================================================
        // Apply the carryover of a year (R58)
        // =====================================================================

        public async Task<RequestResult> ApplyCarryoverAsync(int adminId, int year)
        {
            var (denied, actorRole) = await CheckAdminAsync(adminId);              // R45
            if (denied != null) return denied;

            if (!CarryoverYears().Contains(year))                                   // R58
                return RequestResult.Invalid(CarryoverYearMessage(year));

            var (applied, skipped) = await _balances.ApplyCarryoverAsync(year, Roles.IsSuperAdmin(actorRole), adminId);

            var message = applied == 0
                ? $"Every {year} carryover already matches the unused days of {year - 1}. Nothing changed."
                : $"Carryover applied: {applied} balance{(applied == 1 ? "" : "s")} for {year} now carry the unused days of {year - 1}.";
            if (skipped > 0)
                message += $" {skipped} balance{(skipped == 1 ? " was" : "s were")} skipped because the new total " +
                           "would be lower than the days already approved.";
            return RequestResult.Success(message);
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
                return RequestResult.Forbidden(target.AccessRole is Roles.HrAdmin or Roles.SuperAdmin
                    ? $"Only a Super Admin can change {(target.AccessRole == Roles.HrAdmin ? "an HR Admin's" : "a Super Admin's")} leave balance."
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
            Roles.HrAdmin or Roles.SuperAdmin => Roles.IsSuperAdmin(actorRole),     // own balance is refused before this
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

        /// <summary>R58: the years a carryover can be applied to: this year, plus next year from December.</summary>
        private static List<int> CarryoverYears()
        {
            var today = DateTime.Today;
            return today.Month == 12
                ? new List<int> { today.Year, today.Year + 1 }
                : new List<int> { today.Year };
        }

        private static string CarryoverYearMessage(int year)
        {
            var today = DateTime.Today;
            return year == today.Year + 1
                ? $"The carryover into {year} can be applied from December {today.Year}, when {today.Year} is ending."
                : $"The carryover can only be applied to {today.Year}{(today.Month == 12 ? $" or {today.Year + 1}" : string.Empty)}.";
        }

        private static string YearMessage()
        {
            var year = DateTime.Today.Year;
            return $"Choose a year from {year} to {year + LeaveBalanceRules.YearsAhead}.";
        }

        private static string Days(int n) => $"{n} day{(n == 1 || n == -1 ? "" : "s")}";
    }
}
