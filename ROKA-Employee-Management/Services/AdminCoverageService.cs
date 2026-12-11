using System.Globalization;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// The rules for the Team Coverage page. Same idea as the other Admin services:
    /// the database checks nothing except UNIQUE / FOREIGN KEY, controllers call these methods, and
    /// these methods call the repository only after the rules pass.
    /// Each department is one team; departments.fallback_manager_id is its fallback reviewer.
    ///
    /// R28 Active Admin   Only an Admin whose employee record AND login account are Active.
    /// R29 Department     The team must exist and be active.
    /// R30 Eligible       A fallback must be a Manager whose record and login are Active and who is not marked
    ///                    away (employees.review_available). One Manager may be the fallback of several teams,
    ///                    and the fallback may belong to another department. Choosing nobody is allowed: the
    ///                    team is then "Uncovered" and its requests go to the Admin queue.
    /// R31 Real change    Choosing the current fallback again changes nothing and writes nothing.
    /// R32 Re-route       Saving re-evaluates the team's unassigned Pending requests (and Admin claims, and
    ///                    requests of the old fallback). Final decisions and valid assignments stay as they are,
    ///                    and routing never changes a request's status. The SQL is in AdminCoverageRepository.
    /// R33 One save       The coverage change, the re-routing and the audit events are saved in ONE transaction.
    /// R34 Audit          One "coverage.fallback_changed" event for the team and one "routing.reassigned" event per
    ///                    re-routed request go to audit_events (no credentials). The optional note is the reason.
    ///
    /// The Employee-side routing (RequestService R5) still picks the fallback when a request is filed; this
    /// page only decides who is configured and what happens to requests that are already waiting.
    /// </summary>
    public class AdminCoverageService
    {
        private readonly AdminCoverageRepository _coverage;
        private readonly AdminRepository _admin;
        private readonly RequestRepository _requests;

        public AdminCoverageService(AdminCoverageRepository coverage, AdminRepository admin, RequestRepository requests)
        {
            _coverage = coverage;
            _admin = admin;
            _requests = requests;
        }

        // =====================================================================
        // Page data (read only)
        // =====================================================================

        public async Task<CoverageViewModel> BuildPageAsync(int adminId)
        {
            var rows = await _coverage.GetCoverageAsync();
            var managers = await _coverage.GetEligibleManagersAsync();
            var dashboard = await _admin.GetStatsAsync(adminId);   // only for the notification bell

            return new CoverageViewModel
            {
                PendingAdminReview = (int)dashboard.PendingAdminReview,

                // Teams that need a fallback come first, then A-Z (the dashboard uses the same order).
                Rows = rows
                    .OrderBy(r => r.IsCovered)
                    .ThenBy(r => r.DepartmentName, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                Managers = managers
            };
        }

        // =====================================================================
        // Confirm step: what would change (nothing is saved)
        // =====================================================================

        public async Task<(RequestResult Result, CoveragePreview? Preview)> PreviewAsync(int adminId, CoverageInput input)
        {
            var (error, change) = await CheckAsync(adminId, input);
            if (error != null || change == null) return (error ?? RequestResult.Invalid("Check the form and try again."), null);

            var department = change.Department;
            var newName = change.NewManager?.FullName;

            if (department.FallbackManagerId == change.NewManager?.EmployeeId)                    // R31
            {
                return (RequestResult.Success("No change."),
                    new CoveragePreview($"{department.DepartmentName}: no change",
                        new List<string> { "This is already the current setting. Nothing will be saved." },
                        new CoverageImpact(), true));
            }

            var plan = await _coverage.GetReroutePlanAsync(                                       // R32
                department.DepartmentId, department.FallbackManagerId, change.NewManager?.EmployeeId);
            var impact = CoverageImpact.From(plan);

            return (RequestResult.Success("OK"),
                new CoveragePreview(Describe(department, newName), DescribeImpact(impact, newName), impact, false));
        }

        // =====================================================================
        // Save
        // =====================================================================

        public async Task<RequestResult> SaveAsync(int adminId, CoverageInput input)
        {
            var (error, change) = await CheckAsync(adminId, input);
            if (error != null || change == null) return error ?? RequestResult.Invalid("Check the form and try again.");

            var department = change.Department;
            var newId = change.NewManager?.EmployeeId;
            var newName = change.NewManager?.FullName;

            var outcome = await _coverage.SaveAsync(department.DepartmentId, newId, adminId, change.Reason);   // R31, R32, R33, R34

            switch (outcome.Status)
            {
                case CoverageSaveStatus.DepartmentMissing:
                    return DepartmentGone();
                case CoverageSaveStatus.DepartmentInactive:
                    return RequestResult.Conflict($"{outcome.DepartmentName} is inactive, so its coverage cannot be changed.");
                case CoverageSaveStatus.ManagerNotEligible:
                    return RequestResult.Conflict(
                        $"{newName} can no longer review requests (inactive, no longer a Manager or marked away). Choose another Manager.");
                case CoverageSaveStatus.NoChange:
                    return RequestResult.Success(newName == null
                        ? $"{outcome.DepartmentName} already has no fallback Manager."
                        : $"{newName} is already the fallback Manager of {outcome.DepartmentName}.");
            }

            return RequestResult.Success(SavedMessage(outcome, newName));
        }

        // =====================================================================
        // The rules, one small method each
        // =====================================================================

        private record CheckedChange(CoverageRow Department, CoverageManager? NewManager, string? Reason);

        /// <summary>R28 to R30 and the field limits, shared by the confirm step and the save.</summary>
        private async Task<(RequestResult? Error, CheckedChange? Change)> CheckAsync(int adminId, CoverageInput input)
        {
            var denied = await CheckAdminAsync(adminId);                                          // R28
            if (denied != null) return (denied, null);

            if (input.DepartmentId == null) return (DepartmentGone(), null);
            var department = await _coverage.GetDepartmentAsync(input.DepartmentId.Value);        // R29
            if (department == null) return (DepartmentGone(), null);
            if (!department.IsActive)
                return (RequestResult.Conflict($"{department.DepartmentName} is inactive, so its coverage cannot be changed."), null);

            var reason = (input.Reason ?? string.Empty).Trim();
            if (reason.Length > CoverageRules.MaxReasonLength)
                return (RequestResult.Invalid($"The note can be at most {CoverageRules.MaxReasonLength} characters."), null);

            CoverageManager? manager = null;
            var chosen = (input.FallbackManagerId ?? string.Empty).Trim();
            if (chosen.Length > 0)                                                                 // R30 (empty = no fallback)
            {
                if (!chosen.All(char.IsAsciiDigit) || !int.TryParse(chosen, NumberStyles.None, CultureInfo.InvariantCulture, out var managerId))
                    return (RequestResult.Invalid("Choose a Manager from the list."), null);

                manager = await _coverage.GetManagerAsync(managerId);
                if (manager == null)
                    return (RequestResult.Invalid("Choose a Manager from the list."), null);
                var problem = ManagerProblem(manager);
                if (problem != null)
                    return (RequestResult.Invalid(problem), null);
            }

            return (null, new CheckedChange(department, manager, reason.Length == 0 ? null : reason));
        }

        /// <summary>R28: the caller must be an Admin whose employee record and login are both Active.</summary>
        private async Task<RequestResult?> CheckAdminAsync(int adminId)
        {
            var admin = await _requests.GetRequesterAsync(adminId);
            if (admin == null || !Roles.IsAdmin(admin.AccessRole))
                return RequestResult.Forbidden("Only an HR Admin or Super Admin can do this.");
            if (admin.EmploymentStatus != "Active" || admin.AccountStatus != "Active")
                return RequestResult.Forbidden("Your account is inactive.");
            return null;
        }

        /// <summary>R30: why this person cannot be a fallback Manager (null = they can).</summary>
        private static string? ManagerProblem(CoverageManager m)
        {
            if (m.AccessRole != "Manager")
                return $"{m.FullName} is not a Manager. Only Managers can be a fallback.";
            if (m.EmploymentStatus != "Active" || m.AccountStatus != "Active")
                return $"{m.FullName} is not active, so they cannot review requests.";
            if (!m.ReviewAvailable)
                return $"{m.FullName} is marked away and cannot review requests right now. Choose another Manager.";
            return null;
        }

        private static RequestResult DepartmentGone() =>
            new(false, 404, "That department no longer exists.");

        // =====================================================================
        // Wording
        // =====================================================================

        /// <summary>"Operations Dept: set Sarah Jenkins as fallback", "Engineering Dept: Alex Mercer → Sarah Jenkins", ...</summary>
        private static string Describe(CoverageRow department, string? newName)
        {
            var old = department.FallbackName;
            if (old == null && newName == null) return $"{department.DepartmentName}: no fallback Manager";
            if (old == null) return $"{department.DepartmentName}: set {newName} as the fallback Manager";
            if (newName == null) return $"{department.DepartmentName}: remove {old} as the fallback Manager";
            return $"{department.DepartmentName}: {old} → {newName}";
        }

        private static List<string> DescribeImpact(CoverageImpact impact, string? newName)
        {
            var lines = new List<string>();

            if (impact.Total == 0)
            {
                lines.Add("No pending requests need to move.");
            }
            else
            {
                if (impact.ToFallback > 0)
                    lines.Add($"{Requests(impact.ToFallback)} will go to {newName}.");
                if (impact.ToDirectManager > 0)
                    lines.Add($"{Requests(impact.ToDirectManager)} will go to the employee's own Manager.");
                if (impact.ToAdminQueue > 0)
                    lines.Add($"{Requests(impact.ToAdminQueue)} will wait in the Admin queue.");
                if (impact.AdminClaimsReleased > 0)
                    lines.Add($"{(impact.AdminClaimsReleased == 1 ? "1 of them is" : impact.AdminClaimsReleased + " of them are")} " +
                              "claimed by an Admin. The claim ends because a Manager now covers it.");
            }

            lines.Add("Decided requests and requests that already have a valid reviewer are not changed.");
            return lines;
        }

        private static string SavedMessage(CoverageSaveOutcome outcome, string? newName)
        {
            var head = (outcome.OldFallbackName, newName) switch
            {
                (null, not null) => $"{newName} is now the fallback Manager of {outcome.DepartmentName}.",
                (not null, null) => $"{outcome.DepartmentName} no longer has a fallback Manager. Its requests route to the Admin queue.",
                _ => $"The fallback Manager of {outcome.DepartmentName} changed from {outcome.OldFallbackName} to {newName}."
            };

            var impact = outcome.Impact;
            if (impact.Total == 0) return head + " No pending requests needed to move.";

            var parts = new List<string>();
            if (impact.ToFallback > 0) parts.Add($"{Requests(impact.ToFallback)} now go to {newName}");
            if (impact.ToDirectManager > 0) parts.Add($"{Requests(impact.ToDirectManager)} now go to the employee's own Manager");
            if (impact.ToAdminQueue > 0) parts.Add($"{Requests(impact.ToAdminQueue)} now wait in the Admin queue");
            return head + " " + string.Join("; ", parts) + ".";
        }

        private static string Requests(int n) => $"{n} pending request{(n == 1 ? "" : "s")}";
    }
}
