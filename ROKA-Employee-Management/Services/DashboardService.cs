using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Models.Entities;

namespace ROKA_Employee_Management.Services
{
    public interface IDashboardService
    {
        Task<DashboardViewModel?> GetDashboardAsync(int employeeId, int year);
        Task<ServiceResult> DeleteRequestAsync(int employeeId, string requestId);
        Task<ServiceResult> UpdateReasonAsync(int employeeId, string requestId, string reason);
    }

    public enum ServiceOutcome
    {
        Success,
        NotFound,
        Conflict,
        BadRequest
    }

    public sealed class ServiceResult
    {
        public bool Success { get; init; }
        public ServiceOutcome Outcome { get; init; }
        public string Message { get; init; } = string.Empty;
        public string? Value { get; init; }

        public static ServiceResult Ok(string? value = null) => new()
        {
            Success = true,
            Outcome = ServiceOutcome.Success,
            Value = value
        };

        public static ServiceResult NotFound(string message) => new()
        {
            Outcome = ServiceOutcome.NotFound,
            Message = message
        };

        public static ServiceResult Conflict(string message) => new()
        {
            Outcome = ServiceOutcome.Conflict,
            Message = message
        };

        public static ServiceResult BadRequest(string message) => new()
        {
            Outcome = ServiceOutcome.BadRequest,
            Message = message
        };
    }

    public class DashboardService : IDashboardService
    {
        private readonly AppDbContext _db;

        public DashboardService(AppDbContext db)
        {
            _db = db;
        }

        public async Task<DashboardViewModel?> GetDashboardAsync(int employeeId, int year)
        {
            var employee = await _db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == employeeId);

            if (employee == null)
                return null;

            var start = new DateOnly(year, 1, 1);
            var end = new DateOnly(year, 12, 31);

            var requests = await _db.EmployeeRequests
                .AsNoTracking()
                .Include(r => r.LeaveType)
                .Where(r => r.EmployeeId == employeeId && r.StartDate >= start && r.StartDate <= end)
                .OrderByDescending(r => r.SubmittedAt)
                .ToListAsync();

            var leaveTypes = await _db.LeaveTypes
                .AsNoTracking()
                .OrderBy(t => t.Id)
                .ToListAsync();

            var model = new DashboardViewModel
            {
                EmployeeName = employee.FullName,
                EmployeeEmail = employee.Email,
                LeaveAllowances = leaveTypes.Select(t => new LeaveAllowance
                {
                    Name = t.Name,
                    Total = (double)t.AnnualDays
                }).ToList()
            };

            model.Requests = requests.Select(r => new RecentRequestItem
            {
                RequestId = $"#REQ-{r.Id:D3}",
                Type = r.Type switch
                {
                    RequestType.Leave => RequestTypes.Leave,
                    RequestType.Overtime => RequestTypes.Overtime,
                    _ => RequestTypes.Undertime
                },
                DateAndDuration = FormatDateAndDuration(r),
                Reason = r.Reason,
                Status = r.Status,
                LeaveType = r.LeaveType?.Name,
                Days = r.Days.HasValue ? (double)r.Days.Value : null,
                Hours = r.Hours.HasValue ? (double)r.Hours.Value : null,
                SubmittedOn = r.SubmittedAt.ToString("MMM d, yyyy h:mm tt"),
                ReviewedBy = r.ReviewedBy,
                ReviewedOn = r.ReviewedAt?.ToString("MMM d, yyyy h:mm tt"),
                ManagerRemarks = r.ManagerRemarks
            }).ToList();

            return model;
        }

        public async Task<ServiceResult> DeleteRequestAsync(int employeeId, string requestId)
        {
            var request = await FindPendingRequestAsync(employeeId, requestId);
            if (request == null)
                return await PendingRequestResultAsync(employeeId, requestId);

            _db.EmployeeRequests.Remove(request);
            await _db.SaveChangesAsync();
            return ServiceResult.Ok();
        }

        public async Task<ServiceResult> UpdateReasonAsync(int employeeId, string requestId, string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                return ServiceResult.BadRequest("Reason is required.");

            reason = reason.Trim();
            if (reason.Length > 250)
                return ServiceResult.BadRequest("Reason must be 250 characters or fewer.");

            var request = await FindPendingRequestAsync(employeeId, requestId);
            if (request == null)
                return await PendingRequestResultAsync(employeeId, requestId);

            request.Reason = reason;
            await _db.SaveChangesAsync();
            return ServiceResult.Ok(reason);
        }

        private async Task<EmployeeRequest?> FindPendingRequestAsync(int employeeId, string requestId)
        {
            var id = ParseRequestId(requestId);
            if (!id.HasValue)
                return null;

            return await _db.EmployeeRequests
                .FirstOrDefaultAsync(r => r.Id == id.Value && r.EmployeeId == employeeId && r.Status == RequestStatus.Pending);
        }

        private async Task<ServiceResult> PendingRequestResultAsync(int employeeId, string requestId)
        {
            var id = ParseRequestId(requestId);
            if (!id.HasValue)
                return ServiceResult.NotFound("Request not found.");

            var exists = await _db.EmployeeRequests
                .AnyAsync(r => r.Id == id.Value && r.EmployeeId == employeeId);

            return exists
                ? ServiceResult.Conflict("Only pending requests can be changed.")
                : ServiceResult.NotFound("Request not found.");
        }

        private static int? ParseRequestId(string requestId)
        {
            if (string.IsNullOrWhiteSpace(requestId))
                return null;

            var value = requestId.Trim().TrimStart('#');
            return value.StartsWith("REQ-", StringComparison.OrdinalIgnoreCase)
                ? int.TryParse(value.AsSpan(4), out var id) ? id : null
                : int.TryParse(value, out var numericId) ? numericId : null;
        }

        private static string FormatDateAndDuration(EmployeeRequest request)
        {
            if (request.Type == RequestType.Overtime)
                return $"{request.StartDate:MMM d, yyyy} · {(double?)request.Hours:g} hrs";

            if (request.Type == RequestType.Undertime)
                return $"{request.StartDate:MMM d, yyyy} · {(double?)request.Hours:g} hrs";

            if (request.StartDate == request.EndDate)
                return $"{request.StartDate:MMM d, yyyy} · {(double?)request.Days:g} day(s)";

            return $"{request.StartDate:MMM d} - {request.EndDate:MMM d, yyyy} · {(double?)request.Days:g} day(s)";
        }
    }
}
