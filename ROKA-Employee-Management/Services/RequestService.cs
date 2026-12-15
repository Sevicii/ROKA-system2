using System.Globalization;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// The answer to "did it work?" for every request action.
    /// StatusCode: 200 ok, 400 bad input, 403 not allowed, 404 not found,
    /// 409 the request changed meanwhile (for example it was already reviewed).
    /// </summary>
    /// <summary>One calendar-year piece of a leave request (start and end dates inclusive).</summary>
    public record LeaveSegment(DateTime Start, DateTime End)
    {
        public int Days => (End.Date - Start.Date).Days + 1;
    }

    public record RequestResult(bool Ok, int StatusCode, string Message)
    {
        public static RequestResult Success(string message) => new(true, 200, message);
        public static RequestResult Invalid(string message) => new(false, 400, message);
        public static RequestResult Forbidden(string message) => new(false, 403, message);
        public static RequestResult NotFound() => new(false, 404, "This request no longer exists.");
        public static RequestResult Conflict(string message) => new(false, 409, message);
    }

    /// <summary>
    /// ALL the rules for Leave, Overtime and Undertime requests live in this file.
    /// The database does not check anything; controllers call these methods, and
    /// these methods call Data/RequestRepository.cs only after the rules pass.
    ///
    ///   R1  Active requester   The employee record AND the login account must be Active.
    ///   R2  Reason             Required, not blank, at most 1000 characters.
    ///   R3  Leave              Leave type chosen and active; start and end date given;
    ///                          end on or after start; each request stays within one
    ///                          calendar year: a new request that crosses Dec 31 is
    ///                          split into linked segments (one per year, each using its
    ///                          own start year as the balance year); a balance exists
    ///                          for every year; requested days fit in the days still
    ///                          available (Pending requests do not reserve days).
    ///   R4  Overtime/Undertime Start and end given; end after start; whole minutes.
    ///   R5  Who reviews        Employee -> their manager (or the department's fallback
    ///                          manager). Manager and above -> nobody yet (an Admin
    ///                          will review it; stays Pending until then).
    ///   R6  Edit / Delete      Only your own request, and only while it is Pending.
    ///   R7  Review             Only a Manager who is available for review, only
    ///                          requests assigned to them, only Pending requests from
    ///                          Employees. Rejecting needs remarks. Approving leave
    ///                          checks the credits again.
    ///   R8  Changed meanwhile  The SQL only touches Pending rows; if nothing changed,
    ///                          the request was reviewed meanwhile (409).
    ///   R9  No past dates      A request cannot start before now: leave starts today
    ///                          or later, overtime / undertime start at the current
    ///                          minute or later. When editing, this is only checked
    ///                          if the start was changed.
    ///   R10 Attachment         Leave only, one optional PDF / JPG / PNG of at most 5 MB
    ///                          (checks in Services/AttachmentService.cs). Saved with the
    ///                          FIRST segment, in the same transaction; deleting the request
    ///                          deletes the file. Editing a request keeps its file.
    /// </summary>
    public class RequestService
    {
        public const int MaxTextLength = 1000;

        private readonly RequestRepository _repository;
        private readonly AttachmentService _attachments;

        public RequestService(RequestRepository repository, AttachmentService attachments)
        {
            _repository = repository;
            _attachments = attachments;
        }

        // =====================================================================
        // Employee actions: submit, edit, delete
        // =====================================================================

        public async Task<RequestResult> SubmitAsync(int employeeId, string requestType, NewRequestInput input)
        {
            var requester = await _repository.GetRequesterAsync(employeeId);
            var problem = CheckRequesterActive(requester)                          // R1
                          ?? await CheckDetailsAsync(employeeId, requestType, input, allowYearSplit: true) // R2, R3, R4
                          ?? CheckNotInPast(requestType, input, currentStart: null); // R9
            if (problem != null) return RequestResult.Invalid(problem);

            if (input.Attachment != null)                                           // R10
            {
                if (requestType != RequestTypes.Leave)
                    return RequestResult.Invalid("Attachments can only be added to leave requests.");
                var fileProblem = await AttachmentService.ValidateAsync(input.Attachment);
                if (fileProblem != null) return RequestResult.Invalid(fileProblem);
            }

            var reviewerId = ChooseReviewer(requester!);                            // R5
            var reason = input.Reason!.Trim();
            int newId;

            if (requestType == RequestTypes.Leave)
            {
                // R3: a span that crosses Dec 31 is saved as linked segments, one per calendar year.
                var segments = SplitByCalendarYear(input.Start!.Value.Date, input.End!.Value.Date);

                // R10: the file is written first, then linked in the same transaction as the request;
                // if saving the request fails, the file is removed again.
                var stored = input.Attachment == null ? null : await _attachments.SaveAsync(input.Attachment);
                List<int> ids;
                try
                {
                    ids = await _repository.InsertLeaveSegmentsAsync(employeeId, input.LeaveTypeId!.Value,
                        segments, requester!.WagePerDay, reason, reviewerId, stored);
                }
                catch
                {
                    _attachments.Delete(stored?.StoredName);
                    throw;
                }
                newId = ids[0];

                if (ids.Count > 1)
                {
                    var parts = string.Join(" and ", segments.Select((seg, i) =>
                        $"{RequestKeys.Format(RequestTypes.Leave, ids[i])} ({seg.Start.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)} – {seg.End.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)})"));
                    var who = reviewerId == null ? "It will be reviewed by an Admin." : "Submitted for review.";
                    return RequestResult.Success(
                        $"Leave request submitted. It crosses Dec 31, so it was split into {ids.Count} linked requests: {parts}. {who}");
                }
            }
            else
            {
                newId = await _repository.InsertTimeRequestAsync(requestType, employeeId,
                    WholeMinutes(input.Start!.Value), WholeMinutes(input.End!.Value), reason, reviewerId);
            }

            var key = RequestKeys.Format(requestType, newId);
            return RequestResult.Success(reviewerId == null
                ? $"{requestType} request {key} submitted. It will be reviewed by an Admin."
                : $"{requestType} request {key} submitted for review.");
        }

        public async Task<RequestResult> EditAsync(int employeeId, string requestKey, NewRequestInput input)
        {
            var (request, problem) = await FindOwnPendingRequestAsync(employeeId, requestKey); // R6
            if (problem != null) return problem;

            var requester = await _repository.GetRequesterAsync(employeeId);
            var invalid = CheckRequesterActive(requester)                                    // R1
                          ?? await CheckDetailsAsync(employeeId, request!.RequestType, input, allowYearSplit: false) // R2, R3, R4
                          ?? CheckNotInPast(request.RequestType, input, request.StartAt);    // R9
            if (invalid != null) return RequestResult.Invalid(invalid);

            var reason = input.Reason!.Trim();
            var changed = request!.IsLeave
                ? await _repository.UpdateLeaveAsync(request.RequestId, employeeId, input.LeaveTypeId!.Value,
                      input.Start!.Value.Date, input.End!.Value.Date, reason)
                : await _repository.UpdateTimeRequestAsync(request.RequestType, request.RequestId, employeeId,
                      WholeMinutes(input.Start!.Value), WholeMinutes(input.End!.Value), reason);

            var key = RequestKeys.Format(request.RequestType, request.RequestId);
            if (changed == 0) return AlreadyReviewed(key);                                   // R8
            return RequestResult.Success($"Request {key} updated.");
        }

        public async Task<RequestResult> DeleteAsync(int employeeId, string requestKey)
        {
            var (request, problem) = await FindOwnPendingRequestAsync(employeeId, requestKey); // R6
            if (problem != null) return problem;

            var key = RequestKeys.Format(request!.RequestType, request.RequestId);
            var storedFile = request.IsLeave ? await _attachments.GetStoredNameAsync(request.RequestId) : null;
            var deleted = await _repository.DeleteAsync(request.RequestType, request.RequestId, employeeId);
            if (deleted == 0) return AlreadyReviewed(key);                                   // R8
            _attachments.Delete(storedFile);                                                 // R10 (the row went with the request)
            return RequestResult.Success($"Request {key} deleted.");
        }

        // =====================================================================
        // Manager action: approve or reject (R7)
        // =====================================================================

        public async Task<RequestResult> ReviewAsync(int reviewerId, string requestKey, string decision, string? remarks)
        {
            if (!RequestKeys.TryParse(requestKey, out var requestType, out var requestId))
                return RequestResult.NotFound();
            if (decision != "Approved" && decision != "Rejected")
                return RequestResult.Invalid("Choose Approve or Reject.");

            var reviewer = await _repository.GetRequesterAsync(reviewerId);
            if (reviewer == null || reviewer.AccessRole != "Manager")
                return RequestResult.Forbidden("Only a Manager can review requests.");
            if (!reviewer.ReviewAvailable)
                return RequestResult.Forbidden("You are marked unavailable for review.");

            var request = await _repository.GetRequestAsync(requestType, requestId);
            if (request == null) return RequestResult.NotFound();
            var key = RequestKeys.Format(request.RequestType, request.RequestId);

            if (request.AssignedReviewerId != reviewerId)
                return RequestResult.Forbidden("This request is not assigned to you.");
            if (request.RequesterId == reviewerId)
                return RequestResult.Forbidden("You cannot review your own request.");
            if (request.RequesterRole != "Employee")
                return RequestResult.Forbidden("Requests from Managers and above are reviewed by an Admin.");
            if (request.Status != RequestStatus.Pending)
                return AlreadyReviewed(key);

            remarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim();
            if (decision == "Rejected" && remarks == null)
                return RequestResult.Invalid("Enter a reason for the rejection.");
            if (remarks != null && remarks.Length > MaxTextLength)
                return RequestResult.Invalid($"Remarks can be at most {MaxTextLength} characters.");

            if (request.IsLeave && decision == "Approved")
            {
                // Credits are checked again here: other approvals may have used them
                // up since the employee submitted (R3 / R7).
                var outcome = await _repository.ApproveLeaveAsync(request, reviewerId, remarks);
                return outcome switch
                {
                    RequestRepository.LeaveApproval.Approved => RequestResult.Success($"{key} approved."),
                    RequestRepository.LeaveApproval.NotEnoughCredits => RequestResult.Invalid(
                        $"{request.RequesterName} does not have enough {request.LeaveTypeName} credits left. The request stays Pending."),
                    _ => AlreadyReviewed(key)
                };
            }

            var changed = await _repository.DecideAsync(request.RequestType, request.RequestId, reviewerId, decision, remarks);
            if (changed == 0) return AlreadyReviewed(key);                                   // R8
            return RequestResult.Success($"{key} {decision.ToLowerInvariant()}.");
        }

        // =====================================================================
        // The rules, one small method each
        // =====================================================================

        /// <summary>R1: the employee record and the login account must both be Active.</summary>
        private static string? CheckRequesterActive(RequesterInfo? requester)
        {
            if (requester == null || requester.EmploymentStatus != "Active" || requester.AccountStatus != "Active")
                return "Your account is inactive, so you cannot file or change requests.";
            return null;
        }

        /// <summary>R2 + R3 (leave) or R2 + R4 (overtime / undertime). Returns an error message or null.</summary>
        private async Task<string?> CheckDetailsAsync(int employeeId, string requestType, NewRequestInput input, bool allowYearSplit)
        {
            // R2 Reason
            if (string.IsNullOrWhiteSpace(input.Reason)) return "Enter a reason.";
            if (input.Reason.Trim().Length > MaxTextLength) return $"The reason can be at most {MaxTextLength} characters.";

            if (requestType == RequestTypes.Leave)
                return await CheckLeaveAsync(employeeId, input, allowYearSplit);

            if (requestType == RequestTypes.Overtime || requestType == RequestTypes.Undertime)
                return CheckTimes(input);

            return "Unknown request type.";
        }

        /// <summary>
        /// R3: leave type, dates, one calendar year per request, enough days available.
        /// allowYearSplit = true for a new request: a span crossing Dec 31 is accepted and
        /// checked segment by segment against each year's balance. An edit must stay
        /// within the request's own year.
        /// </summary>
        private async Task<string?> CheckLeaveAsync(int employeeId, NewRequestInput input, bool allowYearSplit)
        {
            if (input.LeaveTypeId == null) return "Choose a leave type.";
            if (input.Start == null) return "Enter a start date.";
            if (input.End == null) return "Enter an end date.";

            var start = input.Start.Value.Date;
            var end = input.End.Value.Date;
            if (end < start) return "The end date cannot be before the start date.";
            if (end.Year != start.Year && !allowYearSplit)
                return "A leave request must stay within one calendar year. Change the dates, or delete it and file a new request (it will be split at Dec 31).";

            var activeTypes = await _repository.GetActiveLeaveTypesAsync();
            if (!activeTypes.Any(t => t.Id == input.LeaveTypeId))
                return "This leave type is not available.";

            foreach (var segment in SplitByCalendarYear(start, end))
            {
                var year = segment.Start.Year;
                var balance = (await _repository.GetLeaveBalancesAsync(employeeId, year))
                    .FirstOrDefault(b => b.LeaveTypeId == input.LeaveTypeId);
                if (balance == null)
                    return $"You have no leave balance for {year} yet. Contact HR.";

                var days = segment.Days;
                if (days > balance.AvailableDays)
                    return $"You asked for {days} day(s) of {balance.LeaveTypeName} in {year}, but only {balance.AvailableDays} day(s) are available for {year}.";
            }

            return null;
        }

        /// <summary>
        /// R3: cuts a leave span at every Dec 31 so no segment spans two calendar years.
        /// Dec 30 – Jan 2 becomes Dec 30 – Dec 31 and Jan 1 – Jan 2.
        /// </summary>
        public static List<LeaveSegment> SplitByCalendarYear(DateTime start, DateTime end)
        {
            var segments = new List<LeaveSegment>();
            var from = start.Date;
            while (from <= end.Date)
            {
                var yearEnd = new DateTime(from.Year, 12, 31);
                var to = end.Date < yearEnd ? end.Date : yearEnd;
                segments.Add(new LeaveSegment(from, to));
                from = to.AddDays(1);
            }
            return segments;
        }

        /// <summary>R4: start and end given, end after start (whole minutes).</summary>
        private static string? CheckTimes(NewRequestInput input)
        {
            if (input.Start == null) return "Enter a start date and time.";
            if (input.End == null) return "Enter an end date and time.";
            if (WholeMinutes(input.End.Value) <= WholeMinutes(input.Start.Value))
                return "The end time must be after the start time.";
            return null;
        }

        /// <summary>
        /// R9: the request cannot start before now. Runs after R3 / R4, so Start is
        /// known to be filled in, and End is known to be on or after Start.
        /// currentStart = the saved start when editing (null for a new request):
        /// an unchanged start is accepted, so an old Pending request can still be fixed.
        /// </summary>
        private static string? CheckNotInPast(string requestType, NewRequestInput input, DateTime? currentStart)
        {
            var now = DateTime.Now;

            if (requestType == RequestTypes.Leave)
            {
                var startDate = input.Start!.Value.Date;
                if (startDate == currentStart?.Date) return null;
                return startDate < now.Date ? "The start date cannot be in the past." : null;
            }

            var startAt = WholeMinutes(input.Start!.Value);
            if (startAt == currentStart) return null;
            return startAt < WholeMinutes(now) ? "The start time cannot be in the past." : null;
        }

        /// <summary>
        /// R5: who will review a new request (null = an Admin, later). The employee's own manager when
        /// they can review right now, else the department's fallback when that one can, else the Admin queue.
        /// "Can review" = an active Manager who is not marked away (Data/CoverageSql.cs), the same order the
        /// re-routing on the Team Coverage page uses.
        /// </summary>
        private static int? ChooseReviewer(RequesterInfo requester)
        {
            if (requester.AccessRole != "Employee") return null;
            if (requester.ManagerId != null && requester.ManagerEligible) return requester.ManagerId;
            if (requester.FallbackManagerId != null && requester.FallbackEligible) return requester.FallbackManagerId;
            return null;
        }

        /// <summary>R6: finds the request and checks it is yours and still Pending.</summary>
        private async Task<(RequestOverview? Request, RequestResult? Problem)> FindOwnPendingRequestAsync(int employeeId, string requestKey)
        {
            if (!RequestKeys.TryParse(requestKey, out var requestType, out var requestId))
                return (null, RequestResult.NotFound());

            var request = await _repository.GetRequestAsync(requestType, requestId);
            if (request == null || request.RequesterId != employeeId)   // someone else's request looks "not found"
                return (null, RequestResult.NotFound());
            if (request.Status != RequestStatus.Pending)
                return (null, AlreadyReviewed(RequestKeys.Format(requestType, requestId)));

            return (request, null);
        }

        private static RequestResult AlreadyReviewed(string requestKey) =>
            RequestResult.Conflict($"Request {requestKey} has already been reviewed and can no longer be changed.");

        /// <summary>Drops seconds: 14:30:59 becomes 14:30:00.</summary>
        private static DateTime WholeMinutes(DateTime value) =>
            new(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0);

        // =====================================================================
        // Page data (read only)
        // =====================================================================

        /// <summary>Employee dashboard: stat cards, balances and recent requests.</summary>
        public async Task<DashboardViewModel> BuildDashboardAsync(int employeeId)
        {
            var requests = await _repository.GetMyRequestsAsync(employeeId);
            return await BuildDashboardAsync(employeeId, requests);
        }

        /// <summary>Request History: every request of this person (any role), all types, newest first.</summary>
        public async Task<RequestsPageModel> BuildHistoryPageAsync(int employeeId)
        {
            var requests = await _repository.GetMyRequestsAsync(employeeId);

            return new RequestsPageModel
            {
                Dashboard = await BuildDashboardAsync(employeeId, requests),
                Records = requests
            };
        }

        /// <summary>Manager pages: requests assigned to this manager plus team numbers.</summary>
        public async Task<ManagerPageModel> BuildManagerPageAsync(int managerId, string? requestType)
        {
            var manager = await _repository.GetRequesterAsync(managerId);
            var stats = await _repository.GetTeamStatsAsync(managerId);

            return new ManagerPageModel
            {
                Type = requestType,
                Records = await _repository.GetAssignedRequestsAsync(managerId, requestType),
                TeamSize = (int)stats.TeamSize,
                OnLeaveToday = (int)stats.OnLeaveToday,
                UndertimeToday = (int)stats.UndertimeToday,
                OvertimeThisMonth = stats.OvertimeHoursThisMonth,
                CanReview = manager?.ReviewAvailable ?? false
            };
        }

        private async Task<DashboardViewModel> BuildDashboardAsync(int employeeId, List<RequestOverview> requests)
        {
            var year = DateTime.Today.Year;
            // This year's balances, plus next year's when HR has set them up (a request filed in
            // December for January, or the second segment of a split leave, uses next year's credits).
            var balances = (await _repository.GetLeaveBalancesAsync(employeeId, year))
                .Select(b => (Year: year, Row: b))
                .Concat((await _repository.GetLeaveBalancesAsync(employeeId, year + 1)).Select(b => (Year: year + 1, Row: b)))
                .ToList();

            return new DashboardViewModel
            {
                // The dashboard tracks this year's requests, plus anything still Pending.
                Requests = requests
                    .Where(r => r.SubmittedAt.Year == year || r.Status == RequestStatus.Pending)
                    .Select(ToRecentItem)
                    .ToList(),
                LeaveTypes = await _repository.GetActiveLeaveTypesAsync(),
                CurrentYear = year,
                LeaveBalances = balances.Select(b => new LeaveBalanceItem
                {
                    Name = b.Row.LeaveTypeName,
                    Year = b.Year,
                    Total = b.Row.TotalDays,
                    Used = b.Row.UsedDays,
                    PendingDays = b.Row.PendingDays
                }).ToList()
            };
        }

        /// <summary>One table row on the employee dashboard.</summary>
        private static RecentRequestItem ToRecentItem(RequestOverview r) => new()
        {
            RequestId = RequestKeys.Format(r.RequestType, r.RequestId),
            AttachmentLeaveId = r.HasAttachment ? r.RequestId : null,
            Type = r.RequestType,
            DateAndDuration = DescribeDates(r),
            Reason = r.Reason,
            Status = r.Status,
            LeaveType = r.LeaveTypeName,
            LeaveTypeId = r.LeaveTypeId,
            Days = r.RequestedDays,
            Hours = r.IsLeave ? null : (double)r.RequestedHours,
            SubmittedOn = r.SubmittedAt.ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture),
            ReviewedBy = r.ReviewerName,
            ReviewRemarks = r.ReviewRemarks,
            ReviewedOn = r.ReviewedAt?.ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture),
            StartValue = r.StartAt.ToString(r.IsLeave ? "yyyy-MM-dd" : "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture),
            EndValue = r.EndAt.ToString(r.IsLeave ? "yyyy-MM-dd" : "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture)
        };

        /// <summary>"Dec 10, 2026 – Dec 12, 2026 (3 days)" or "Dec 15, 2026 17:17 – Dec 15, 2026 18:02 · 0.8 hrs (45 mins)".</summary>
        public static string DescribeDates(RequestOverview r)
        {
            var c = CultureInfo.InvariantCulture;
            if (r.IsLeave)
                return $"{r.StartAt.ToString("MMM d, yyyy", c)} – {r.EndAt.ToString("MMM d, yyyy", c)} ({r.RequestedDays} {(r.RequestedDays == 1 ? "day" : "days")})";

            return DescribeTimeSpan(r.StartAt, r.EndAt, r.RequestedMinutes);
        }

        /// <summary>
        /// The one wording for an Overtime / Undertime span, used by every page:
        /// "Dec 15, 2026 17:17 – Dec 15, 2026 18:02 · 0.8 hrs (45 mins)".
        /// </summary>
        public static string DescribeTimeSpan(DateTime start, DateTime end, long? requestedMinutes)
        {
            var c = CultureInfo.InvariantCulture;
            var minutes = requestedMinutes ?? (long)Math.Round((end - start).TotalMinutes);
            var hours = (minutes / 60m).ToString("0.#", c);
            return $"{start.ToString("MMM d, yyyy HH:mm", c)} – {end.ToString("MMM d, yyyy HH:mm", c)} · {hours} hrs ({minutes} mins)";
        }
    }
}
