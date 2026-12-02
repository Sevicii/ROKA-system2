using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Models.Entities;

namespace ROKA_Employee_Management.Services
{
    public static class LeaveCalculator
    {
        /// <summary>
        /// Calendar days, both ends included (May 20 to May 21 = 2 days).
        /// If you later want to skip weekends / holidays, change it here AND in
        /// wwwroot/js/leave-requests.js (function countDays) so the preview matches the server.
        /// </summary>
        public static int CountDays(DateOnly start, DateOnly end) => end.DayNumber - start.DayNumber + 1;
    }

    public class LeaveRequestService : ILeaveRequestService
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly string[] AllowedExtensions = { ".pdf", ".jpg", ".jpeg", ".png" };
        private const long MaxAttachmentBytes = 5 * 1024 * 1024;
        private const string AlreadyReviewed = "This request was already reviewed by your manager.";

        private readonly AppDbContext _db;
        private readonly IWebHostEnvironment _env;

        public LeaveRequestService(AppDbContext db, IWebHostEnvironment env)
        {
            _db = db;
            _env = env;
        }

        // Attachments live OUTSIDE wwwroot, so nobody can open them by guessing a URL.
        private string AttachmentFolder => Path.Combine(_env.ContentRootPath, "App_Data", "leave-attachments");

        // ------------------------------------------------------------------
        // Page
        // ------------------------------------------------------------------
        public async Task<LeaveRequestsPageViewModel?> GetPageAsync(int employeeId, int year)
        {
            var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId);
            if (employee == null) return null;

            var from = new DateOnly(year, 1, 1);
            var to = new DateOnly(year, 12, 31);

            var rows = await _db.EmployeeRequests.AsNoTracking()
                .Include(r => r.LeaveType)
                .Where(r => r.EmployeeId == employeeId && r.Type == RequestType.Leave
                            && r.StartDate >= from && r.StartDate <= to)
                .OrderByDescending(r => r.SubmittedAt)
                .ThenByDescending(r => r.Id)
                .ToListAsync();

            var types = await _db.LeaveTypes.AsNoTracking().OrderBy(t => t.Id).ToListAsync();

            // Available = Total - days of Approved requests - days of Pending requests
            var balances = types.Select(t =>
            {
                var held = rows.Where(r => r.LeaveTypeId == t.Id && r.Status != RequestStatus.Rejected)
                               .Sum(r => r.Days ?? 0);
                return new LeaveBalanceCard
                {
                    Id = t.Id,
                    Name = t.Name,
                    Total = (double)t.AnnualDays,
                    Available = (double)Math.Max(0, t.AnnualDays - held),
                    Note = (t.PolicyNote ?? string.Empty).Replace("{year}", year.ToString(Inv))
                };
            }).ToList();

            var weekAgo = DateTime.Now.AddDays(-7);
            var hasNotifications = await _db.EmployeeRequests.AnyAsync(r =>
                r.EmployeeId == employeeId && r.Status != RequestStatus.Pending && r.ReviewedAt >= weekAgo);

