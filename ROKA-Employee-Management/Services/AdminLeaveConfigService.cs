using System.Globalization;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// The rules for the Leave Configuration page. Same idea as the other Admin services:
    /// the database checks nothing except UNIQUE / FOREIGN KEY, controllers call these methods, and
    /// these methods call the repository only after the rules pass.
    ///
    /// R21 Active Admin   Only an Admin whose employee record AND login account are Active.
    /// R22 Valid fields   Name (1-50 characters), description (up to 255), Paid / Unpaid, annual entitlement
    ///                    and maximum carryover (whole days, 0-365; carryover 0 = "No Carryover").
    /// R23 Unique name    Two leave types cannot have the same name (upper / lower case does not matter).
    /// R24 Pending work   A leave type cannot be deactivated while requests of that type are still Pending,
    ///                    otherwise they could not be approved or rejected in a sensible way. Decide them first.
    /// R25 Balances       A new or re-activated leave type gets a balance for every employee (this year and
    ///                    next year) that does not have one, because a leave request needs a balance row.
    /// R26 History kept   Leave types are never deleted, and changing the annual entitlement only sets the
    ///                    default for NEW balances. Balances that already exist are not touched.
    /// (Inactive leave types cannot be requested: RequestService already checks that when a request is filed.)
    /// </summary>
    public class AdminLeaveConfigService
    {
        private readonly AdminLeaveConfigRepository _leave;
        private readonly AdminRepository _admin;
        private readonly RequestRepository _requests;

        private readonly AdminLeaveBalanceService _balances;

        public AdminLeaveConfigService(AdminLeaveConfigRepository leave, AdminRepository admin, RequestRepository requests,
                                       AdminLeaveBalanceService balances)
        {
            _leave = leave;
            _admin = admin;
            _requests = requests;
            _balances = balances;
        }

        // =====================================================================
        // Page data (read only)
        // =====================================================================

        public async Task<LeaveConfigViewModel> BuildPageAsync(int adminId)
        {
            var rows = await _leave.GetLeaveTypesAsync();
            var dashboard = await _admin.GetStatsAsync(adminId);   // only for the notification bell
            var carryover = await _balances.GetCarryoverSummaryAsync(adminId);   // R58

            return new LeaveConfigViewModel
            {
                ActiveTypes = rows.Count(r => r.IsActive),
                InactiveTypes = rows.Count(r => !r.IsActive),
                PendingCarryovers = carryover.Pending,
                CarryoverYear = carryover.Year,
                PendingAdminReview = (int)dashboard.PendingAdminReview,
                Rows = rows
            };
        }

        // =====================================================================
        // Create
        // =====================================================================

        public async Task<RequestResult> CreateAsync(int adminId, LeaveTypeInput input)
        {
            var denied = await CheckAdminAsync(adminId);                           // R21
            if (denied != null) return denied;

            var (values, error) = ValidateFields(input);                           // R22
            if (error != null || values == null) return error ?? RequestResult.Invalid("Check the form and try again.");

            if (await _leave.NameInUseAsync(values.Name, 0))                       // R23
                return RequestResult.Conflict("A leave type with that name already exists.");

            var id = await _leave.CreateLeaveTypeAsync(values, adminId);                    // R25
            if (id == null)
                return RequestResult.Conflict("A leave type with that name was just added. Please try again.");

            var year = DateTime.Today.Year;
            return RequestResult.Success(
                $"{values.Name} added and active. Every employee now has {Days(values.EntitlementDays)} of it for {year} and {year + 1}.");
        }

        // =====================================================================
        // Edit
        // =====================================================================

        public async Task<RequestResult> UpdateAsync(int adminId, LeaveTypeInput input)
        {
            var denied = await CheckAdminAsync(adminId);                           // R21
            if (denied != null) return denied;

            if (input.LeaveTypeId == null) return RequestResult.NotFound();
            var current = await _leave.GetLeaveTypeAsync(input.LeaveTypeId.Value);
            if (current == null) return RequestResult.NotFound();

            var (values, error) = ValidateFields(input);                           // R22
            if (error != null || values == null) return error ?? RequestResult.Invalid("Check the form and try again.");

            if (await _leave.NameInUseAsync(values.Name, current.LeaveTypeId))     // R23
                return RequestResult.Conflict("A leave type with that name already exists.");

            if (await _leave.UpdateLeaveTypeAsync(current.LeaveTypeId, values, adminId) == AccountWrite.Duplicate)
                return RequestResult.Conflict("A leave type with that name already exists.");

            // R26
            return RequestResult.Success(values.EntitlementDays != current.EntitlementDays
                ? $"{values.Name} updated. The new entitlement applies to new balances; existing balances were not changed."
                : $"{values.Name} updated.");
        }

        // =====================================================================
        // Active / Inactive switch
        // =====================================================================

        public async Task<RequestResult> SetActiveAsync(int adminId, int leaveTypeId, bool active)
        {
            var denied = await CheckAdminAsync(adminId);                           // R21
            if (denied != null) return denied;

            var type = await _leave.GetLeaveTypeAsync(leaveTypeId);
            if (type == null) return RequestResult.NotFound();

            if (type.IsActive == active)
                return RequestResult.Success($"{type.Name} is already {(active ? "active" : "inactive")}.");

            if (!active && type.PendingRequests > 0)                               // R24
            {
                return RequestResult.Conflict(
                    $"{type.Name} still has {type.PendingRequests} pending request{(type.PendingRequests == 1 ? "" : "s")}. " +
                    "Approve or reject them first, then deactivate it.");
            }

            await _leave.SetActiveAsync(type.LeaveTypeId, active, adminId);                 // R25

            return RequestResult.Success(active
                ? $"{type.Name} is active again. Employees can request it, and missing balances were created."
                : $"{type.Name} is inactive. Employees can no longer request it; existing requests and balances are kept.");
        }

        // =====================================================================
        // The rules, one small method each
        // =====================================================================

        /// <summary>R21: the caller must be an Admin whose employee record and login are both Active.</summary>
        private async Task<RequestResult?> CheckAdminAsync(int adminId)
        {
            var admin = await _requests.GetRequesterAsync(adminId);
            if (admin == null || !Roles.IsAdmin(admin.AccessRole))
                return RequestResult.Forbidden("Only an HR Admin or Super Admin can do this.");
            if (admin.EmploymentStatus != "Active" || admin.AccountStatus != "Active")
                return RequestResult.Forbidden("Your account is inactive.");
            return null;
        }

        /// <summary>R22: checks every field of the form and builds the values to save.</summary>
        private static (LeaveTypeValues? Values, RequestResult? Error) ValidateFields(LeaveTypeInput input)
        {
            var name = (input.Name ?? string.Empty).Trim();
            if (name.Length == 0)
                return (null, RequestResult.Invalid("Enter the leave type name."));
            if (name.Length > LeaveTypeRules.MaxNameLength)
                return (null, RequestResult.Invalid($"The name can be at most {LeaveTypeRules.MaxNameLength} characters."));

            var description = (input.Description ?? string.Empty).Trim();
            if (description.Length > LeaveTypeRules.MaxDescriptionLength)
                return (null, RequestResult.Invalid($"The description can be at most {LeaveTypeRules.MaxDescriptionLength} characters."));

            var pay = (input.Pay ?? string.Empty).Trim();
            if (pay != "Paid" && pay != "Unpaid")
                return (null, RequestResult.Invalid("Choose Paid or Unpaid."));

            if (!TryWholeDays(input.EntitlementDays, out var entitlement))
            {
                return (null, RequestResult.Invalid(
                    $"Enter the annual entitlement as whole days from 0 to {LeaveTypeRules.MaxDays}."));
            }

            if (!TryWholeDays(input.MaxCarryoverDays, out var carryover))
            {
                return (null, RequestResult.Invalid(
                    $"Enter the carryover as whole days from 0 to {LeaveTypeRules.MaxDays} (0 means no carryover)."));
            }

            return (new LeaveTypeValues(name, description.Length == 0 ? null : description, pay == "Paid",
                entitlement, carryover, input.AllowAdjustments), null);
        }

        /// <summary>Digits only ("12"), no sign, no decimals, 0 up to MaxDays.</summary>
        private static bool TryWholeDays(string? text, out int days)
        {
            days = 0;
            var s = (text ?? string.Empty).Trim();
            return s.Length > 0
                && s.All(char.IsAsciiDigit)
                && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out days)
                && days <= LeaveTypeRules.MaxDays;
        }

        private static string Days(int n) => $"{n} day{(n == 1 ? "" : "s")}";
    }
}
