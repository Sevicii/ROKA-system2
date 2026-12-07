using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Models.Entities;

namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// DEVELOPMENT ONLY: fills an empty database with one employee and some requests so the
    /// dashboard has something to calculate. Program.cs only calls this in Development,
    /// and it does nothing once an employee exists. Delete this file when you have real data.
    /// </summary>
    public static class DbSeeder
    {
        public static async Task SeedAsync(AppDbContext db)
        {
            await BackfillOvertimeTimesAsync(db);

            if (await db.Employees.AnyAsync()) return;

            var alex = new Employee { FullName = "Alex Morgan", Email = "alex.morgan@gmail.com", DailyRate = 800 };
            db.Employees.Add(alex);
            await db.SaveChangesAsync();

            // LeaveType ids come from AppDbContext: 1 = Vacation, 2 = Sick, 3 = Emergency
            const int Vacation = 1, Sick = 2, Emergency = 3;
            const string Mgr = "Manager";

            static DateOnly D(int month, int day) => new(2026, month, day);
            static DateTime T(int month, int day) => new(2026, month, day, 9, 0, 0);

            EmployeeRequest Leave(int type, DateOnly start, DateOnly end, decimal days, string reason,
                                  DateTime submitted, RequestStatus status, DateTime? reviewed = null) => new()
                                  {
                                      EmployeeId = alex.Id,
                                      Type = RequestType.Leave,
                                      LeaveTypeId = type,
                                      StartDate = start,
                                      EndDate = end,
                                      Days = days,
                                      Reason = reason,
                                      SubmittedAt = submitted,
                                      Status = status,
                                      ReviewedBy = reviewed.HasValue ? Mgr : null,
                                      ReviewedAt = reviewed
                                  };

            EmployeeRequest Hours(RequestType kind, DateOnly date, decimal hours, string reason,
                                  DateTime submitted, RequestStatus status, DateTime? reviewed = null,
                                  string? remarks = null) => new()
                                  {
                                      EmployeeId = alex.Id,
                                      Type = kind,
                                      StartDate = date,
                                      EndDate = date,
                                      Hours = hours,
                                      Reason = reason,
                                      SubmittedAt = submitted,
                                      Status = status,
                                      ReviewedBy = reviewed.HasValue ? Mgr : null,
                                      ReviewedAt = reviewed,
                                      ManagerRemarks = remarks
                                  };

            // Added oldest -> newest, so the newest request gets the highest #REQ number.
            db.EmployeeRequests.AddRange(
                Leave(Vacation, D(4, 14), D(4, 16), 3, "Family trip", T(4, 1), RequestStatus.Approved, T(4, 3)),
                Leave(Emergency, D(4, 2), D(4, 2), 1, "Family emergency", T(4, 2), RequestStatus.Approved, T(4, 2)),
                Leave(Sick, D(4, 8), D(4, 8), 1, "Fever", T(4, 8), RequestStatus.Approved, T(4, 8)),

                Hours(RequestType.Overtime, D(4, 21), 8.5m, "System migration", T(4, 21), RequestStatus.Approved, T(4, 22)),
                Hours(RequestType.Overtime, D(4, 28), 10m, "Month-end closing", T(4, 28), RequestStatus.Approved, T(4, 29)),

                Hours(RequestType.Overtime, D(5, 5), 3m, "Server maintenance", T(5, 5), RequestStatus.Pending),
                Hours(RequestType.Overtime, D(5, 5), 2m, "Client call", T(5, 5), RequestStatus.Pending),
                Hours(RequestType.Overtime, D(5, 6), 1.5m, "Report deadline", T(5, 6), RequestStatus.Pending),
                Hours(RequestType.Overtime, D(5, 7), 2m, "Inventory count", T(5, 7), RequestStatus.Pending),

                Hours(RequestType.Undertime, D(5, 9), 1m, "Personal errand", T(5, 8), RequestStatus.Approved, T(5, 8)),
                Leave(Vacation, D(5, 20), D(5, 21), 2, "Planned vacation", T(5, 12), RequestStatus.Approved, T(5, 14)),
                Hours(RequestType.Undertime, D(5, 13), 2m, "Family appointment", T(5, 12), RequestStatus.Approved, T(5, 12)),
                Hours(RequestType.Undertime, D(5, 16), 2m, "Medical checkup", T(5, 15), RequestStatus.Rejected, T(5, 15),
                      "Please file undertime requests at least a day ahead."),
                Hours(RequestType.Overtime, D(5, 19), 2.5m, "Client deployment support", T(5, 19), RequestStatus.Pending)
            );

            await db.SaveChangesAsync();
            await BackfillOvertimeTimesAsync(db);
        }

        /// <summary>
        /// Overtime requests need a start and end time. Rows made before those columns existed
        /// (and the sample rows above) get an 18:00 start and end = start + their hours.
        /// </summary>
        private static async Task BackfillOvertimeTimesAsync(AppDbContext db)
        {
            var untimed = await db.EmployeeRequests
                .Where(r => r.Type == RequestType.Overtime && r.StartTime == null)
                .ToListAsync();
            if (untimed.Count == 0) return;

            foreach (var r in untimed)
            {
                var start = r.StartDate.ToDateTime(new TimeOnly(18, 0));
                var end = start.AddMinutes((double)((r.Hours ?? 0) * 60));

                r.StartTime = TimeOnly.FromDateTime(start);
                r.EndDate = DateOnly.FromDateTime(end);
                r.EndTime = TimeOnly.FromDateTime(end);
            }

            await db.SaveChangesAsync();
        }
    }
}
