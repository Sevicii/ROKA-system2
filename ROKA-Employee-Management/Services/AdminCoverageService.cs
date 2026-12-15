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
    /// R60 Departments    An Active Admin can add a department (name 1-100 characters, unique ignoring case;
    ///                    description up to 255), rename it or change its description, deactivate it and reactivate it.
    ///                    A new or reactivated department has no fallback, so it starts "Uncovered". A department can
    ///                    only be deactivated when no Active person (any role) belongs to it; deactivating also removes
    ///                    its fallback Manager. Departments are never deleted (people and history point to them).
    ///                    Every change is a "coverage.department_*" audit event.
    /// R61 Availability   An Active Admin can mark an Active Manager away (not reviewing) or available again. Saving
    ///                    re-routes, in ONE transaction, every Pending Employee request that Manager reviews or could
    ///                    review: to the eligible direct Manager, else the eligible department fallback, else the Admin
    ///                    queue (the same order as R5 and R32; an Admin claim stays while no Manager route exists).
    ///                    Decided requests are never touched. A "coverage.manager_away / manager_available" event plus
    ///                    one "routing.reassigned" event per moved request are written.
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
                Managers = managers,
                InactiveDepartments = await _coverage.GetInactiveDepartmentsAsync(),
                ManagerAvailability = await _coverage.GetManagerAvailabilityAsync()
            };
        }

        // =====================================================================
        // Departments (R60)
        // =====================================================================

        public async Task<RequestResult> CreateDepartmentAsync(int adminId, DepartmentInput input)
        {
            var denied = await CheckAdminAsync(adminId);                                          // R28
            if (denied != null) return denied;

            var (name, description, error) = await ValidateDepartmentAsync(input, null);
            if (error != null) return error;

            var id = await _coverage.CreateDepartmentAsync(name, description, adminId);
            if (id == 0) return NameTaken(name);
            return RequestResult.Success($"{name} added. It has no fallback Manager yet, so it routes to the Admin queue until you assign one.");
        }

        public async Task<RequestResult> UpdateDepartmentAsync(int adminId, DepartmentInput input)
        {
            var denied = await CheckAdminAsync(adminId);                                          // R28
            if (denied != null) return denied;
            if (input.DepartmentId == null) return DepartmentGone();

            var current = await _coverage.GetDepartmentAsync(input.DepartmentId.Value);
            if (current == null) return DepartmentGone();

            var (name, description, error) = await ValidateDepartmentAsync(input, current.DepartmentId);
            if (error != null) return error;

            return await _coverage.UpdateDepartmentAsync(current.DepartmentId, name, description, adminId) switch
            {
                AdminCoverageRepository.DepartmentWrite.NotFound => DepartmentGone(),
                AdminCoverageRepository.DepartmentWrite.NameTaken => NameTaken(name),
                AdminCoverageRepository.DepartmentWrite.Unchanged => RequestResult.Success($"Nothing changed for {name}."),
                _ => RequestResult.Success(current.DepartmentName == name
                    ? $"{name} updated."
                    : $"{current.DepartmentName} is now called {name}.")
            };
        }

        public async Task<RequestResult> SetDepartmentActiveAsync(int adminId, int departmentId, bool active)
        {
            var denied = await CheckAdminAsync(adminId);                                          // R28
            if (denied != null) return denied;

            var current = await _coverage.GetDepartmentAsync(departmentId);
            if (current == null) return DepartmentGone();

            var (outcome, staff) = await _coverage.SetDepartmentActiveAsync(departmentId, active, adminId);
            return outcome switch
            {
                AdminCoverageRepository.DepartmentWrite.NotFound => DepartmentGone(),
                AdminCoverageRepository.DepartmentWrite.HasActiveStaff => RequestResult.Conflict(
                    $"{current.DepartmentName} still has {staff} active {(staff == 1 ? "person" : "people")} and cannot be deactivated. " +
                    "Move them to another department or deactivate their accounts first."),
                AdminCoverageRepository.DepartmentWrite.Unchanged => RequestResult.Success(
                    $"{current.DepartmentName} is already {(active ? "active" : "inactive")}."),
                _ => RequestResult.Success(active
                    ? $"{current.DepartmentName} is active again. It has no fallback Manager yet."
                    : $"{current.DepartmentName} is inactive. It can no longer be chosen for accounts" +
                      (current.FallbackName != null ? $", and {current.FallbackName} no longer covers it." : "."))
            };
        }

        /// <summary>R60: name and description of the popup (exceptId = the department being edited).</summary>
        private async Task<(string Name, string? Description, RequestResult? Error)> ValidateDepartmentAsync(DepartmentInput input, int? exceptId)
        {
            var name = string.Join(' ', (input.Name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (name.Length == 0)
                return (name, null, RequestResult.Invalid("Enter the department name."));
            if (name.Length > CoverageRules.MaxDepartmentName)
                return (name, null, RequestResult.Invalid($"The department name can be at most {CoverageRules.MaxDepartmentName} characters."));

            var description = (input.Description ?? string.Empty).Trim();
            if (description.Length > CoverageRules.MaxDepartmentDescription)
                return (name, null, RequestResult.Invalid($"The description can be at most {CoverageRules.MaxDepartmentDescription} characters."));

            if (await _coverage.DepartmentNameTakenAsync(name, exceptId))
                return (name, null, NameTaken(name));

            return (name, description.Length == 0 ? null : description, null);
        }

        private static RequestResult NameTaken(string name) =>
            RequestResult.Conflict($"A department called {name} already exists.");

        // =====================================================================
        // Manager availability (R61)
        // =====================================================================

        public async Task<(RequestResult Result, CoveragePreview? Preview)> PreviewAvailabilityAsync(int adminId, int employeeId, bool available)
        {
            var denied = await CheckAdminAsync(adminId);                                          // R28
            if (denied != null) return (denied, null);

            var outcome = await _coverage.SetAvailabilityAsync(employeeId, available, adminId, null, dryRun: true);
            var problem = AvailabilityProblem(outcome, available);
            if (problem != null) return (problem, null);

            var impact = CoverageImpact.From(outcome.Plan);
            var title = available
                ? $"Mark {outcome.Name} as available for review"
                : $"Mark {outcome.Name} as away";
            return (RequestResult.Success("OK"), new CoveragePreview(title, DescribeAvailabilityImpact(impact, outcome.Name, available), impact, false));
        }

        public async Task<RequestResult> SetAvailabilityAsync(int adminId, int employeeId, bool available, string? reason)
        {
            var denied = await CheckAdminAsync(adminId);                                          // R28
            if (denied != null) return denied;

            reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            if (reason != null && reason.Length > CoverageRules.MaxReasonLength)
                return RequestResult.Invalid($"The note can be at most {CoverageRules.MaxReasonLength} characters.");

            var outcome = await _coverage.SetAvailabilityAsync(employeeId, available, adminId, reason, dryRun: false);
            var problem = AvailabilityProblem(outcome, available);
            if (problem != null) return problem;

            var moved = outcome.Plan.Count;
            var head = available
                ? $"{outcome.Name} is available for review again."
                : $"{outcome.Name} is marked away and will not get new requests.";
            return RequestResult.Success(moved == 0
                ? head + " No pending requests needed to move."
                : $"{head} {Requests(moved)} {(moved == 1 ? "was" : "were")} re-routed.");
        }

        private static RequestResult? AvailabilityProblem(AdminCoverageRepository.AvailabilityOutcome outcome, bool available) => outcome.Status switch
        {
            AdminCoverageRepository.AvailabilityWrite.NotFound => new RequestResult(false, 404, "That Manager no longer exists."),
            AdminCoverageRepository.AvailabilityWrite.NotManager => RequestResult.Conflict(
                $"{outcome.Name} is no longer an active Manager, so their availability cannot be changed."),
            AdminCoverageRepository.AvailabilityWrite.Unchanged => RequestResult.Conflict(available
                ? $"{outcome.Name} is already available for review."
                : $"{outcome.Name} is already marked away."),
            _ => null
        };

        private static List<string> DescribeAvailabilityImpact(CoverageImpact impact, string name, bool available)
        {
            var lines = new List<string>
            {
                available
                    ? $"New requests of {name}'s team will go to {name} again."
                    : $"New requests that would go to {name} go to the department's fallback Manager, or to the Admin queue."
            };

            if (impact.Total == 0)
            {
                lines.Add("No pending requests need to move.");
            }
            else
            {
                if (impact.ToDirectManager > 0)
                    lines.Add($"{Requests(impact.ToDirectManager)} will go to the employee's own Manager.");
                if (impact.ToFallback > 0)
                    lines.Add($"{Requests(impact.ToFallback)} will go to the department's fallback Manager.");
                if (impact.ToAdminQueue > 0)
                    lines.Add($"{Requests(impact.ToAdminQueue)} will wait in the Admin queue.");
                if (impact.AdminClaimsReleased > 0)
                    lines.Add($"{(impact.AdminClaimsReleased == 1 ? "1 of them is" : impact.AdminClaimsReleased + " of them are")} " +
                              "claimed by an Admin. The claim ends because a Manager can review it again.");
            }

            lines.Add("Decided requests are not changed.");
            return lines;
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