            return new LeaveRequestsPageViewModel
            {
                EmployeeName = employee.FullName,
                EmployeeEmail = employee.Email,
                HasNotifications = hasNotifications,
                DailyRate = employee.DailyRate,
                DailyRateText = Peso(employee.DailyRate),
                Balances = balances,
                Requests = rows.Select(r => ToRow(r, employee.DailyRate)).ToList()
            };
        }

        // ------------------------------------------------------------------
        // Create
        // ------------------------------------------------------------------
        public async Task<LeaveResult> CreateAsync(int employeeId, LeaveRequestForm form)
        {
            var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId);
            if (employee == null) return new LeaveResult(LeaveOutcome.NotFound, "Employee not found.");

            var (errors, data) = await ValidateAsync(employee, form, excludeId: null);
            if (errors.Count > 0 || data == null)
                return new LeaveResult(LeaveOutcome.Invalid, "Please fix the highlighted fields.", errors);

            string? fileName = null, storedName = null;
            if (form.Attachment is { Length: > 0 })
                (fileName, storedName) = await SaveAttachmentAsync(form.Attachment);

            var entity = new EmployeeRequest
            {
                EmployeeId = employee.Id,
                Type = RequestType.Leave,
                LeaveTypeId = data.LeaveTypeId,
                StartDate = data.Start,
                EndDate = data.End,
                Days = data.Days,
                Allowance = data.Allowance,
                Reason = data.Reason,
                AttachmentFileName = fileName,
                AttachmentStoredName = storedName,
                Status = RequestStatus.Pending,
                SubmittedAt = DateTime.Now
            };

            _db.EmployeeRequests.Add(entity);
            await _db.SaveChangesAsync();

            return new LeaveResult(LeaveOutcome.Ok, $"Leave request {LeaveRequestCode.Format(entity.Id)} submitted.");
        }

        // ------------------------------------------------------------------
        // Update (only while Pending)
        // ------------------------------------------------------------------
        public async Task<LeaveResult> UpdateAsync(int employeeId, LeaveRequestForm form)
        {
            if (!LeaveRequestCode.TryParse(form.RequestId, out var id))
                return new LeaveResult(LeaveOutcome.Invalid, "Request ID is missing.");

            var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId);
            if (employee == null) return new LeaveResult(LeaveOutcome.NotFound, "Employee not found.");

            var existing = await _db.EmployeeRequests.AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == id && r.EmployeeId == employeeId && r.Type == RequestType.Leave);
            if (existing == null) return new LeaveResult(LeaveOutcome.NotFound, "Request not found.");
            if (existing.Status != RequestStatus.Pending) return new LeaveResult(LeaveOutcome.Conflict, AlreadyReviewed);

            var (errors, data) = await ValidateAsync(employee, form, excludeId: id);
            if (errors.Count > 0 || data == null)
                return new LeaveResult(LeaveOutcome.Invalid, "Please fix the highlighted fields.", errors);

            var fileName = existing.AttachmentFileName;
            var storedName = existing.AttachmentStoredName;
            string? newStored = null;

            if (form.Attachment is { Length: > 0 })
            {
                (fileName, newStored) = await SaveAttachmentAsync(form.Attachment);
                storedName = newStored;
            }

            // The "Status == Pending" condition is part of the UPDATE itself, so a manager
            // approving at the same moment can never be overwritten.
            var updated = await _db.EmployeeRequests
                .Where(r => r.Id == id && r.EmployeeId == employeeId && r.Status == RequestStatus.Pending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.LeaveTypeId, (int?)data.LeaveTypeId)
                    .SetProperty(r => r.StartDate, data.Start)
                    .SetProperty(r => r.EndDate, data.End)
                    .SetProperty(r => r.Days, (decimal?)data.Days)
                    .SetProperty(r => r.Allowance, (decimal?)data.Allowance)
                    .SetProperty(r => r.Reason, data.Reason)
                    .SetProperty(r => r.AttachmentFileName, fileName)
                    .SetProperty(r => r.AttachmentStoredName, storedName));

            if (updated == 0)
            {
                if (newStored != null) DeleteFile(newStored);   // don't leave an orphan file
                return new LeaveResult(LeaveOutcome.Conflict, AlreadyReviewed);
            }

            // The old attachment was replaced.
            if (newStored != null && existing.AttachmentStoredName != null)
                DeleteFile(existing.AttachmentStoredName);

            return new LeaveResult(LeaveOutcome.Ok, $"Leave request {LeaveRequestCode.Format(id)} updated.");
        }

        // ------------------------------------------------------------------
        // Delete (only while Pending)
        // ------------------------------------------------------------------
        public async Task<LeaveResult> DeleteAsync(int employeeId, string requestCode)
        {
            if (!LeaveRequestCode.TryParse(requestCode, out var id))
                return new LeaveResult(LeaveOutcome.Invalid, "Request ID is missing.");

            var stored = await _db.EmployeeRequests.AsNoTracking()
                .Where(r => r.Id == id && r.EmployeeId == employeeId)
                .Select(r => r.AttachmentStoredName)
                .FirstOrDefaultAsync();

            var deleted = await _db.EmployeeRequests
                .Where(r => r.Id == id && r.EmployeeId == employeeId && r.Status == RequestStatus.Pending)
                .ExecuteDeleteAsync();

            if (deleted > 0)
            {
                if (stored != null) DeleteFile(stored);
                return new LeaveResult(LeaveOutcome.Ok, $"Request {LeaveRequestCode.Format(id)} deleted.");
            }

            var exists = await _db.EmployeeRequests.AnyAsync(r => r.Id == id && r.EmployeeId == employeeId);
            return exists
                ? new LeaveResult(LeaveOutcome.Conflict, AlreadyReviewed)
                : new LeaveResult(LeaveOutcome.NotFound, "Request not found.");
        }

        // ------------------------------------------------------------------
        // Attachment download (owner only)
        // ------------------------------------------------------------------
        public async Task<AttachmentFile?> GetAttachmentAsync(int employeeId, int id)
        {
            var row = await _db.EmployeeRequests.AsNoTracking()
                .Where(r => r.Id == id && r.EmployeeId == employeeId && r.AttachmentStoredName != null)
                .Select(r => new { r.AttachmentFileName, r.AttachmentStoredName })
                .FirstOrDefaultAsync();
            if (row == null) return null;

            var path = Path.Combine(AttachmentFolder, Path.GetFileName(row.AttachmentStoredName!));
            if (!File.Exists(path)) return null;

            var contentType = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".pdf" => "application/pdf",
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                _ => "application/octet-stream"
            };

            return new AttachmentFile(path, row.AttachmentFileName ?? "attachment", contentType);
        }

        // ------------------------------------------------------------------
        // Validation - the same rules the page checks in the browser,
        // checked again here because the browser can't be trusted.
        // ------------------------------------------------------------------
        private record Validated(int LeaveTypeId, DateOnly Start, DateOnly End, decimal Days, decimal Allowance, string Reason);

        private async Task<(Dictionary<string, string> Errors, Validated? Data)> ValidateAsync(
            Employee employee, LeaveRequestForm form, int? excludeId)
        {
            var errors = new Dictionary<string, string>();

            var reason = (form.Reason ?? string.Empty).Trim();
            if (reason.Length == 0) errors["reason"] = "Reason is required.";
            else if (reason.Length > 250) errors["reason"] = "Reason must be 250 characters or fewer.";

            var type = await _db.LeaveTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == form.LeaveTypeId);
            if (type == null) errors["leaveTypeId"] = "Select a leave type.";

            var today = DateOnly.FromDateTime(DateTime.Today);
            if (form.StartDate == null) errors["startDate"] = "Start date is required.";
            else if (form.StartDate < today) errors["startDate"] = "Start date can't be in the past.";

            if (form.EndDate == null) errors["endDate"] = "End date is required.";
            else if (form.StartDate != null && form.EndDate < form.StartDate)
                errors["endDate"] = "End date can't be before the start date.";
            else if (form.StartDate != null && form.EndDate.Value.Year != form.StartDate.Value.Year)
                errors["endDate"] = "Leave must start and end in the same year.";

            if (form.Attachment is { Length: > 0 } file)
            {
                var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
                if (!AllowedExtensions.Contains(ext)) errors["attachment"] = "Attach a PDF, JPG or PNG file.";
                else if (file.Length > MaxAttachmentBytes) errors["attachment"] = "The file must be 5 MB or smaller.";
            }

            if (errors.Count > 0 || type == null) return (errors, null);

            var start = form.StartDate!.Value;
            var end = form.EndDate!.Value;
            var days = LeaveCalculator.CountDays(start, end);

            // No two leave requests (pending or approved) may cover the same day.
            var overlaps = await _db.EmployeeRequests.AnyAsync(r =>
                r.EmployeeId == employee.Id && r.Type == RequestType.Leave
                && r.Status != RequestStatus.Rejected
                && (excludeId == null || r.Id != excludeId)
                && r.StartDate <= end && r.EndDate >= start);
            if (overlaps)
            {
                errors["startDate"] = "You already have a leave request on some of these dates.";
                return (errors, null);
            }

            // Enough days left? (Approved + Pending days of this type count as taken.)
            var yearFrom = new DateOnly(start.Year, 1, 1);
            var yearTo = new DateOnly(start.Year, 12, 31);
            var held = (await _db.EmployeeRequests
                .Where(r => r.EmployeeId == employee.Id && r.Type == RequestType.Leave
                            && r.LeaveTypeId == type.Id && r.Status != RequestStatus.Rejected
                            && (excludeId == null || r.Id != excludeId)
                            && r.StartDate >= yearFrom && r.StartDate <= yearTo)
                .SumAsync(r => r.Days)) ?? 0m;
            var available = Math.Max(0, type.AnnualDays - held);

            if (days > available)
            {
                errors["endDate"] = available == 0
                    ? $"You have no {type.Name} days left."
                    : $"You only have {Num(available)} {(available == 1 ? "day" : "days")} of {type.Name} left.";
                return (errors, null);
            }

            return (errors, new Validated(type.Id, start, end, days, days * employee.DailyRate, reason));
        }

        // ------------------------------------------------------------------
        // Files
        // ------------------------------------------------------------------
        private async Task<(string FileName, string StoredName)> SaveAttachmentAsync(IFormFile file)
        {
            Directory.CreateDirectory(AttachmentFolder);

            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            var stored = Guid.NewGuid().ToString("N") + ext;

            await using (var stream = File.Create(Path.Combine(AttachmentFolder, stored)))
                await file.CopyToAsync(stream);

            var shownName = Path.GetFileName(file.FileName);
            if (shownName.Length > 150) shownName = shownName[^150..];

            return (shownName, stored);
        }

        private void DeleteFile(string storedName)
        {
            try
            {
                var path = Path.Combine(AttachmentFolder, Path.GetFileName(storedName));
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException) { /* a leftover file is harmless - never fail the request over it */ }
        }

        // ------------------------------------------------------------------
        // Formatting
        // ------------------------------------------------------------------
        private static LeaveRequestRow ToRow(EmployeeRequest r, decimal dailyRate)
        {
            var days = r.Days ?? 0;
            return new LeaveRequestRow
            {
                Id = r.Id,
                RequestCode = LeaveRequestCode.Format(r.Id),
                LeaveTypeId = r.LeaveTypeId ?? 0,
                LeaveType = r.LeaveType?.Name ?? string.Empty,
                StartDate = r.StartDate.ToString("yyyy-MM-dd", Inv),
                EndDate = r.EndDate.ToString("yyyy-MM-dd", Inv),
                DatesText = DateRange(r.StartDate, r.EndDate),
                Days = (double)days,
                DurationText = $"({Num(days)} {(days == 1 ? "day" : "days")})",
                AllowanceText = Peso(r.Allowance ?? days * dailyRate),
                Reason = r.Reason,
                Status = r.Status,
                SubmittedOn = r.SubmittedAt.ToString("MMM d, yyyy", Inv),
                ReviewedBy = r.ReviewedBy,
                ReviewedOn = r.ReviewedAt?.ToString("MMM d, yyyy", Inv),
                ManagerRemarks = r.ManagerRemarks,
                AttachmentName = r.AttachmentFileName
            };
        }

        private static string DateRange(DateOnly start, DateOnly end)
        {
            if (start == end) return start.ToString("MMM d", Inv);                                   // Apr 12
            if (start.Year == end.Year && start.Month == end.Month)
                return $"{start.ToString("MMM d", Inv)}–{end.Day}";                                   // May 20–21
            return $"{start.ToString("MMM d", Inv)} – {end.ToString("MMM d", Inv)}";                  // Apr 30 – May 2
        }

        private static string Num(decimal value) => value.ToString("0.##", Inv);
        private static string Peso(decimal value) => "₱" + value.ToString("N2", Inv);
    }

    /// <summary>"#REQ-014" &lt;-&gt; 14</summary>
    public static class LeaveRequestCode
    {
        private const string Prefix = "#REQ-";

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
