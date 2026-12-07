using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Models.Entities;

namespace ROKA_Employee_Management.Services;

public class ManagerReviewService(ApplicationDbContext db)
{
    public IQueryable<RequestOverview> ScopedRequests(int managerId) => db.RequestOverviews.Where(r =>
        r.RequesterId != managerId && r.RequesterRole == AccessRole.Employee && r.AssignedReviewerId == managerId &&
        (r.RequesterManagerId == managerId || db.Departments.Any(d =>
            d.DepartmentId == r.RequesterDepartmentId && d.FallbackManagerId == managerId)));

    public async Task<ManagerPageModel?> PageAsync(int managerId, string? type)
    {
        var manager = await db.Employees.AsNoTracking().Include(e => e.UserAccount).SingleOrDefaultAsync(e => e.EmployeeId == managerId);
        if (manager?.AccessRole != AccessRole.Manager || manager.EmploymentStatus != RecordStatus.Active ||
            manager.UserAccount?.AccountStatus != RecordStatus.Active) return null;
        var team = db.Employees.Where(e => e.EmployeeId != managerId && e.AccessRole == AccessRole.Employee &&
            e.EmploymentStatus == RecordStatus.Active && (e.ManagerId == managerId || e.Department.FallbackManagerId == managerId));
        var ids = await team.Select(e => e.EmployeeId).ToListAsync();
        var today = DateTime.Today;
        var tomorrow = today.AddDays(1);
        var month = new DateTime(today.Year, today.Month, 1);
        var nextMonth = month.AddMonths(1);
        var teamRequests = await db.RequestOverviews.AsNoTracking().Where(r => ids.Contains(r.RequesterId)).ToListAsync();
        var onLeave = teamRequests.Where(r => r.RequestType == RequestTypes.Leave && r.Status == RequestStatus.Approved &&
            r.StartAt < tomorrow && r.EndAt >= today).Select(r => r.RequesterId).Distinct().ToHashSet();
        var partial = teamRequests.Where(r => r.RequestType == RequestTypes.Undertime && r.Status == RequestStatus.Approved &&
            r.StartAt < tomorrow && r.EndAt > today && !onLeave.Contains(r.RequesterId)).Select(r => r.RequesterId).Distinct().Count();
        return new ManagerPageModel
        {
            Type = type, CanReview = manager.ReviewAvailable,
            Records = await ScopedRequests(managerId).AsNoTracking().Where(r => type == null || r.RequestType == type)
                .OrderByDescending(r => r.SubmittedAt).ThenByDescending(r => r.RequestId).ToListAsync(),
            TeamSize = ids.Count, OnLeaveToday = onLeave.Count, UndertimeToday = partial,
            OvertimeThisMonth = teamRequests.Where(r => r.RequestType == RequestTypes.Overtime && r.Status == RequestStatus.Approved &&
                r.StartAt >= month && r.StartAt < nextMonth).Sum(r => (r.RequestedMinutes ?? 0) / 60m)
        };
    }

    public async Task<ChangeResult> DecideAsync(int managerId, string key, string decision, string? remarks)
    {
        if (!RequestKeys.TryParse(key, out var type, out var id)) return ChangeResult.NotFound();
        if (decision != "Approved" && decision != "Rejected") return ChangeResult.Invalid("Choose approve or reject.");
        remarks = remarks?.Trim();
        if (decision == "Rejected" && string.IsNullOrWhiteSpace(remarks)) return ChangeResult.Invalid("Enter a nonblank rejection reason to continue.");
        if (remarks?.Length > 1000) return ChangeResult.Invalid("Use 1000 characters or fewer.");
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var manager = await db.Employees.Include(e => e.UserAccount).SingleOrDefaultAsync(e => e.EmployeeId == managerId);
            if (manager?.AccessRole != AccessRole.Manager || !manager.ReviewAvailable || manager.EmploymentStatus != RecordStatus.Active ||
                manager.UserAccount?.AccountStatus != RecordStatus.Active) return ChangeResult.Invalid("You are not currently eligible to review requests.");
            // Lock the request before deciding; the leave trigger subsequently locks its balance.
            object? request = type switch
            {
                RequestTypes.Leave => (await db.LeaveRequests.FromSqlInterpolated($"SELECT * FROM leave_requests WHERE leave_request_id = {id} FOR UPDATE").ToListAsync()).SingleOrDefault(),
                RequestTypes.Overtime => (await db.OvertimeRequests.FromSqlInterpolated($"SELECT * FROM overtime_requests WHERE overtime_request_id = {id} FOR UPDATE").ToListAsync()).SingleOrDefault(),
                _ => (await db.UndertimeRequests.FromSqlInterpolated($"SELECT * FROM undertime_requests WHERE undertime_request_id = {id} FOR UPDATE").ToListAsync()).SingleOrDefault()
            };
            if (request == null || !await ScopedRequests(managerId).AnyAsync(r => r.RequestType == type && r.RequestId == id)) return ChangeResult.NotFound();
            var entry = db.Entry(request);
            if ((RequestStatus)entry.Property("Status").CurrentValue! != RequestStatus.Pending)
                return ChangeResult.Conflict("This request has already been reviewed.");
            entry.Property("Status").CurrentValue = Enum.Parse<RequestStatus>(decision);
            entry.Property("ReviewedBy").CurrentValue = managerId;
            entry.Property("ReviewedAt").CurrentValue = DateTime.Now;
            entry.Property("ReviewRemarks").CurrentValue = remarks;
            db.AuditEvents.Add(new AuditEvent
            { ActorEmployeeId = managerId, EventType = "Request" + decision, EntityType = type + "Request", EntityId = key, Reason = remarks });
            try
            {
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                return ChangeResult.Success($"{key} {decision.ToLowerInvariant()}.");
            }
            catch (DbUpdateException ex) when (DatabaseRuleErrors.TryGetMessage(ex, out _))
            {
                DatabaseRuleErrors.TryGetMessage(ex, out var message);
                return ChangeResult.Invalid(message);
            }
        });
    }
}
