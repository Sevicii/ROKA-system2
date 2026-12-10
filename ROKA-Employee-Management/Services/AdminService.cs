using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// The rules for the Admin dashboard. Same idea as RequestService: the
    /// database checks nothing, controllers call these methods, and these methods
    /// call the repositories only after the rules pass.
    ///
    /// R10 Active Admin       Only an Admin whose employee record AND login account are Active.
    /// R11 Admin scope        An Admin reviews requests of Employees and Managers only.
    ///                        Requests of Admins and above are not handled here.
    /// R12 Claim first        A request must be claimed (assigned to the Admin) before it can
    ///                        be decided. Only an unassigned Pending request can be claimed;
    ///                        a request assigned to a Manager stays with that Manager.
    /// R13 Review             Approve / Reject follows R7 (RequestService): only Pending
    ///                        requests, rejecting needs remarks, approving leave checks the
    ///                        credits again. A decision is final: nothing here can change it.
    /// R8  Changed meanwhile  The SQL only touches Pending rows; 0 rows changed = 409.
    /// R27 Review queue page  Read only. Lists the Pending requests an Admin can claim (R11, R12)
    ///                        and the latest decisions an Admin made. The Claim and Review calls
    ///                        above are the same ones the dashboard uses; this page adds no new
    ///                        way to change a request.
    /// </summary>
    public class AdminService
    {
        private readonly AdminRepository _admin;
        private readonly RequestRepository _requests;

        public AdminService(AdminRepository admin, RequestRepository requests)
        {
            _admin = admin;
            _requests = requests;
        }

        // =====================================================================
        // Page data (read only)
        // =====================================================================

        public async Task<AdminDashboardViewModel> BuildDashboardAsync(int adminId)
        {
            var stats = await _admin.GetStatsAsync();
            var departments = await _admin.GetDepartmentCoverageAsync();
            var queue = await _admin.GetAdminQueueAsync();

            return new AdminDashboardViewModel
            {
                PendingAdminReview = (int)stats.PendingAdminReview,
                ActiveManagers = (int)stats.ActiveManagers,
                ActiveEmployees = (int)stats.ActiveEmployees,
                TotalTeams = (int)stats.TotalTeams,
                CoveredTeams = (int)stats.CoveredTeams,

                // Uncovered departments first, because those are the ones an Admin must act on.
                Coverage = departments
                    .Select(d => new DepartmentCoverageItem
                    {
                        DepartmentId = d.DepartmentId,
                        Name = d.DepartmentName,
                        FallbackManagerName = d.FallbackManagerName,
                        DirectReports = (int)d.DirectReports,
                        IsCovered = d.FallbackManagerName != null && d.FallbackIssue == null,   // eligible fallback (same rule as Team Coverage)
                        FallbackIssue = d.FallbackIssue
                    })
                    .OrderBy(d => d.IsCovered)
                    .ThenBy(d => d.Name)
                    .ToList(),

                Queue = queue.Select(r => ToQueueItem(r, adminId)).ToList()
            };
        }

        /// <summary>How many decided requests the Admin Review Queue table keeps (the newest ones).</summary>
        public const int ReviewQueueDecisionLimit = 100;

        public async Task<ReviewQueueViewModel> BuildReviewQueueAsync(int adminId)
        {
            var stats = await _admin.GetReviewQueueStatsAsync();
            var pending = await _admin.GetPendingReviewQueueAsync();
            var decided = await _admin.GetDecidedReviewQueueAsync(ReviewQueueDecisionLimit);

            return new ReviewQueueViewModel
            {
                PendingManager = (int)stats.PendingManager,
                PendingUncovered = (int)stats.PendingUncovered,
                DecidedThisMonth = (int)stats.DecidedThisMonth,
                DecisionLimit = ReviewQueueDecisionLimit,
                Items = pending.Concat(decided).Select(r => ToReviewQueueItem(r, adminId)).ToList()
            };
        }

        private static ReviewQueueItem ToReviewQueueItem(ReviewQueueRow r, int adminId) => new()
        {
            RequestId = RequestKeys.Format(r.RequestType, r.RequestId),
            RequestType = r.RequestType,
            RequesterName = r.RequesterName,
            RequesterRole = r.RequesterRole,
            DepartmentName = r.DepartmentName,
            Interval = ReviewQueueItem.DescribeInterval(r),
            Details = RequestService.DescribeDates(r),
            Reason = r.Reason,
            SubmittedAt = r.SubmittedAt,
            Status = r.Status.ToString(),
            AssignedReviewerId = r.AssignedReviewerId,
            AssignedReviewerName = r.AssignedReviewerName,
            ClaimedByMe = r.AssignedReviewerId == adminId,
            ReviewerName = r.ReviewerName,
            ReviewedAt = r.ReviewedAt,
            ReviewRemarks = r.ReviewRemarks
        };

        private static AdminQueueItem ToQueueItem(RequestOverview r, int adminId) => new()
        {
            RequestId = RequestKeys.Format(r.RequestType, r.RequestId),
            RequestType = r.RequestType,
            RequesterName = r.RequesterName,
            RequesterRole = r.RequesterRole,
            Details = RequestService.DescribeDates(r),
            Reason = r.Reason,
            SubmittedAt = r.SubmittedAt,
            AssignedReviewerId = r.AssignedReviewerId,
            AssignedReviewerName = r.AssignedReviewerName,
            ClaimedByMe = r.AssignedReviewerId == adminId
        };

        // =====================================================================
        // Admin actions: claim, then approve or reject
        // =====================================================================

        public async Task<RequestResult> ClaimAsync(int adminId, string requestKey)
        {
            if (!RequestKeys.TryParse(requestKey, out var requestType, out var requestId))
                return RequestResult.NotFound();

            var denied = await CheckAdminAsync(adminId);                    // R10
            if (denied != null) return denied;

            var request = await _requests.GetRequestAsync(requestType, requestId);
            if (request == null) return RequestResult.NotFound();
            var key = RequestKeys.Format(request.RequestType, request.RequestId);

            if (!IsInAdminScope(request))                                    // R11
                return RequestResult.Forbidden("Admins review Employee and Manager requests only.");
            if (request.Status != RequestStatus.Pending)
                return AlreadyReviewed(key);
            if (request.AssignedReviewerId == adminId)
                return RequestResult.Success($"{key} is already claimed by you.");
            if (request.AssignedReviewerId != null)                          // R12
                return RequestResult.Conflict($"{key} is already assigned to {request.AssignedReviewerName}.");

            var changed = await _admin.ClaimAsync(request.RequestType, request.RequestId, adminId);
            if (changed == 0)                                                // R8
                return RequestResult.Conflict($"{key} was claimed or reviewed by someone else a moment ago.");

            return RequestResult.Success($"{key} claimed. You can review it now.");
        }

        /// <summary>Approve or reject a request this Admin has claimed. decision is "Approved" or "Rejected".</summary>
        public async Task<RequestResult> ReviewAsync(int adminId, string requestKey, string decision, string? remarks)
        {
            if (!RequestKeys.TryParse(requestKey, out var requestType, out var requestId))
                return RequestResult.NotFound();
            if (decision != "Approved" && decision != "Rejected")
                return RequestResult.Invalid("Choose Approve or Reject.");

            var denied = await CheckAdminAsync(adminId);                    // R10
            if (denied != null) return denied;

            var request = await _requests.GetRequestAsync(requestType, requestId);
            if (request == null) return RequestResult.NotFound();
            var key = RequestKeys.Format(request.RequestType, request.RequestId);

            if (!IsInAdminScope(request))                                    // R11
                return RequestResult.Forbidden("Admins review Employee and Manager requests only.");
            if (request.AssignedReviewerId != adminId)                       // R12
                return RequestResult.Forbidden("Claim this request before you decide it.");
            if (request.Status != RequestStatus.Pending)
                return AlreadyReviewed(key);

            remarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim();
            if (decision == "Rejected" && remarks == null)                   // R13
                return RequestResult.Invalid("Enter a reason for the rejection.");
            if (remarks != null && remarks.Length > RequestService.MaxTextLength)
                return RequestResult.Invalid($"Remarks can be at most {RequestService.MaxTextLength} characters.");

            if (request.IsLeave && decision == "Approved")
            {
                // Credits are checked again here, exactly like a Manager approval (R3 / R7).
                var outcome = await _requests.ApproveLeaveAsync(request, adminId, remarks);
                return outcome switch
                {
                    RequestRepository.LeaveApproval.Approved => RequestResult.Success($"{key} approved."),
                    RequestRepository.LeaveApproval.NotEnoughCredits => RequestResult.Invalid(
                        $"{request.RequesterName} does not have enough {request.LeaveTypeName} credits left. The request stays Pending."),
                    _ => AlreadyReviewed(key)
                };
            }

            var changed = await _requests.DecideAsync(request.RequestType, request.RequestId, adminId, decision, remarks);
            if (changed == 0) return AlreadyReviewed(key);                   // R8
            return RequestResult.Success($"{key} {decision.ToLowerInvariant()}.");
        }

        // =====================================================================
        // The rules, one small method each
        // =====================================================================

        /// <summary>R10: the caller must be an Admin whose employee record and login are both Active.</summary>
        private async Task<RequestResult?> CheckAdminAsync(int adminId)
        {
            var admin = await _requests.GetRequesterAsync(adminId);
            if (admin == null || admin.AccessRole != "Admin")
                return RequestResult.Forbidden("Only an Admin can do this.");
            if (admin.EmploymentStatus != "Active" || admin.AccountStatus != "Active")
                return RequestResult.Forbidden("Your account is inactive.");
            return null;
        }

        /// <summary>R11: Employee and Manager requests only.</summary>
        private static bool IsInAdminScope(RequestOverview request) =>
            request.RequesterRole == "Employee" || request.RequesterRole == "Manager";

        private static RequestResult AlreadyReviewed(string requestKey) =>
            RequestResult.Conflict($"Request {requestKey} has already been reviewed and can no longer be changed.");
    }
}
