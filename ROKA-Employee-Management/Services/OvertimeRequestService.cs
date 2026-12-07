using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Models.Entities;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// Limits for one overtime request. If you change them, change the same three numbers at the
    /// top of wwwroot/js/overtime-requests.js so the browser check matches the server.
    /// </summary>
    public static class OvertimeRules
    {
        public const int MinMinutes = 15;          // at least 15 minutes
        public const int MaxMinutes = 12 * 60;     // at most 12 hours in one request
        public const int WindowDays = 30;          // can be filed up to 30 days back / ahead
    }

    public class OvertimeRequestService : IOvertimeRequestService
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private const string AlreadyReviewed = "This request was already reviewed by your manager.";

        private readonly AppDbContext _db;

        public OvertimeRequestService(AppDbContext db) => _db = db;

        // ------------------------------------------------------------------
        // Page
        // ------------------------------------------------------------------
        public async Task<OvertimeRequestsPageViewModel?> GetPageAsync(int employeeId, DateTime now)
        {
            var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId);
            if (employee == null) return null;

            var yearFrom = new DateOnly(now.Year, 1, 1);
            var yearTo = new DateOnly(now.Year, 12, 31);
            var monthFrom = new DateOnly(now.Year, now.Month, 1);
            var monthTo = monthFrom.AddMonths(1).AddDays(-1);   // "billing period" = the calendar month

            var rows = await _db.EmployeeRequests.AsNoTracking()
                .Where(r => r.EmployeeId == employeeId && r.Type == RequestType.Overtime
                            && r.StartDate >= yearFrom && r.StartDate <= yearTo)
                .OrderByDescending(r => r.SubmittedAt)
                .ThenByDescending(r => r.Id)
                .ToListAsync();

            var pendingCount = await _db.EmployeeRequests.CountAsync(r =>
                r.EmployeeId == employeeId && r.Type == RequestType.Overtime && r.Status == RequestStatus.Pending);

            var approved = rows.Where(r => r.Status == RequestStatus.Approved).ToList();

            var weekAgo = now.AddDays(-7);
            var hasNotifications = await _db.EmployeeRequests.AnyAsync(r =>
                r.EmployeeId == employeeId && r.Status != RequestStatus.Pending && r.ReviewedAt >= weekAgo);

            return new OvertimeRequestsPageViewModel
            {
                EmployeeName = employee.FullName,
                EmployeeEmail = employee.Email,
                HasNotifications = hasNotifications,
                MonthHours = (double)approved.Where(r => r.StartDate >= monthFrom && r.StartDate <= monthTo)
                                             .Sum(r => r.Hours ?? 0),
                PendingCount = pendingCount,
                YearHours = (double)approved.Sum(r => r.Hours ?? 0),
                Requests = rows.Select(ToRow).ToList()
            };
        }

        // ------------------------------------------------------------------
        // Create
        // ------------------------------------------------------------------
        public async Task<OvertimeResult> CreateAsync(int employeeId, OvertimeRequestForm form)
        {
            var employeeExists = await _db.Employees.AnyAsync(e => e.Id == employeeId);
            if (!employeeExists) return new OvertimeResult(OvertimeOutcome.NotFound, "Employee not found.");

            var (errors, data) = await ValidateAsync(employeeId, form, excludeId: null);
            if (errors.Count > 0 || data == null)
                return new OvertimeResult(OvertimeOutcome.Invalid, "Please fix the highlighted fields.", errors);

            var entity = new EmployeeRequest
            {
                EmployeeId = employeeId,
                Type = RequestType.Overtime,
                StartDate = DateOnly.FromDateTime(data.Start),
                StartTime = TimeOnly.FromDateTime(data.Start),
                EndDate = DateOnly.FromDateTime(data.End),
                EndTime = TimeOnly.FromDateTime(data.End),
                Hours = data.Hours,
                Reason = data.Reason,
                Status = RequestStatus.Pending,
                SubmittedAt = DateTime.Now
            };

            _db.EmployeeRequests.Add(entity);
            await _db.SaveChangesAsync();

            return new OvertimeResult(OvertimeOutcome.Ok, $"Overtime request {OvertimeRequestCode.Format(entity.Id)} submitted.");
        }

        // ------------------------------------------------------------------
        // Update (only while Pending)
        // ------------------------------------------------------------------
        public async Task<OvertimeResult> UpdateAsync(int employeeId, OvertimeRequestForm form)
        {
            if (!OvertimeRequestCode.TryParse(form.RequestId, out var id))
                return new OvertimeResult(OvertimeOutcome.Invalid, "Request ID is missing.");

            var existing = await _db.EmployeeRequests.AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == id && r.EmployeeId == employeeId && r.Type == RequestType.Overtime);
            if (existing == null) return new OvertimeResult(OvertimeOutcome.NotFound, "Request not found.");
            if (existing.Status != RequestStatus.Pending) return new OvertimeResult(OvertimeOutcome.Conflict, AlreadyReviewed);

            var (errors, data) = await ValidateAsync(employeeId, form, excludeId: id);
            if (errors.Count > 0 || data == null)
                return new OvertimeResult(OvertimeOutcome.Invalid, "Please fix the highlighted fields.", errors);

            var startDate = DateOnly.FromDateTime(data.Start);
            var endDate = DateOnly.FromDateTime(data.End);
            var startTime = TimeOnly.FromDateTime(data.Start);
            var endTime = TimeOnly.FromDateTime(data.End);

            // "Status == Pending" is part of the UPDATE itself, so a manager approving at the
            // same moment can never be overwritten.
            var updated = await _db.EmployeeRequests
                .Where(r => r.Id == id && r.EmployeeId == employeeId && r.Status == RequestStatus.Pending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.StartDate, startDate)
                    .SetProperty(r => r.EndDate, endDate)
                    .SetProperty(r => r.StartTime, (TimeOnly?)startTime)
                    .SetProperty(r => r.EndTime, (TimeOnly?)endTime)
                    .SetProperty(r => r.Hours, (decimal?)data.Hours)
                    .SetProperty(r => r.Reason, data.Reason));

            return updated > 0
                ? new OvertimeResult(OvertimeOutcome.Ok, $"Overtime request {OvertimeRequestCode.Format(id)} updated.")
                : new OvertimeResult(OvertimeOutcome.Conflict, AlreadyReviewed);
        }

        // ------------------------------------------------------------------
        // Delete (only while Pending)
        // ------------------------------------------------------------------
        public async Task<OvertimeResult> DeleteAsync(int employeeId, string requestCode)
        {
            if (!OvertimeRequestCode.TryParse(requestCode, out var id))
                return new OvertimeResult(OvertimeOutcome.Invalid, "Request ID is missing.");

            var deleted = await _db.EmployeeRequests
                .Where(r => r.Id == id && r.EmployeeId == employeeId && r.Type == RequestType.Overtime
                            && r.Status == RequestStatus.Pending)
                .ExecuteDeleteAsync();

            if (deleted > 0)
                return new OvertimeResult(OvertimeOutcome.Ok, $"Request {OvertimeRequestCode.Format(id)} deleted.");

            var exists = await _db.EmployeeRequests.AnyAsync(r =>
                r.Id == id && r.EmployeeId == employeeId && r.Type == RequestType.Overtime);
            return exists
                ? new OvertimeResult(OvertimeOutcome.Conflict, AlreadyReviewed)
                : new OvertimeResult(OvertimeOutcome.NotFound, "Request not found.");
        }

        // ------------------------------------------------------------------
        // Validation - the same rules the page checks in the browser,
        // checked again here because the browser can't be trusted.
        // ------------------------------------------------------------------
        private record Validated(DateTime Start, DateTime End, decimal Hours, string Reason);

        private async Task<(Dictionary<string, string> Errors, Validated? Data)> ValidateAsync(
            int employeeId, OvertimeRequestForm form, int? excludeId)
        {
            var errors = new Dictionary<string, string>();

            var reason = (form.Reason ?? string.Empty).Trim();
            if (reason.Length == 0) errors["reason"] = "Reason is required.";
            else if (reason.Length > 250) errors["reason"] = "Reason must be 250 characters or fewer.";

            if (form.StartAt == null) errors["startAt"] = "Start date & time is required.";
            if (form.EndAt == null) errors["endAt"] = "End date & time is required.";
            if (errors.ContainsKey("startAt") || errors.ContainsKey("endAt") || form.StartAt == null || form.EndAt == null)
                return (errors, null);

            var start = TrimToMinute(form.StartAt.Value);
            var end = TrimToMinute(form.EndAt.Value);

            var today = DateTime.Today;
            if (start.Date < today.AddDays(-OvertimeRules.WindowDays))
                errors["startAt"] = $"Overtime can only be filed for the last {OvertimeRules.WindowDays} days.";
            else if (start.Date > today.AddDays(OvertimeRules.WindowDays))
                errors["startAt"] = $"Overtime can't be filed more than {OvertimeRules.WindowDays} days ahead.";

            var minutes = (int)(end - start).TotalMinutes;
            if (end <= start)
                errors["endAt"] = "End time must be after the start time.";
            else if (minutes < OvertimeRules.MinMinutes)
                errors["endAt"] = $"Overtime must be at least {OvertimeRules.MinMinutes} minutes.";
            else if (minutes > OvertimeRules.MaxMinutes)
                errors["endAt"] = $"Overtime can't be longer than {OvertimeRules.MaxMinutes / 60} hours in one request.";

            if (errors.Count > 0) return (errors, null);

            // No two overtime requests (pending or approved) may cover the same time.
            var startDate = DateOnly.FromDateTime(start);
            var endDate = DateOnly.FromDateTime(end);

            var neighbours = await _db.EmployeeRequests.AsNoTracking()
                .Where(r => r.EmployeeId == employeeId && r.Type == RequestType.Overtime
                            && r.Status != RequestStatus.Rejected
                            && (excludeId == null || r.Id != excludeId)
                            && r.StartDate <= endDate && r.EndDate >= startDate)
                .ToListAsync();

            if (neighbours.Any(r => { var (s, e) = SpanOf(r); return s < end && e > start; }))
            {
                errors["startAt"] = "You already have an overtime request that overlaps this time.";
                return (errors, null);
            }

            return (errors, new Validated(start, end, Math.Round(minutes / 60m, 2), reason));
        }

        private static DateTime TrimToMinute(DateTime value) =>
            new(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0);

        // ------------------------------------------------------------------
        // Formatting
        // ------------------------------------------------------------------

        // Start and end as real date-times. Old rows saved before times existed fall back to
        // "starts 18:00, lasts <Hours>".
        private static (DateTime Start, DateTime End) SpanOf(EmployeeRequest r)
        {
            if (r.StartTime.HasValue && r.EndTime.HasValue)
                return (r.StartDate.ToDateTime(r.StartTime.Value), r.EndDate.ToDateTime(r.EndTime.Value));

            var start = r.StartDate.ToDateTime(new TimeOnly(18, 0));
            return (start, start.AddMinutes((double)((r.Hours ?? 0) * 60)));
        }

        private static OvertimeRequestRow ToRow(EmployeeRequest r)
        {
            var (start, end) = SpanOf(r);
            var minutes = (int)Math.Round((end - start).TotalMinutes);
            var hours = r.Hours ?? Math.Round(minutes / 60m, 2);

            var interval = r.StartTime.HasValue && r.EndTime.HasValue
                ? $"{r.StartTime.Value.ToString("HH:mm", Inv)}–{r.EndTime.Value.ToString("HH:mm", Inv)}"
                : "—";
            if (r.EndDate > r.StartDate) interval += " (+1 day)";

            return new OvertimeRequestRow
            {
                Id = r.Id,
                RequestCode = OvertimeRequestCode.Format(r.Id),
                StartAt = start.ToString("yyyy-MM-dd'T'HH:mm", Inv),
                EndAt = end.ToString("yyyy-MM-dd'T'HH:mm", Inv),
                DateText = r.StartDate.ToString("MMM d, yyyy", Inv),
                IntervalText = interval,
                DurationText = $"{hours.ToString("0.0", Inv)} hrs / {minutes} mins",
                Reason = r.Reason,
                Status = r.Status,
                SubmittedOn = r.SubmittedAt.ToString("MMM d, yyyy", Inv),
                ReviewedBy = r.ReviewedBy,
                ReviewedOn = r.ReviewedAt?.ToString("MMM d, yyyy", Inv),
                ManagerRemarks = r.ManagerRemarks
            };
        }
    }

    /// <summary>"#OT-006" &lt;-&gt; 6</summary>
    public static class OvertimeRequestCode
    {
        private const string Prefix = "#OT-";

        public static string Format(int id) => Prefix + id.ToString("D3");

        public static bool TryParse(string? code, out int id)
        {
            id = 0;
            if (string.IsNullOrWhiteSpace(code)) return false;

            var text = code.Trim();
            if (text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                text = text.Substring(Prefix.Length);

            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
        }
    }
}
