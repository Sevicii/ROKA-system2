using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Models.Entities;

namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// DEVELOPMENT ONLY. Adds demo data to an empty database created from
    /// EF Core migrations. Only the first Super Admin uses
    /// controlled setup mode; everything else goes through the normal database
    /// rules, so the demo data is valid by construction.
    ///
    /// Demo accounts get random passwords (sign-in is not implemented yet).
    /// </summary>
    public static class DbSeeder
    {
        public static async Task SeedAsync(string connectionString)
        {
            // Controlled setup mode is a MySQL session variable. MySqlConnector only allows
            // user variables when AllowUserVariables is on, so seeding uses its own
            // connection instead of turning that on for the whole application.
            var builder = new MySqlConnectionStringBuilder(connectionString) { AllowUserVariables = true };
            var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseMySql(builder.ConnectionString, ServerVersion.AutoDetect(builder.ConnectionString)).Options;
            await using var db = new ApplicationDbContext(options);

            if (await db.Employees.AnyAsync())
                return;

            var hasher = new PasswordHasher<UserAccount>();
            string RandomPasswordHash() =>
                hasher.HashPassword(null!, Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)));

            var year = DateTime.Now.Year;
            var now = DateTime.Now;

            // The session variable must stay on one connection, so open it ourselves.
            await db.Database.OpenConnectionAsync();
            await using var transaction = await db.Database.BeginTransactionAsync();
            try
            {
                // 1. Controlled initial setup: the first Super Admin and their account.
                await db.Database.ExecuteSqlRawAsync("SET @roka_controlled_setup = 1");

                var administration = new Department { DepartmentName = "Administration" };
                var superAdmin = new Employee
                {
                    EmployeeNo = "EMP-0001", Department = administration,
                    FirstName = "Sofia", LastName = "Villanueva", Email = "sofia.villanueva@roka.local",
                    JobTitle = "System Administrator", WagePerDay = 1500m, EmploymentType = "Regular",
                    HireDate = new DateOnly(2020, 1, 6), AccessRole = AccessRole.SuperAdmin
                };
                db.Add(superAdmin);
                db.Add(new UserAccount
                {
                    Employee = superAdmin, LoginEmail = superAdmin.Email,
                    PasswordHash = RandomPasswordHash(), AccountStatus = RecordStatus.Active
                });
                await db.SaveChangesAsync();

                await db.Database.ExecuteSqlRawAsync("SET @roka_controlled_setup = NULL");

                // 2. Everything else follows the normal rules.
                var operations = new Department { DepartmentName = "Operations" };
                var admin = new Employee
                {
                    EmployeeNo = "EMP-0002", Department = administration,
                    FirstName = "Ana", LastName = "Reyes", Email = "ana.reyes@roka.local",
                    JobTitle = "HR Administrator", WagePerDay = 1200m, EmploymentType = "Regular",
                    HireDate = new DateOnly(2021, 3, 1), AccessRole = AccessRole.Admin
                };
                var manager = new Employee
                {
                    EmployeeNo = "EMP-0003", Department = operations,
                    FirstName = "Mark", LastName = "Dela Cruz", Email = "mark.delacruz@roka.local",
                    JobTitle = "Operations Manager", WagePerDay = 1100m, EmploymentType = "Regular",
                    HireDate = new DateOnly(2021, 6, 14), AccessRole = AccessRole.Manager
                };
                var employee = new Employee
                {
                    EmployeeNo = "EMP-0004", Department = operations, Manager = manager,
                    FirstName = "Maria", LastName = "Santos", Email = "maria.santos@roka.local",
                    JobTitle = "Operations Associate", WagePerDay = 800m, EmploymentType = "Regular",
                    HireDate = new DateOnly(2023, 2, 1), AccessRole = AccessRole.Employee
                };
                db.AddRange(admin, manager, employee);
                foreach (var person in new[] { admin, manager, employee })
                {
                    db.Add(new UserAccount
                    {
                        Employee = person, LoginEmail = person.Email, PasswordHash = RandomPasswordHash(),
                        AccountStatus = RecordStatus.Active, CreatedByEmployeeId = superAdmin.EmployeeId
                    });
                }

                var vacation = new LeaveType { LeaveTypeName = "Vacation Leave", IsPaid = true, DefaultEntitlementDays = 15 };
                var sick = new LeaveType { LeaveTypeName = "Sick Leave", IsPaid = true, DefaultEntitlementDays = 5 };
                var emergency = new LeaveType { LeaveTypeName = "Emergency Leave", IsPaid = true, DefaultEntitlementDays = 3 };
                db.LeaveTypes.AddRange(vacation, sick, emergency);
                await db.SaveChangesAsync();

                // A balance must exist before a leave request can refer to it.
                foreach (var type in new[] { vacation, sick, emergency })
                {
                    db.EmployeeLeaveBalances.Add(new EmployeeLeaveBalance
                    {
                        EmployeeId = employee.EmployeeId, LeaveTypeId = type.LeaveTypeId,
                        BalanceYear = (short)year, EntitlementDays = type.DefaultEntitlementDays
                    });
                }
                await db.SaveChangesAsync();

                // Requests are saved as Pending and assigned to the direct Manager.
                var familyTrip = NewLeave(employee, vacation, new DateOnly(year, 1, 15), new DateOnly(year, 1, 16), "Family travel", manager);
                var checkup = NewLeave(employee, sick, new DateOnly(year, 3, 3), new DateOnly(year, 3, 3), "Medical check-up", manager);
                var inventory = new OvertimeRequest
                {
                    EmployeeId = employee.EmployeeId, AssignedReviewerId = manager.EmployeeId,
                    StartAt = new DateTime(year, 2, 3, 18, 0, 0), EndAt = new DateTime(year, 2, 3, 21, 0, 0),
                    Reason = "Month-end inventory"
                };
                var appointment = new UndertimeRequest
                {
                    EmployeeId = employee.EmployeeId, AssignedReviewerId = manager.EmployeeId,
                    StartAt = new DateTime(year, 3, 10, 15, 0, 0), EndAt = new DateTime(year, 3, 10, 17, 0, 0),
                    Reason = "Bank appointment"
                };
                db.AddRange(familyTrip, checkup);
                db.Add(inventory);
                db.Add(appointment);
                await db.SaveChangesAsync();

                // The assigned Manager decides two of them.
                foreach (var decided in new object[] { familyTrip, inventory })
                {
                    var entry = db.Entry(decided);
                    entry.Property(nameof(LeaveRequest.Status)).CurrentValue = RequestStatus.Approved;
                    entry.Property(nameof(LeaveRequest.ReviewedBy)).CurrentValue = (int?)manager.EmployeeId;
                    entry.Property(nameof(LeaveRequest.ReviewedAt)).CurrentValue = (DateTime?)now;
                }
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            finally
            {
                await db.Database.ExecuteSqlRawAsync("SET @roka_controlled_setup = NULL");
                await db.Database.CloseConnectionAsync();
            }
        }

        private static LeaveRequest NewLeave(Employee employee, LeaveType type, DateOnly start, DateOnly end, string reason, Employee reviewer) => new()
        {
            EmployeeId = employee.EmployeeId,
            LeaveTypeId = type.LeaveTypeId,
            BalanceYear = (short)start.Year,
            StartDate = start,
            EndDate = end,
            Reason = reason,
            AssignedReviewerId = reviewer.EmployeeId
        };
    }
}
