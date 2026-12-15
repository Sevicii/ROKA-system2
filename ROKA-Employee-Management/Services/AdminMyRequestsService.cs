using System.Globalization;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// The rules for the Admin "My Requests" page (the Admin's OWN leave, overtime and undertime).
    /// Same idea as the other Admin services: the database checks nothing, controllers call these methods,
    /// and these methods call the repositories only after the rules pass.
    ///
    /// R35 Own requests   The page lists only requests filed by the signed-in Admin, all statuses, newest first.
    /// R36 Active Admin   Only an Admin can file here, and the Admin's employee record AND login must be Active
    ///                    (the same check as R1 in RequestService).
    /// R37 Same filing    A new request goes through RequestService.SubmitAsync, so the reason (R2), leave
    ///     rules          balance and dates (R3), times (R4) and "no past dates" (R9) apply exactly as for
    ///                    Employees and Managers. Nothing is duplicated here.
    /// R38 Independent    The request is saved Pending with NO reviewer (RequestService R5 never gives an
    ///     review         Admin a Manager), so it is never routed down to Manager review. Only a Super Admin
    ///                    (never the requester) decides HR Admin and Super Admin requests (AdminService R11).
    /// R39 Edit / delete  A request can be edited or deleted only while it is Pending and only by the person
    ///     while Pending  who filed it. This goes through RequestService.EditAsync / DeleteAsync, so R6 (own,
    ///                    Pending), R8 (already decided -> refused) and the filing rules apply unchanged.
    ///
    /// Who can review an Admin's request is decided by the Admin Review Queue (R11 in AdminService), not here.
    ///
    /// Managers use the same page (/Manager/MyRequests) with the same rules, except R36 checks for the
    /// Manager role instead. A Manager's request is also saved with no reviewer (RequestService R5), so it
    /// goes to the Admin Review Queue and is decided by an HR Admin or Super Admin, never by a Manager.
    ///
    /// Employees use the same page too (/Requests/MyRequests), with R36 checking for the Employee role. Their
    /// requests are routed to their Manager by RequestService R5, exactly as before; only the page changed.
    /// </summary>
    public class AdminMyRequestsService
    {
        private const string AdminWaitingLabel = "Waiting for a Super Admin";
        private const string ManagerWaitingLabel = "Waiting for an HR Admin or Super Admin";
        private const string EmployeeWaitingLabel = "Waiting for your Manager";

        private readonly RequestService _requestService;
        private readonly RequestRepository _requests;
        private readonly AdminRepository _admin;

        public AdminMyRequestsService(RequestService requestService, RequestRepository requests, AdminRepository admin)
        {
            _requestService = requestService;
            _requests = requests;
            _admin = admin;
        }

        // =====================================================================
        // Page data (read only)
        // =====================================================================

        public async Task<MyRequestsViewModel> BuildPageAsync(int adminId)
        {
            var stats = await _admin.GetStatsAsync(adminId);                                // only for the notification bell
            var model = await BuildAsync(adminId, AdminWaitingLabel);
            model.PendingAdminReview = (int)stats.PendingAdminReview;
            return model;
        }

        /// <summary>The same page for a Manager. Their bell is the Manager one (portal.js), so no Admin stats.</summary>
        public async Task<MyRequestsViewModel> BuildManagerPageAsync(int managerId)
        {
            var model = await BuildAsync(managerId, ManagerWaitingLabel);
            model.Audience = MyRequestsAudience.Manager;
            return model;
        }

        /// <summary>
        /// The same page for an Employee. Their requests go to their Manager (RequestService R5), so a Pending row
        /// normally shows that Manager's name; the label below is only for a request with no reviewer yet.
        /// </summary>
        public async Task<MyRequestsViewModel> BuildEmployeePageAsync(int employeeId)
        {
            var model = await BuildAsync(employeeId, EmployeeWaitingLabel);
            model.Audience = MyRequestsAudience.Employee;
            return model;
        }

        private async Task<MyRequestsViewModel> BuildAsync(int employeeId, string waitingLabel)
        {
            var now = DateTime.Now;
            var year = now.Year;

            var all = await _requests.GetMyRequestsAsync(employeeId);                // R35
            var balances = await _requests.GetLeaveBalancesAsync(employeeId, year);
            var leaveTypes = await _requests.GetActiveLeaveTypesAsync();

            // Only leave types an Admin can still request count as "remaining".
            var activeIds = leaveTypes.Select(t => t.Id).ToHashSet();
            var usable = balances.Where(b => activeIds.Contains(b.LeaveTypeId)).ToList();

            var overtime = all
                .Where(r => r.RequestType == RequestTypes.Overtime
                            && r.Status == RequestStatus.Approved
                            && r.StartAt.Year == now.Year
                            && r.StartAt.Month == now.Month)
                .Sum(r => r.RequestedHours);

            return new MyRequestsViewModel
            {
                RemainingLeaveDays = usable.Sum(b => b.AvailableDays),
                LeaveBreakdown = usable.Count == 0
                    ? $"No leave balances for {year}"
                    : string.Join(" · ", usable.Select(b => $"{b.LeaveTypeName} {b.AvailableDays}")),
                OvertimeHoursThisMonth = overtime,
                Rows = all.Select(r => ToRow(r, waitingLabel)).ToList(),
                LeaveTypes = leaveTypes,
                MinDate = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                MinDateTime = now.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture)
            };
        }

        // =====================================================================
        // File a new request
        // =====================================================================

        public async Task<RequestResult> SubmitAsync(int adminId, string? requestType, NewRequestInput input)
        {
            var admin = await _requests.GetRequesterAsync(adminId);                  // R36
            if (admin == null || !Roles.IsAdmin(admin.AccessRole))
                return RequestResult.Forbidden("Only an HR Admin or Super Admin can do this.");

            if (requestType != RequestTypes.Leave && requestType != RequestTypes.Overtime && requestType != RequestTypes.Undertime)
                return RequestResult.Invalid("Choose a request type.");

            var result = await _requestService.SubmitAsync(adminId, requestType, input);   // R37, R38

            // RequestService words the message for "an Admin"; for an Admin's own request it is "another" one.
            return result.Ok
                ? result with { Message = result.Message.Replace("reviewed by an Admin.", "reviewed by a Super Admin.") }
                : result;
        }

        /// <summary>A Manager filing their own request: same rules as SubmitAsync, but R36 checks for the Manager role.</summary>
        public async Task<RequestResult> SubmitForManagerAsync(int managerId, string? requestType, NewRequestInput input)
        {
            var manager = await _requests.GetRequesterAsync(managerId);              // R36
            if (manager == null || manager.AccessRole != Roles.Manager)
                return RequestResult.Forbidden("Only a Manager can do this.");

            if (requestType != RequestTypes.Leave && requestType != RequestTypes.Overtime && requestType != RequestTypes.Undertime)
                return RequestResult.Invalid("Choose a request type.");

            var result = await _requestService.SubmitAsync(managerId, requestType, input);  // R37, R38

            return result.Ok
                ? result with { Message = result.Message.Replace("reviewed by an Admin.", "reviewed by an HR Admin or Super Admin.") }
                : result;
        }

        /// <summary>An Employee filing their own request: same rules, R36 checks for the Employee role.</summary>
        public async Task<RequestResult> SubmitForEmployeeAsync(int employeeId, string? requestType, NewRequestInput input)
        {
            var refused = await CheckRoleAsync(employeeId, MyRequestsAudience.Employee);  // R36
            if (refused != null) return refused;

            if (requestType != RequestTypes.Leave && requestType != RequestTypes.Overtime && requestType != RequestTypes.Undertime)
                return RequestResult.Invalid("Choose a request type.");

            return await _requestService.SubmitAsync(employeeId, requestType, input);     // R37 (R5 routes it to their Manager)
        }

        // =====================================================================
        // Edit / delete a Pending request (R39)
        // =====================================================================

        /// <summary>audience = the page the call came from (Admin, Manager or Employee "My Requests").</summary>
        public async Task<RequestResult> EditAsync(int employeeId, MyRequestsAudience audience, string? requestId, NewRequestInput input)
        {
            var refused = await CheckRoleAsync(employeeId, audience);                     // R36
            if (refused != null) return refused;
            if (string.IsNullOrWhiteSpace(requestId)) return RequestResult.NotFound();

            return await _requestService.EditAsync(employeeId, requestId, input);       // R39 (R6, R8, R2-R4, R9)
        }

        public async Task<RequestResult> DeleteAsync(int employeeId, MyRequestsAudience audience, string? requestId)
        {
            var refused = await CheckRoleAsync(employeeId, audience);                     // R36
            if (refused != null) return refused;
            if (string.IsNullOrWhiteSpace(requestId)) return RequestResult.NotFound();

            return await _requestService.DeleteAsync(employeeId, requestId);            // R39 (R6, R8)
        }

        private async Task<RequestResult?> CheckRoleAsync(int employeeId, MyRequestsAudience audience)
        {
            var role = (await _requests.GetRequesterAsync(employeeId))?.AccessRole;
            return audience switch
            {
                MyRequestsAudience.Manager => role == Roles.Manager ? null : RequestResult.Forbidden("Only a Manager can do this."),
                MyRequestsAudience.Employee => role == Roles.Employee ? null : RequestResult.Forbidden("Only an Employee can do this."),
                _ => Roles.IsAdmin(role) ? null : RequestResult.Forbidden("Only an HR Admin or Super Admin can do this.")
            };
        }

        // =====================================================================
        // Wording
        // =====================================================================

        private static MyRequestRow ToRow(RequestOverview r, string waitingLabel)
        {
            var c = CultureInfo.InvariantCulture;
            var decided = r.Status != RequestStatus.Pending;

            string reviewer;
            if (decided) reviewer = r.ReviewerName ?? "—";
            else if (!string.IsNullOrEmpty(r.AssignedReviewerName)) reviewer = r.AssignedReviewerName;
            else reviewer = waitingLabel;

            return new MyRequestRow
            {
                RequestId = RequestKeys.Format(r.RequestType, r.RequestId),
                AttachmentLeaveId = r.HasAttachment ? r.RequestId : null,
                Type = r.RequestType,
                LeaveTypeName = r.IsLeave ? (r.LeaveTypeName ?? string.Empty) : string.Empty,
                DateAndDuration = DescribeCompact(r),
                Reason = r.Reason,
                StatusKey = r.Status.ToString().ToLowerInvariant(),
                StatusLabel = r.Status.ToString(),
                SubmittedOn = r.SubmittedAt.ToString("MMM d, yyyy h:mm tt", c),
                ReviewedBy = decided ? (r.ReviewerName ?? string.Empty) : string.Empty,
                ReviewedOn = r.ReviewedAt?.ToString("MMM d, yyyy h:mm tt", c) ?? string.Empty,
                ReviewRemarks = r.ReviewRemarks ?? string.Empty,
                ReviewerLabel = reviewer,
                // Edit popup values, in the format of the date / datetime-local inputs.
                LeaveTypeId = r.IsLeave ? r.LeaveTypeId : null,
                StartValue = r.IsLeave ? r.StartAt.ToString("yyyy-MM-dd", c) : r.StartAt.ToString("yyyy-MM-ddTHH:mm", c),
                EndValue = r.IsLeave ? r.EndAt.ToString("yyyy-MM-dd", c) : r.EndAt.ToString("yyyy-MM-ddTHH:mm", c)
            };
        }

        /// <summary>
        /// "Dec 22–23, 2026 · 2 days" or "Nov 18, 2026 · 18:00–20:00 (2 hrs)". A request that spans days
        /// (overtime past midnight) uses the longer wording of RequestService.DescribeDates.
        /// </summary>
        private static string DescribeCompact(RequestOverview r)
        {
            var c = CultureInfo.InvariantCulture;

            if (r.IsLeave)
            {
                var days = r.RequestedDays ?? ((r.EndAt.Date - r.StartAt.Date).Days + 1);

                string span;
                if (r.StartAt.Date == r.EndAt.Date)
                    span = r.StartAt.ToString("MMM d, yyyy", c);
                else if (r.StartAt.Year == r.EndAt.Year && r.StartAt.Month == r.EndAt.Month)
                    span = r.StartAt.ToString("MMM d", c) + "–" + r.EndAt.ToString("d, yyyy", c);
                else
                    span = r.StartAt.ToString("MMM d", c) + " – " + r.EndAt.ToString("MMM d, yyyy", c);   // a request never crosses Dec 31

                return $"{span} · {days} {(days == 1 ? "day" : "days")}";
            }

            return RequestService.DescribeTimeSpan(r.StartAt, r.EndAt, r.RequestedMinutes);
        }
    }
}
