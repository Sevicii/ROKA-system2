using System.Globalization;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// The rules for the two report pages (Admin "Reports" and Manager "Team Report").
    /// Read only: nothing here changes data.
    ///
    /// R52 Filters        Period = request start date from / to (default: this month), at most 366 days,
    ///                    "to" not before "from". Type is Leave / Overtime / Undertime, status is
    ///                    Pending / Approved / Rejected, department must exist. A value that is not valid
    ///                    is ignored (the default is used) and the page says so.
    /// R53 Admin scope    HR Admin and Super Admin only, record and login Active. An HR Admin sees Employee
    ///                    and Manager requests (the ones HR reviews); a Super Admin sees every request.
    ///                    Totals count Approved requests only; the allowance is the leave allowance of
    ///                    Approved leave (days x wage per day stored when the leave was filed).
    /// R54 Manager scope  A Manager sees only their team: Employees who report to them, plus Employees
    ///                    without a manager in a department where they are the fallback reviewer.
    ///                    Days and hours only: no wage or allowance is read for this report.
    /// R55 Export         The CSV holds the same requests as the page with the same filters, at most
    ///                    <see cref="MaxExportRows"/> rows, cells defused against spreadsheet formulas.
    /// </summary>
    public class ReportsService
    {
        public const int MaxExportRows = 10000;
        public const int MaxRangeDays = 366;
        private static readonly string[] Types = { RequestTypes.Leave, RequestTypes.Overtime, RequestTypes.Undertime };
        private static readonly string[] Statuses = { "Pending", "Approved", "Rejected" };

        private readonly ReportsRepository _reports;
        private readonly AdminRepository _admin;
        private readonly RequestRepository _requests;

        public ReportsService(ReportsRepository reports, AdminRepository admin, RequestRepository requests)
        {
            _reports = reports;
            _admin = admin;
            _requests = requests;
        }

        // =====================================================================
        // Admin report
        // =====================================================================

        /// <summary>Null when the caller is not an Active HR Admin / Super Admin (R53).</summary>
        public async Task<AdminReportViewModel?> BuildAdminPageAsync(int adminId, ReportFilterInput input)
        {
            var role = await ActiveRoleAsync(adminId);
            if (role == null || !Roles.IsAdmin(role)) return null;

            var departments = await _reports.GetDepartmentNamesAsync();
            var (filter, notice) = ParseFilter(input, departments);
            var includeAdmins = Roles.IsSuperAdmin(role);

            var rows = await _reports.GetAdminRowsAsync(filter, includeAdmins);
            var approved = rows.Where(r => r.Status == "Approved").ToList();
            var dashboard = await _admin.GetStatsAsync(adminId);          // only for the notification bell

            var model = new AdminReportViewModel
            {
                Filter = filter,
                FilterNotice = notice,
                Departments = departments,
                IncludesAdmins = includeAdmins,
                Totals = TotalsOf(rows),
                AllowanceTotal = approved.Where(r => r.RequestType == RequestTypes.Leave).Sum(r => r.Allowance),
                ByDepartment = Group(rows, r => r.DepartmentName, label => label),
                ByLeaveType = Group(rows.Where(r => r.RequestType == RequestTypes.Leave), r => r.LeaveTypeName ?? "Leave", label => label),
                ByMonth = Group(rows, r => r.StartAt.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    key => DateTime.ParseExact(key, "yyyy-MM", CultureInfo.InvariantCulture).ToString("MMMM yyyy", CultureInfo.InvariantCulture),
                    sortByKey: true),
                Rows = rows,
                PendingAdminReview = (int)dashboard.PendingAdminReview
            };
            return model;
        }

        public async Task<ReportExport> ExportAdminAsync(int adminId, ReportFilterInput input)
        {
            var role = await ActiveRoleAsync(adminId);
            if (role == null || !Roles.IsAdmin(role))
                return Refused(403, "Only an HR Admin or Super Admin can export this report.");

            var (filter, _) = ParseFilter(input, await _reports.GetDepartmentNamesAsync());
            var rows = await _reports.GetAdminRowsAsync(filter, Roles.IsSuperAdmin(role));

            var c = CultureInfo.InvariantCulture;
            var content = CsvWriter.Build(
                new[] { "Request", "Type", "Leave Type", "Employee No", "Employee", "Role", "Department", "Start", "End",
                        "Days", "Hours", "Status", "Submitted", "Reviewed By", "Leave Allowance" },
                rows.Take(MaxExportRows).Select(r => new[]
                {
                    r.Key, r.RequestType, r.LeaveTypeName ?? string.Empty, r.EmployeeNo, r.EmployeeName, Roles.Label(r.RequesterRole),
                    r.DepartmentName, Stamp(r.StartAt, r.RequestType), Stamp(r.EndAt, r.RequestType),
                    r.RequestType == RequestTypes.Leave ? r.Days.ToString(c) : string.Empty,
                    r.RequestType == RequestTypes.Leave ? string.Empty : r.Hours.ToString("0.##", c),
                    r.Status, r.SubmittedAt.ToString("yyyy-MM-dd HH:mm", c), r.ReviewerName ?? string.Empty,
                    r.RequestType == RequestTypes.Leave ? r.Allowance.ToString("0.00", c) : string.Empty
                }));

            return new ReportExport(true, 200, "OK", FileName("roka-report", filter), content);
        }

        // =====================================================================
        // Manager report (days and hours only)
        // =====================================================================

        /// <summary>Null when the caller is not an Active Manager (R54).</summary>
        public async Task<ManagerReportViewModel?> BuildManagerPageAsync(int managerId, ReportFilterInput input)
        {
            var role = await ActiveRoleAsync(managerId);
            if (role != Roles.Manager) return null;

            input.Department = null;                                       // a team has no department filter
            var (filter, notice) = ParseFilter(input, Array.Empty<string>());
            var rows = await _reports.GetTeamRowsAsync(filter, managerId);
            var year = DateTime.Today.Year;
            var balances = await _reports.GetTeamBalancesAsync(managerId, year);

            var byEmployee = rows.GroupBy(r => r.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());
            var team = balances.Select(b =>
            {
                byEmployee.TryGetValue(b.EmployeeId, out var own);
                own ??= new List<ReportRequestRow>();
                var approved = own.Where(r => r.Status == "Approved").ToList();
                return new ManagerReportEmployee
                {
                    EmployeeId = b.EmployeeId,
                    EmployeeNo = b.EmployeeNo,
                    Name = b.Name,
                    DepartmentName = b.DepartmentName,
                    Requests = own.Count,
                    ApprovedLeaveDays = approved.Where(r => r.RequestType == RequestTypes.Leave).Sum(r => r.Days),
                    PendingLeaveDays = own.Where(r => r.Status == "Pending" && r.RequestType == RequestTypes.Leave).Sum(r => r.Days),
                    OvertimeHours = approved.Where(r => r.RequestType == RequestTypes.Overtime).Sum(r => r.Hours),
                    UndertimeHours = approved.Where(r => r.RequestType == RequestTypes.Undertime).Sum(r => r.Hours),
                    AvailableLeaveDays = b.AvailableDays
                };
            }).ToList();

            var max = team.Count == 0 ? 0 : team.Max(t => t.Requests);
            team.ForEach(t => t.BarPercent = Percent(t.Requests, max));

            return new ManagerReportViewModel
            {
                Filter = filter,
                FilterNotice = notice,
                Totals = TotalsOf(rows),
                Team = team,
                Rows = rows,
                BalanceYear = year
            };
        }

        public async Task<ReportExport> ExportManagerAsync(int managerId, ReportFilterInput input)
        {
            var role = await ActiveRoleAsync(managerId);
            if (role != Roles.Manager)
                return Refused(403, "Only an active Manager can export the team report.");

            input.Department = null;
            var (filter, _) = ParseFilter(input, Array.Empty<string>());
            var rows = await _reports.GetTeamRowsAsync(filter, managerId);

            var c = CultureInfo.InvariantCulture;
            var content = CsvWriter.Build(
                new[] { "Request", "Type", "Leave Type", "Employee No", "Employee", "Department", "Start", "End",
                        "Days", "Hours", "Status", "Submitted", "Reviewed By" },
                rows.Take(MaxExportRows).Select(r => new[]
                {
                    r.Key, r.RequestType, r.LeaveTypeName ?? string.Empty, r.EmployeeNo, r.EmployeeName, r.DepartmentName,
                    Stamp(r.StartAt, r.RequestType), Stamp(r.EndAt, r.RequestType),
                    r.RequestType == RequestTypes.Leave ? r.Days.ToString(c) : string.Empty,
                    r.RequestType == RequestTypes.Leave ? string.Empty : r.Hours.ToString("0.##", c),
                    r.Status, r.SubmittedAt.ToString("yyyy-MM-dd HH:mm", c), r.ReviewerName ?? string.Empty
                }));

            return new ReportExport(true, 200, "OK", FileName("roka-team-report", filter), content);
        }

        // =====================================================================
        // The rules, one small method each
        // =====================================================================

        /// <summary>The caller's role when the employee record and login are both Active, otherwise null.</summary>
        private async Task<string?> ActiveRoleAsync(int employeeId)
        {
            var who = await _requests.GetRequesterAsync(employeeId);
            if (who == null || who.EmploymentStatus != "Active" || who.AccountStatus != "Active") return null;
            return who.AccessRole;
        }

        /// <summary>R52: the filters, with defaults for anything missing or not valid.</summary>
        public static (ReportFilter Filter, string? Notice) ParseFilter(ReportFilterInput input, IReadOnlyCollection<string> departments)
        {
            var today = DateTime.Today;
            var monthStart = new DateTime(today.Year, today.Month, 1);
            var problems = new List<string>();

            var from = ParseDate(input.From) ?? monthStart;
            var to = ParseDate(input.To) ?? monthStart.AddMonths(1).AddDays(-1);
            if (!string.IsNullOrWhiteSpace(input.From) && ParseDate(input.From) == null) problems.Add("start date");
            if (!string.IsNullOrWhiteSpace(input.To) && ParseDate(input.To) == null) problems.Add("end date");

            if (to < from || (to - from).TotalDays >= MaxRangeDays)
            {
                problems.Add(to < from ? "date range (the end was before the start)" : $"date range (more than {MaxRangeDays} days)");
                from = monthStart;
                to = monthStart.AddMonths(1).AddDays(-1);
            }

            var type = Pick(input.Type, Types, "type", problems);
            var status = Pick(input.Status, Statuses, "status", problems);
            var department = Pick(input.Department, departments, "department", problems);

            var filter = new ReportFilter { From = from, To = to, Type = type, Status = status, Department = department };
            var notice = problems.Count == 0 ? null : $"Some filters were not valid and were reset: {string.Join(", ", problems)}.";
            return (filter, notice);
        }

        private static DateTime? ParseDate(string? text) =>
            DateTime.TryParseExact((text ?? string.Empty).Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) && date.Year is >= 2000 and <= 2100
                ? date.Date
                : null;

        /// <summary>The matching allowed value (case ignored), null for "all", or null + a problem for anything else.</summary>
        private static string? Pick(string? value, IEnumerable<string> allowed, string name, List<string> problems)
        {
            var v = (value ?? string.Empty).Trim();
            if (v.Length == 0 || v.Equals("all", StringComparison.OrdinalIgnoreCase)) return null;
            var match = allowed.FirstOrDefault(a => a.Equals(v, StringComparison.OrdinalIgnoreCase));
            if (match == null) problems.Add(name);
            return match;
        }

        private static ReportTotals TotalsOf(IEnumerable<ReportRequestRow> rows)
        {
            var list = rows.ToList();
            var approved = list.Where(r => r.Status == "Approved").ToList();
            return new ReportTotals
            {
                Requests = list.Count,
                Pending = list.Count(r => r.Status == "Pending"),
                Approved = approved.Count,
                Rejected = list.Count(r => r.Status == "Rejected"),
                LeaveDays = approved.Where(r => r.RequestType == RequestTypes.Leave).Sum(r => r.Days),
                OvertimeHours = approved.Where(r => r.RequestType == RequestTypes.Overtime).Sum(r => r.Hours),
                UndertimeHours = approved.Where(r => r.RequestType == RequestTypes.Undertime).Sum(r => r.Hours)
            };
        }

        /// <summary>One table line per key; totals count Approved requests only (R53).</summary>
        private static List<ReportGroup> Group(IEnumerable<AdminReportRow> rows, Func<AdminReportRow, string> keyOf,
                                               Func<string, string> labelOf, bool sortByKey = false)
        {
            var groups = rows.GroupBy(keyOf).Select(g =>
            {
                var approved = g.Where(r => r.Status == "Approved").ToList();
                return (Key: g.Key, Group: new ReportGroup
                {
                    Label = labelOf(g.Key),
                    Requests = g.Count(),
                    Pending = g.Count(r => r.Status == "Pending"),
                    LeaveDays = approved.Where(r => r.RequestType == RequestTypes.Leave).Sum(r => r.Days),
                    Allowance = approved.Where(r => r.RequestType == RequestTypes.Leave).Sum(r => r.Allowance),
                    OvertimeHours = approved.Where(r => r.RequestType == RequestTypes.Overtime).Sum(r => r.Hours),
                    UndertimeHours = approved.Where(r => r.RequestType == RequestTypes.Undertime).Sum(r => r.Hours)
                });
            });

            var list = (sortByKey
                ? groups.OrderBy(x => x.Key, StringComparer.Ordinal)
                : groups.OrderByDescending(x => x.Group.Requests).ThenBy(x => x.Group.Label, StringComparer.OrdinalIgnoreCase))
                .Select(x => x.Group).ToList();

            var max = list.Count == 0 ? 0 : list.Max(g => g.Requests);
            list.ForEach(g => g.BarPercent = Percent(g.Requests, max));
            return list;
        }

        private static int Percent(int value, int max) => max <= 0 ? 0 : (int)Math.Round(100.0 * value / max);

        private static string Stamp(DateTime value, string requestType) =>
            value.ToString(requestType == RequestTypes.Leave ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        private static string FileName(string prefix, ReportFilter filter) =>
            $"{prefix}-{filter.FromText}-to-{filter.ToText}.csv";

        private static ReportExport Refused(int status, string message) =>
            new(false, status, message, string.Empty, Array.Empty<byte>());
    }
}
