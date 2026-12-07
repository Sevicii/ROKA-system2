using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Models.Entities;

namespace ROKA_Employee_Management.Services
{
    public enum ChangeOutcome
    {
        Success,
        Invalid,
        NotFound,
        Conflict
    }

    public sealed record ChangeResult(ChangeOutcome Outcome, string Message)
    {
        public static ChangeResult Success(string message) => new(ChangeOutcome.Success, message);
        public static ChangeResult Invalid(string message) => new(ChangeOutcome.Invalid, message);
        public static ChangeResult NotFound() => new(ChangeOutcome.NotFound, "This request was not found.");
        public static ChangeResult Conflict(string message) => new(ChangeOutcome.Conflict, message);
    }

    public interface IMyRequestService
    {
        Task<ChangeResult> EditAsync(int actorId, RequestEditInput input);
        Task<ChangeResult> DeleteAsync(int actorId, string requestId);
    }

    /// <summary>
    /// "My requests": a requester edits or deletes their own leave, overtime or
    /// undertime request while it is Pending (workflow page 2, schema rule R3).
    /// Approved and Rejected requests stay read-only and are retained.
    ///
    /// This service checks that the actor is the requester and writes the audit
    /// event in the same transaction. The database triggers are the final guard:
    /// they reject the change if a reviewer decided the request in the meantime.
    /// </summary>
    public class MyRequestService : IMyRequestService
    {
        public const int MaxReasonLength = 1000;

        private const string NotPendingMessage =
            "This request has already been reviewed, so it can no longer be edited or deleted.";

        private readonly ApplicationDbContext _db;

        public MyRequestService(ApplicationDbContext db)
        {
            _db = db;
        }

        // ------------------------------------------------------------------
        // Edit
        // ------------------------------------------------------------------

        public async Task<ChangeResult> EditAsync(int actorId, RequestEditInput input)
        {
            if (!RequestKeys.TryParse(input.RequestId, out var type, out var id))
                return ChangeResult.NotFound();

            var reason = (input.Reason ?? string.Empty).Trim();
            if (reason.Length == 0)
                return ChangeResult.Invalid("Reason is required.");
            if (reason.Length > MaxReasonLength)
                return ChangeResult.Invalid($"Reason must be {MaxReasonLength} characters or fewer.");

            var key = RequestKeys.Format(type, id);
            return type switch
            {
                RequestTypes.Leave => await EditLeaveAsync(actorId, id, key, input, reason),
                RequestTypes.Overtime => await EditTimeRangeAsync<OvertimeRequest>(actorId, type, id, key, input, reason),
                _ => await EditTimeRangeAsync<UndertimeRequest>(actorId, type, id, key, input, reason)
            };
        }

        private async Task<ChangeResult> EditLeaveAsync(int actorId, int id, string key, RequestEditInput input, string reason)
        {
            if (input.LeaveTypeId is not int leaveTypeId)
                return ChangeResult.Invalid("Choose a leave type.");
            if (!TryParseDate(input.StartDate, out var start) || !TryParseDate(input.EndDate, out var end))
                return ChangeResult.Invalid("Enter a valid start date and end date.");
            if (end < start)
                return ChangeResult.Invalid("The end date cannot be before the start date.");
            if (end.Year != start.Year)
                return ChangeResult.Invalid(
                    "An edited leave request must stay within one calendar year. To cover dates in another year, delete this request and submit a new one.");

            var request = await _db.LeaveRequests
                .FirstOrDefaultAsync(r => r.LeaveRequestId == id && r.EmployeeId == actorId);
            if (request == null)
                return ChangeResult.NotFound();
            if (request.Status != RequestStatus.Pending)
                return ChangeResult.Conflict(NotPendingMessage);

            if (leaveTypeId != request.LeaveTypeId)
            {
                var isActive = await _db.LeaveTypes
                    .Where(t => t.LeaveTypeId == leaveTypeId)
                    .Select(t => (bool?)t.IsActive)
                    .FirstOrDefaultAsync();
                if (isActive != true)
                    return ChangeResult.Invalid("Choose an active leave type.");
            }

            var year = (short)start.Year;
            var hasBalance = await _db.EmployeeLeaveBalances
                .AnyAsync(b => b.EmployeeId == actorId && b.LeaveTypeId == leaveTypeId && b.BalanceYear == year);
            if (!hasBalance)
                return ChangeResult.Invalid($"You have no balance for this leave type in {year}.");

            var before = LeaveValues(request);
            request.LeaveTypeId = leaveTypeId;
            request.BalanceYear = year;
            request.StartDate = start;
            request.EndDate = end;
            request.Reason = reason;

            if (!_db.ChangeTracker.HasChanges())
                return ChangeResult.Success("No changes to save.");

            AddAudit(actorId, "RequestEdited", "leave_request", id, before, LeaveValues(request));
            return await SaveAsync(RequestTypes.Leave, id, $"Request {key} updated.");
        }

