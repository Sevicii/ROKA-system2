using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Models.Entities;

namespace ROKA_Employee_Management.Services
{
    public interface IDashboardService
    {
        Task<DashboardViewModel?> GetDashboardAsync(int employeeId, int year);
    }

    /// <summary>
    /// Builds the personal dashboard ("My requests"). Editing and deleting a
    /// Pending request is done by <see cref="MyRequestService"/>.
    /// </summary>
    public class DashboardService : IDashboardService
    {
        private readonly ApplicationDbContext _db;

        public DashboardService(ApplicationDbContext db)
        {
            _db = db;
        }

        public async Task<DashboardViewModel?> GetDashboardAsync(int employeeId, int year)
        {
            var employee = await _db.Employees
                .AsNoTracking()
                .Where(e => e.EmployeeId == employeeId)
                .Select(e => new { e.FirstName, e.LastName, e.Email })
                .FirstOrDefaultAsync();

            if (employee == null)
                return null;

            var balances = await _db.EmployeeLeaveBalanceViews
                .AsNoTracking()
                .Where(b => b.EmployeeId == employeeId && b.BalanceYear == year)
                .OrderBy(b => b.LeaveTypeId)
                .ToListAsync();

            // v_request_overview has no wage or allowance columns.
            var yearStart = new DateTime(year, 1, 1);
            var nextYearStart = yearStart.AddYears(1);
            var requests = await _db.RequestOverviews
                .AsNoTracking()
                .Where(r => r.RequesterId == employeeId && r.StartAt >= yearStart && r.StartAt < nextYearStart)
                .OrderByDescending(r => r.SubmittedAt)
                .ToListAsync();

            var reviewerIds = requests.Where(r => r.ReviewedBy.HasValue).Select(r => r.ReviewedBy!.Value).Distinct().ToList();
            // Select only names: other employees' wages must not be loaded for this screen.
            var reviewerNames = (await _db.Employees
                    .AsNoTracking()
                    .Where(e => reviewerIds.Contains(e.EmployeeId))
                    .Select(e => new { e.EmployeeId, e.FirstName, e.LastName })
                    .ToListAsync())
                .ToDictionary(e => e.EmployeeId, e => $"{e.FirstName} {e.LastName}");

            // For the Edit popup. Names are unique, so they map the view's leave_type_name back to an id.
            var leaveTypes = await _db.LeaveTypes
                .AsNoTracking()
                .OrderBy(t => t.LeaveTypeName)
                .Select(t => new { t.LeaveTypeId, t.LeaveTypeName, t.IsActive })
                .ToListAsync();
            var leaveTypeIds = leaveTypes.ToDictionary(t => t.LeaveTypeName, t => t.LeaveTypeId);

            return new DashboardViewModel
            {
                EmployeeName = $"{employee.FirstName} {employee.LastName}",
                EmployeeEmail = employee.Email,
                LeaveBalances = balances.Select(b => new LeaveBalanceItem
                {
                    Name = b.LeaveTypeName,
                    Total = b.TotalCreditDays,
                    Used = b.ApprovedDays,
                    PendingDays = b.PendingDays
                }).ToList(),
                LeaveTypes = leaveTypes
                    .Where(t => t.IsActive)
                    .Select(t => new LeaveTypeOption { Id = t.LeaveTypeId, Name = t.LeaveTypeName })
                    .ToList(),
                Requests = requests.Select(r => new RecentRequestItem
                {
                    RequestId = RequestKeys.Format(r.RequestType, r.RequestId),
                    LeaveTypeId = r.LeaveTypeName != null && leaveTypeIds.TryGetValue(r.LeaveTypeName, out var typeId) ? typeId : null,
                    StartValue = r.RequestType == RequestTypes.Leave
                        ? r.StartAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        : r.StartAt.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture),
                    EndValue = r.RequestType == RequestTypes.Leave
                        ? r.EndAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        : r.EndAt.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture),
                    Type = r.RequestType,
                    DateAndDuration = FormatDateAndDuration(r),
                    Reason = r.Reason,
                    Status = r.Status,
                    LeaveType = r.LeaveTypeName,
                    Days = r.RequestedDays,
                    Hours = r.RequestedMinutes.HasValue ? r.RequestedMinutes.Value / 60.0 : null,
                    SubmittedOn = r.SubmittedAt.ToString("MMM d, yyyy h:mm tt"),
                    ReviewedBy = r.ReviewedBy.HasValue && reviewerNames.TryGetValue(r.ReviewedBy.Value, out var name) ? name : null,
                    ReviewedOn = r.ReviewedAt?.ToString("MMM d, yyyy h:mm tt"),
                    ReviewRemarks = r.ReviewRemarks
                }).ToList()
            };
        }

        private static string FormatDateAndDuration(RequestOverview r)
        {
            if (r.RequestType != RequestTypes.Leave)
            {
                var hours = (r.RequestedMinutes ?? 0) / 60.0;
                return $"{r.StartAt:MMM d, yyyy} · {r.StartAt:h:mm tt} - {r.EndAt:h:mm tt} · {hours:0.##} hrs";
            }

            var days = r.RequestedDays ?? 0;
            var unit = days == 1 ? "day" : "days";
            return r.StartAt.Date == r.EndAt.Date
                ? $"{r.StartAt:MMM d, yyyy} · {days} {unit}"
                : $"{r.StartAt:MMM d} - {r.EndAt:MMM d, yyyy} · {days} {unit}";
        }
    }
}
