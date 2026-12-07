using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Models.Entities;
using ROKA_Employee_Management.Services;

// Run from the repository root. Uses the local development connection, never prints it.
Directory.SetCurrentDirectory(Path.GetFullPath("ROKA-Employee-Management"));
var factory = new ApplicationDbContextFactory();
await using var db = factory.CreateDbContext([]);
if (db.Database.GetDbConnection().Database != "roka_employee_management_ef")
    throw new InvalidOperationException("Smoke tests require the dedicated roka_employee_management_ef database.");

Check(!(await db.Database.GetPendingMigrationsAsync()).Any(), "Both migrations are applied");
Check(!db.Database.HasPendingModelChanges(), "Migration snapshot matches the C# model");
await DbSeeder.SeedAsync(db.Database.GetConnectionString()!);
Check(await db.Employees.CountAsync() >= 4, "EF inserts related demo employees and accounts");
Check(await db.RequestOverviews.CountAsync() >= 4, "Request overview view is readable");
var balances = await db.EmployeeLeaveBalanceViews.ToListAsync();
Check(balances.Count >= 3 && balances.All(b => b.ApprovedDays == b.ApprovedDaysCheck),
    "Trigger-maintained approved totals match requests");
var approved = await db.LeaveRequests.AsNoTracking().FirstAsync(r => r.Status == RequestStatus.Approved);
Check(approved.RequestedDays == approved.EndDate.DayNumber - approved.StartDate.DayNumber + 1
    && approved.LeaveAllowance == approved.RequestedDays * approved.WagePerDayApplied,
    "Generated days, wage snapshot and allowance are read correctly");
var pending = await db.LeaveRequests.AsNoTracking().FirstAsync(r => r.Status == RequestStatus.Pending);

// Create / read / update / delete an ordinary table using the same DbSet pattern as the lab.
await using (var transaction = await db.Database.BeginTransactionAsync())
{
    var department = new Department { DepartmentName = "Smoke " + Guid.NewGuid().ToString("N") };
    db.Departments.Add(department);
    await db.SaveChangesAsync();
    var id = department.DepartmentId;
    db.ChangeTracker.Clear();
    department = (await db.Departments.FindAsync(id))!;
    Check(department != null, "Create persists and FindAsync retrieves by PK");
    department!.Description = "Saved through EF";
    await db.SaveChangesAsync();
    db.ChangeTracker.Clear();
    department = (await db.Departments.FindAsync(id))!;
    Check(department.Description == "Saved through EF", "Update persists after clearing tracked objects");
    db.Departments.Remove(department);
    await db.SaveChangesAsync();
    Check(!await db.Departments.AnyAsync(d => d.DepartmentId == id), "Delete persists");
    await transaction.RollbackAsync();
}
db.ChangeTracker.Clear();

await using (var transaction = await db.Database.BeginTransactionAsync())
{
    var service = new MyRequestService(db);
    var result = await service.EditAsync(pending.EmployeeId, new RequestEditInput
    {
        RequestId = RequestKeys.Format(RequestTypes.Leave, pending.LeaveRequestId),
        LeaveTypeId = pending.LeaveTypeId,
        StartDate = pending.StartDate.ToString("yyyy-MM-dd"),
        EndDate = pending.EndDate.ToString("yyyy-MM-dd"),
        Reason = "Integration smoke edit"
    });
    Check(result.Outcome == ChangeOutcome.Success, "Pending request service accepts an owner edit");
    db.ChangeTracker.Clear();
    Check((await db.LeaveRequests.FindAsync(pending.LeaveRequestId))!.Reason == "Integration smoke edit",
        "Request edit reaches MySQL");
    Check(await db.AuditEvents.AnyAsync(a => a.EventType == "RequestEdited"
        && a.EntityId == pending.LeaveRequestId.ToString()), "Request edit writes an audit event");
    await transaction.RollbackAsync();
}
db.ChangeTracker.Clear();
Check((await db.LeaveRequests.AsNoTracking().SingleAsync(r => r.LeaveRequestId == pending.LeaveRequestId)).Reason
    == pending.Reason, "Test transaction leaves original request unchanged");

await RejectAsync("FK rejects an employee with a nonexistent department", async context =>
{
    var employee = await context.Employees.FirstAsync(e => e.EmployeeId == pending.EmployeeId);
    employee.DepartmentId = int.MaxValue;
}, 1452);
await RejectAsync("Unique FK prevents a second login for one employee", context =>
{
    context.UserAccounts.Add(new UserAccount
    {
        EmployeeId = pending.EmployeeId, LoginEmail = "smoke@roka.local", PasswordHash = "test-only-hash"
    });
    return Task.CompletedTask;
}, 1062);
await RejectAsync("Finalized requests cannot be edited", async context =>
{
    var request = await context.LeaveRequests.FindAsync(approved.LeaveRequestId);
    request!.Reason = "Must be rejected";
}, 1644);
await RejectAsync("Leave credits cannot fall below approved days", async context =>
{
    var balance = await context.EmployeeLeaveBalances.FindAsync(approved.EmployeeId, approved.LeaveTypeId, approved.BalanceYear);
    balance!.EntitlementDays = 0;
    balance.CarryoverDays = 0;
    balance.AdjustmentDays = 0;
}, 1644, 3819);

await using (var connection = new MySqlConnection(db.Database.GetConnectionString()))
{
    await connection.OpenAsync();
    foreach (var item in new[] {
        ("Base tables (including EF history)", "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE() AND table_type='BASE TABLE'", 10),
        ("Foreign keys", "SELECT COUNT(*) FROM information_schema.table_constraints WHERE constraint_schema=DATABASE() AND constraint_type='FOREIGN KEY'", 20),
        ("Triggers", "SELECT COUNT(*) FROM information_schema.triggers WHERE trigger_schema=DATABASE()", 17),
        ("Procedures", "SELECT COUNT(*) FROM information_schema.routines WHERE routine_schema=DATABASE() AND routine_type='PROCEDURE'", 5),
        ("Views", "SELECT COUNT(*) FROM information_schema.views WHERE table_schema=DATABASE()", 4) })
    {
        await using var command = new MySqlCommand(item.Item2, connection);
        Check(Convert.ToInt32(await command.ExecuteScalarAsync()) == item.Item3, $"{item.Item1}: {item.Item3}");
    }
}
Console.WriteLine("PASS: Database integration smoke checks completed.");

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + message);
    Console.WriteLine("PASS: " + message);
}

async Task RejectAsync(string label, Func<ApplicationDbContext, Task> change, params int[] expectedNumbers)
{
    await using var context = factory.CreateDbContext([]);
    await using var transaction = await context.Database.BeginTransactionAsync();
    try
    {
        await change(context);
        await context.SaveChangesAsync();
        throw new InvalidOperationException("FAIL: " + label);
    }
    catch (DbUpdateException exception) when (exception.InnerException is MySqlException mysql
        && expectedNumbers.Contains(mysql.Number))
    {
        Console.WriteLine("PASS: " + label);
    }
    finally
    {
        await transaction.RollbackAsync();
    }
}
