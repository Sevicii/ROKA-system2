using Dapper;
using MySqlConnector;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// Read-only SQL for the Admin and Manager report pages. The rules (who sees which requests,
    /// valid filters) live in Services/ReportsService.cs.
    ///
    /// Money: only <see cref="GetAdminRowsAsync"/> reads leave_requests.leave_allowance. The Manager
    /// queries never select a wage or allowance column, so a Manager page or CSV cannot show one.
    /// </summary>
    public class ReportsRepository
    {
        private readonly string _connectionString;

        public ReportsRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is missing.");
        }

        // The request columns both reports read (no money).
        private const string RequestColumns = @"
            SELECT r.request_type AS RequestType,
                   r.request_id AS RequestId,
                   r.requester_id AS EmployeeId,
                   e.employee_no AS EmployeeNo,
                   r.requester_name AS EmployeeName,
                   r.requester_role AS RequesterRole,
                   d.department_name AS DepartmentName,
                   r.leave_type_name AS LeaveTypeName,
                   r.start_at AS StartAt,
                   r.end_at AS EndAt,
                   CAST(r.requested_days AS SIGNED) AS RequestedDays,
                   CAST(r.requested_minutes AS SIGNED) AS RequestedMinutes,
                   r.status AS Status,
                   r.submitted_at AS SubmittedAt,
                   r.reviewer_name AS ReviewerName";

        // The filters both reports share. The period is on the request's start date.
        private const string FilterSql = @"
               r.start_at >= @From AND r.start_at < @ToExclusive
               AND (@Department IS NULL OR d.department_name = @Department)
               AND (@Type IS NULL OR r.request_type = @Type)
               AND (@Status IS NULL OR r.status = @Status)";

        private static object Args(ReportFilter filter, object extra)
        {
            var args = new DynamicParameters(extra);
            args.Add("From", filter.From.Date);
            args.Add("ToExclusive", filter.To.Date.AddDays(1));
            args.Add("Department", filter.Department);
            args.Add("Type", filter.Type);
            args.Add("Status", filter.Status);
            return args;
        }

        // =====================================================================
        // Admin report
        // =====================================================================

        /// <summary>
        /// Requests in the period. includeAdmins = false (HR Admin): Employee and Manager requesters only;
        /// true (Super Admin): every requester.
        /// </summary>
        public async Task<List<AdminReportRow>> GetAdminRowsAsync(ReportFilter filter, bool includeAdmins)
        {
            const string sql = RequestColumns + @",
                   CAST(COALESCE(lr.leave_allowance, 0) AS DECIMAL(18,2)) AS Allowance
              FROM v_request_overview r
              JOIN employees e ON e.employee_id = r.requester_id
              JOIN departments d ON d.department_id = e.department_id
              LEFT JOIN leave_requests lr ON r.request_type = 'Leave' AND lr.leave_request_id = r.request_id
             WHERE " + FilterSql + @"
               AND (@IncludeAdmins OR r.requester_role IN ('Employee', 'Manager'))
             ORDER BY r.start_at, r.request_type, r.request_id";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<AdminReportRow>(sql, Args(filter, new { IncludeAdmins = includeAdmins }))).ToList();
        }

        public async Task<List<string>> GetDepartmentNamesAsync()
        {
            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<string>(
                "SELECT department_name FROM departments ORDER BY department_name")).ToList();
        }

        // =====================================================================
        // Manager report (days and hours only)
        // =====================================================================

        /// <summary>Requests of the Manager's team in the period (no money columns).</summary>
        public async Task<List<ReportRequestRow>> GetTeamRowsAsync(ReportFilter filter, int managerId)
        {
            var sql = RequestColumns + @"
              FROM v_request_overview r
              JOIN employees e ON e.employee_id = r.requester_id
              JOIN departments d ON d.department_id = e.department_id
             WHERE " + FilterSql + @"
               AND " + CoverageSql.TeamMember("e", "d") + @"
             ORDER BY r.start_at, r.request_type, r.request_id";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<ReportRequestRow>(sql, Args(filter, new { ManagerId = managerId }))).ToList();
        }

        /// <summary>Every Active team member with the leave days left in their balances of the given year.</summary>
        public async Task<List<TeamBalanceRow>> GetTeamBalancesAsync(int managerId, int year)
        {
            var sql = @"
                SELECT e.employee_id AS EmployeeId,
                       e.employee_no AS EmployeeNo,
                       CONCAT(e.first_name, ' ', e.last_name) AS Name,
                       d.department_name AS DepartmentName,
                       CAST(COALESCE(SUM(v.total_days - v.used_days), 0) AS SIGNED) AS AvailableDays
                  FROM employees e
                  JOIN departments d ON d.department_id = e.department_id
                  LEFT JOIN v_employee_leave_balances v ON v.employee_id = e.employee_id AND v.balance_year = @Year
                 WHERE e.employment_status = 'Active'
                   AND " + CoverageSql.TeamMember("e", "d") + @"
                 GROUP BY e.employee_id, e.employee_no, e.first_name, e.last_name, d.department_name
                 ORDER BY e.first_name, e.last_name";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<TeamBalanceRow>(sql, new { ManagerId = managerId, Year = year })).ToList();
        }
    }
}
