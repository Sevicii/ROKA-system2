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
    /// R39 Read only      Saved requests cannot be edited or deleted here, not even while Pending (workflow
    ///                    section 2). A mistake is fixed by filing a new request. This page only reads and files.
    ///
    /// Who can review an Admin's request is decided by the Admin Review Queue (R11 in AdminService), not here.
    /// </summary>
    public class AdminMyRequestsService
    {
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
            var now = DateTime.Now;
            var year = now.Year;

            var all = await _requests.GetMyRequestsAsync(adminId);                   // R35
            var balances = await _requests.GetLeaveBalancesAsync(adminId, year);
            var leaveTypes = await _requests.GetActiveLeaveTypesAsync();
            var stats = await _admin.GetStatsAsync(adminId);                                // only for the notification bell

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
                PendingAdminReview = (int)stats.PendingAdminReview,
                RemainingLeaveDays = usable.Sum(b => b.AvailableDays),
                LeaveBreakdown = usable.Count == 0
                    ? $"No leave balances for {year}"
                    : string.Join(" · ", usable.Select(b => $"{b.LeaveTypeName} {b.AvailableDays}")),
                OvertimeHoursThisMonth = overtime,
                Rows = all.Select(ToRow).ToList(),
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

        // =====================================================================
        // Wording
        // =====================================================================

        private static MyRequestRow ToRow(RequestOverview r)
        {
            var c = CultureInfo.InvariantCulture;
            var decided = r.Status != RequestStatus.Pending;

            string reviewer;
            if (decided) reviewer = r.ReviewerName ?? "—";
            else if (!string.IsNullOrEmpty(r.AssignedReviewerName)) reviewer = r.AssignedReviewerName;
            else reviewer = "Waiting for a Super Admin";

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
                ReviewerLabel = reviewer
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

            if (r.StartAt.Date != r.EndAt.Date)
                return RequestService.DescribeDates(r);

            var hours = r.RequestedHours.ToString("0.##", c);
            return $"{r.StartAt.ToString("MMM d, yyyy", c)} · {r.StartAt.ToString("HH:mm", c)}–{r.EndAt.ToString("HH:mm", c)} ({hours} {(r.RequestedHours == 1 ? "hr" : "hrs")})";
        }
    }
}
