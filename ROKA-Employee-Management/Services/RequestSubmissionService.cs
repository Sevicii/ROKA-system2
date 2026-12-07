using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Models.Entities;

namespace ROKA_Employee_Management.Services;

public class RequestSubmissionService(ApplicationDbContext db)
{
    public async Task<ChangeResult> SubmitAsync(int employeeId, string type, NewRequestInput input)
    {
        if (!new[] { RequestTypes.Leave, RequestTypes.Overtime, RequestTypes.Undertime }.Contains(type))
            return ChangeResult.Invalid("Choose a valid request type.");
        var reason = input.Reason?.Trim() ?? "";
        if (reason.Length == 0 || reason.Length > 1000) return ChangeResult.Invalid("Enter a reason of 1 to 1000 characters.");
        if (input.Start == null || input.End == null) return ChangeResult.Invalid("Enter both start and end dates.");
        var start = input.Start.Value;
        var end = input.End.Value;
        if (start.Year < 2000 || end.Year > 2999 || end < start) return ChangeResult.Invalid("Enter a valid date range between 2000 and 2999.");
        if (type != RequestTypes.Leave && (end <= start || start.Second != 0 || end.Second != 0))
            return ChangeResult.Invalid("End time must be after start time. Use whole minutes.");
        if (type == RequestTypes.Leave && (input.LeaveTypeId == null ||
            !await db.LeaveTypes.AnyAsync(t => t.LeaveTypeId == input.LeaveTypeId && t.IsActive)))
            return ChangeResult.Invalid("Choose an active leave type.");

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync();
            try
            {
                var employee = await db.Employees.Include(e => e.Department).Include(e => e.UserAccount)
                    .SingleAsync(e => e.EmployeeId == employeeId);
                if (employee.EmploymentStatus != RecordStatus.Active || employee.UserAccount?.AccountStatus != RecordStatus.Active)
                    return ChangeResult.Invalid("Your employee record and account must be active.");
                int? reviewer = null;
                if (employee.AccessRole == AccessRole.Employee)
                {
                    foreach (var candidate in new[] { employee.ManagerId, employee.Department.FallbackManagerId })
                        if (candidate.HasValue && candidate != employeeId && await db.Employees.AnyAsync(e =>
                            e.EmployeeId == candidate && e.AccessRole == AccessRole.Manager && e.ReviewAvailable &&
                            e.EmploymentStatus == RecordStatus.Active && e.UserAccount != null && e.UserAccount.AccountStatus == RecordStatus.Active))
                        { reviewer = candidate; break; }
                }
                var keys = new List<string>();
                if (type == RequestTypes.Leave)
                {
                    int? previous = null;
                    foreach (var segment in LeaveDays.SplitByYear(DateOnly.FromDateTime(start), DateOnly.FromDateTime(end)))
                    {
                        if (!await db.EmployeeLeaveBalances.AnyAsync(b => b.EmployeeId == employeeId &&
                            b.LeaveTypeId == input.LeaveTypeId && b.BalanceYear == segment.BalanceYear))
                            return ChangeResult.Invalid($"No leave balance is configured for {segment.BalanceYear}. Contact HR.");
                        var request = new LeaveRequest
                        {
                            EmployeeId = employeeId, LeaveTypeId = input.LeaveTypeId!.Value, BalanceYear = segment.BalanceYear,
                            StartDate = segment.StartDate, EndDate = segment.EndDate, Reason = reason,
                            AssignedReviewerId = reviewer, ContinuesLeaveRequestId = previous
                        };
                        db.LeaveRequests.Add(request);
                        await db.SaveChangesAsync();
                        previous = request.LeaveRequestId;
                        keys.Add(RequestKeys.Format(type, request.LeaveRequestId));
                    }
                }
                else
                {
                    TimeRangeRequest request = type == RequestTypes.Overtime ? new OvertimeRequest() : new UndertimeRequest();
                    request.EmployeeId = employeeId; request.StartAt = start; request.EndAt = end;
                    request.Reason = reason; request.AssignedReviewerId = reviewer;
                    db.Add(request);
                    await db.SaveChangesAsync();
                    keys.Add(RequestKeys.Format(type, request is OvertimeRequest ot ? ot.OvertimeRequestId : ((UndertimeRequest)request).UndertimeRequestId));
                }
                foreach (var key in keys) db.AuditEvents.Add(new AuditEvent
                { ActorEmployeeId = employeeId, EventType = "RequestSubmitted", EntityType = type + "Request", EntityId = key });
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                return ChangeResult.Success($"Submitted {string.Join(", ", keys)} for review.");
            }
            catch (DbUpdateException ex) when (DatabaseRuleErrors.TryGetMessage(ex, out _))
            {
                DatabaseRuleErrors.TryGetMessage(ex, out var message);
                return ChangeResult.Invalid(message);
            }
        });
    }
}