        private async Task<ChangeResult> EditTimeRangeAsync<T>(int actorId, string type, int id, string key,
            RequestEditInput input, string reason) where T : TimeRangeRequest
        {
            if (!TryParseMinute(input.StartAt, out var startAt) || !TryParseMinute(input.EndAt, out var endAt))
                return ChangeResult.Invalid("Enter a valid start and end date and time.");
            if (endAt <= startAt)
                return ChangeResult.Invalid("The end time must be after the start time.");

            var request = await _db.Set<T>().FindAsync(id);
            if (request == null || request.EmployeeId != actorId)
                return ChangeResult.NotFound();
            if (request.Status != RequestStatus.Pending)
                return ChangeResult.Conflict(NotPendingMessage);

            var before = TimeRangeValues(request);
            request.StartAt = startAt;
            request.EndAt = endAt;
            request.Reason = reason;

            if (!_db.ChangeTracker.HasChanges())
                return ChangeResult.Success("No changes to save.");

            AddAudit(actorId, "RequestEdited", EntityType(type), id, before, TimeRangeValues(request));
            return await SaveAsync(type, id, $"Request {key} updated.");
        }

        // ------------------------------------------------------------------
        // Delete
        // ------------------------------------------------------------------

        public async Task<ChangeResult> DeleteAsync(int actorId, string requestId)
        {
            if (!RequestKeys.TryParse(requestId, out var type, out var id))
                return ChangeResult.NotFound();

            // A leave span split at 31 December is deleted from its last segment
            // backwards, so several statements must commit together.
            var strategy = _db.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                await using var transaction = await _db.Database.BeginTransactionAsync();

                var result = type == RequestTypes.Leave
                    ? await DeleteLeaveAsync(actorId, id)
                    : await DeleteTimeRangeAsync(actorId, type, id);

                if (result.Outcome == ChangeOutcome.Success)
                    await transaction.CommitAsync();
                return result;
            });
        }

        private async Task<ChangeResult> DeleteLeaveAsync(int actorId, int id)
        {
            var request = await _db.LeaveRequests
                .FirstOrDefaultAsync(r => r.LeaveRequestId == id && r.EmployeeId == actorId);
            if (request == null)
                return ChangeResult.NotFound();
            if (request.Status != RequestStatus.Pending)
                return ChangeResult.Conflict(NotPendingMessage);

            // Later segments continue this one; they go with it.
            var chain = new List<LeaveRequest> { request };
            for (var next = await NextSegmentAsync(request.LeaveRequestId); next != null; next = await NextSegmentAsync(next.LeaveRequestId))
                chain.Add(next);

            var decided = chain.Skip(1).FirstOrDefault(r => r.Status != RequestStatus.Pending);
            if (decided != null)
                return ChangeResult.Conflict(
                    $"This leave continues as {RequestKeys.Format(RequestTypes.Leave, decided.LeaveRequestId)}, which has already been reviewed, so it cannot be deleted.");

            for (var i = chain.Count - 1; i >= 0; i--)
            {
                AddAudit(actorId, "RequestDeleted", "leave_request", chain[i].LeaveRequestId, LeaveValues(chain[i]), null);
                _db.LeaveRequests.Remove(chain[i]);
                var saved = await SaveAsync(RequestTypes.Leave, chain[i].LeaveRequestId, string.Empty);
                if (saved.Outcome != ChangeOutcome.Success)
                    return saved;
            }

            var key = RequestKeys.Format(RequestTypes.Leave, id);
            return chain.Count == 1
                ? ChangeResult.Success($"Request {key} deleted.")
                : ChangeResult.Success(
                    $"Request {key} deleted, with its next-year continuation {string.Join(", ", chain.Skip(1).Select(r => RequestKeys.Format(RequestTypes.Leave, r.LeaveRequestId)))}.");
        }

        private Task<LeaveRequest?> NextSegmentAsync(int leaveRequestId) =>
            _db.LeaveRequests.FirstOrDefaultAsync(r => r.ContinuesLeaveRequestId == leaveRequestId);

        private async Task<ChangeResult> DeleteTimeRangeAsync(int actorId, string type, int id)
        {
            TimeRangeRequest? request = type == RequestTypes.Overtime
                ? await _db.OvertimeRequests.FindAsync(id)
                : await _db.UndertimeRequests.FindAsync(id);
            if (request == null || request.EmployeeId != actorId)
                return ChangeResult.NotFound();
            if (request.Status != RequestStatus.Pending)
                return ChangeResult.Conflict(NotPendingMessage);

            AddAudit(actorId, "RequestDeleted", EntityType(type), id, TimeRangeValues(request), null);
            _db.Remove(request);
            return await SaveAsync(type, id, $"Request {RequestKeys.Format(type, id)} deleted.");
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        /// <summary>
        /// Saves, turning a database rule rejection into a message. If the request
        /// is no longer Pending (a reviewer decided it first), that is a conflict.
        /// </summary>
        private async Task<ChangeResult> SaveAsync(string type, int id, string successMessage)
        {
            try
            {
                await _db.SaveChangesAsync();
                return ChangeResult.Success(successMessage);
            }
            catch (DbUpdateException ex) when (DatabaseRuleErrors.TryGetMessage(ex, out var rule))
            {
                _db.ChangeTracker.Clear();
                var status = await CurrentStatusAsync(type, id);
                if (status == null)
                    return ChangeResult.NotFound();
                if (status != RequestStatus.Pending)
                    return ChangeResult.Conflict(NotPendingMessage);
                return ChangeResult.Invalid(rule);
            }
        }

        private Task<RequestStatus?> CurrentStatusAsync(string type, int id) => type switch
        {
            RequestTypes.Leave => _db.LeaveRequests.AsNoTracking()
                .Where(r => r.LeaveRequestId == id).Select(r => (RequestStatus?)r.Status).FirstOrDefaultAsync(),
            RequestTypes.Overtime => _db.OvertimeRequests.AsNoTracking()
                .Where(r => r.OvertimeRequestId == id).Select(r => (RequestStatus?)r.Status).FirstOrDefaultAsync(),
            _ => _db.UndertimeRequests.AsNoTracking()
                .Where(r => r.UndertimeRequestId == id).Select(r => (RequestStatus?)r.Status).FirstOrDefaultAsync()
        };

        /// <summary>Audit values hold only requester-entered fields: never wages or allowances.</summary>
        private void AddAudit(int actorId, string eventType, string entityType, int id, object? oldValues, object? newValues)
        {
            _db.AuditEvents.Add(new AuditEvent
            {
                ActorEmployeeId = actorId,
                EventType = eventType,
                EntityType = entityType,
                EntityId = id.ToString(CultureInfo.InvariantCulture),
                OldValues = oldValues == null ? null : JsonSerializer.Serialize(oldValues),
                NewValues = newValues == null ? null : JsonSerializer.Serialize(newValues)
            });
        }

        private static object LeaveValues(LeaveRequest r) => new
        {
            leave_type_id = r.LeaveTypeId,
            start_date = r.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            end_date = r.EndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            reason = r.Reason
        };

        private static object TimeRangeValues(TimeRangeRequest r) => new
        {
            start_at = r.StartAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            end_at = r.EndAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            reason = r.Reason
        };

        private static string EntityType(string requestType) =>
            requestType == RequestTypes.Overtime ? "overtime_request" : "undertime_request";

        private static bool TryParseDate(string? value, out DateOnly date) =>
            DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

        /// <summary>Accepts the datetime-local format; the database stores whole minutes only.</summary>
        private static bool TryParseMinute(string? value, out DateTime result)
        {
            var ok = DateTime.TryParseExact(value, new[] { "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed);
            result = ok ? new DateTime(parsed.Year, parsed.Month, parsed.Day, parsed.Hour, parsed.Minute, 0) : default;
            return ok;
        }
    }
}
