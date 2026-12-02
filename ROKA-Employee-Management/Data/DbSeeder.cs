using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Models.Entities;

namespace ROKA_Employee_Management.Data
{
    public static class DbSeeder
    {
        public static async Task SeedAsync(AppDbContext db)
        {
            if (await db.Employees.AnyAsync())
                return;

            var employee = new Employee
            {
                FullName = "Maria Santos",
                Email = "maria.santos@roka.local"
            };

            db.Employees.Add(employee);

            var leaveTypes = new[]
            {
                new LeaveType { Name = "Vacation Leave", AnnualDays = 15 },
                new LeaveType { Name = "Sick Leave", AnnualDays = 5 },
                new LeaveType { Name = "Emergency Leave", AnnualDays = 3 }
            };
            db.LeaveTypes.AddRange(leaveTypes);

            await db.SaveChangesAsync();

            db.EmployeeRequests.AddRange(
                new EmployeeRequest
                {
                    EmployeeId = employee.Id,
                    Type = RequestType.Leave,
                    LeaveTypeId = leaveTypes[0].Id,
                    Days = 2,
                    StartDate = new DateOnly(DateTime.Now.Year, 1, 15),
                    EndDate = new DateOnly(DateTime.Now.Year, 1, 16),
                    Reason = "Family travel",
                    Status = RequestStatus.Pending,
                    SubmittedAt = DateTime.Now.AddDays(-2)
                },
                new EmployeeRequest
                {
                    EmployeeId = employee.Id,
                    Type = RequestType.Overtime,
                    Hours = 3,
                    StartDate = new DateOnly(DateTime.Now.Year, 2, 3),
                    EndDate = new DateOnly(DateTime.Now.Year, 2, 3),
                    Reason = "Month-end inventory",
                    Status = RequestStatus.Approved,
                    ReviewedBy = "Manager",
                    ReviewedAt = DateTime.Now.AddDays(-10),
                    SubmittedAt = DateTime.Now.AddDays(-12)
                });

            await db.SaveChangesAsync();
        }
    }
}
