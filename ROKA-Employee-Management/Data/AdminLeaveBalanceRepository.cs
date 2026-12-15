using System.Globalization;
using Dapper;
using MySqlConnector;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// SQL for the Leave Balances page (Views/Admin/LeaveBalances.cshtml). The rules live in
    /// Services/AdminLeaveBalanceService.cs; this class only reads and writes.
    ///
    /// Locking: a balance change locks ONLY the balance row (SELECT ... FOR UPDATE), the same row
    /// leave approval locks after the request (RequestRepository.ApproveLeaveAsync). So an approval
    /// and a balance edit wait for each other instead of deadlocking (workflow section 9).
    /// </summary>
    public class AdminLeaveBalanceRepository
    {
        public enum BalanceWrite { Saved, NotFound, BelowUsed, Unchanged }

        private readonly string _connectionString;

        public AdminLeaveBalanceRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is missing.");
        }

        // Which employees the page lists: Active Employees and Managers; for a Super Admin also HR Admins
        // and the other Super Admins (IncludeHrAdmins = "the caller is a Super Admin"). The caller's own
        // balance is removed by the service (R47: nobody maintains their own balance).
        private const string ScopeSql = @"
                e.employment_status = 'Active'
                AND (e.access_role IN ('Employee', 'Manager')
                     OR (@IncludeHrAdmins AND e.access_role IN ('Admin', 'Super Admin')))";

        private const string RowSelect = @"
            SELECT e.employee_id AS EmployeeId,
                   e.employee_no AS EmployeeNo,
                   CONCAT(e.first_name, ' ', e.last_name) AS FullName,
                   e.access_role AS AccessRole,
                   d.department_name AS DepartmentName,
                   lt.leave_type_id AS LeaveTypeId,
                   lt.leave_type_name AS LeaveTypeName,
                   b.balance_year AS BalanceYear,
                   b.entitlement_days AS EntitlementDays,
                   b.carryover_days AS CarryoverDays,
                   b.adjustment_days AS AdjustmentDays,
                   lt.max_carryover_days AS MaxCarryoverDays,
                   lt.allow_adjustments AS AllowAdjustments,
                   CAST(COALESCE((SELECT SUM(lr.requested_days) FROM leave_requests lr
                                   WHERE lr.employee_id = b.employee_id AND lr.leave_type_id = b.leave_type_id
                                     AND lr.balance_year = b.balance_year AND lr.status = 'Approved'), 0) AS SIGNED) AS UsedDays,
                   CAST(COALESCE((SELECT SUM(lr.requested_days) FROM leave_requests lr
                                   WHERE lr.employee_id = b.employee_id AND lr.leave_type_id = b.leave_type_id
                                     AND lr.balance_year = b.balance_year AND lr.status = 'Pending'), 0) AS SIGNED) AS PendingDays
              FROM employee_leave_balances b
              JOIN employees e ON e.employee_id = b.employee_id
              JOIN departments d ON d.department_id = e.department_id
              JOIN leave_types lt ON lt.leave_type_id = b.leave_type_id";

        // =====================================================================
        // Reading
        // =====================================================================

        public async Task<List<LeaveBalanceAdminRow>> GetRowsAsync(int year, bool includeHrAdmins)
        {
            const string sql = RowSelect + @"
             WHERE b.balance_year = @Year
               AND " + ScopeSql + @"
             ORDER BY e.first_name, e.last_name, lt.leave_type_name";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<LeaveBalanceAdminRow>(sql, new { Year = year, IncludeHrAdmins = includeHrAdmins })).ToList();
        }

        public async Task<LeaveBalanceAdminRow?> GetRowAsync(int employeeId, int leaveTypeId, int year)
        {
            const string sql = RowSelect + @"
             WHERE b.employee_id = @EmployeeId AND b.leave_type_id = @LeaveTypeId AND b.balance_year = @Year";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleOrDefaultAsync<LeaveBalanceAdminRow>(sql,
                new { EmployeeId = employeeId, LeaveTypeId = leaveTypeId, Year = year });
        }

        /// <summary>Active people in scope x active leave types that have no balance for the year yet.</summary>
        public async Task<int> CountMissingAsync(int year, bool includeHrAdmins)
        {
            const string sql = @"
                SELECT COUNT(*)
                  FROM employees e
                 CROSS JOIN leave_types lt
                 WHERE lt.is_active = TRUE
                   AND " + ScopeSql + @"
                   AND NOT EXISTS (SELECT 1 FROM employee_leave_balances b
                                    WHERE b.employee_id = e.employee_id
                                      AND b.leave_type_id = lt.leave_type_id
                                      AND b.balance_year = @Year)";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.ExecuteScalarAsync<int>(sql, new { Year = year, IncludeHrAdmins = includeHrAdmins });
        }

        // =====================================================================
        // Writing
        // =====================================================================

        /// <summary>
        /// Saves new entitlement / carryover / adjustment for one balance, with its audit entry.
        /// The row is locked first, and the approved days are counted again under that lock, so the
        /// new total can never drop below what is already approved (no negative remaining credit).
        /// </summary>
        public async Task<(BalanceWrite Outcome, int UsedDays)> UpdateAsync(LeaveBalanceValues values, int actorId)
        {
            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            var key = new { values.EmployeeId, values.LeaveTypeId, values.Year };

            var locked = await connection.ExecuteScalarAsync<int?>(@"
                SELECT 1 FROM employee_leave_balances
                 WHERE employee_id = @EmployeeId AND leave_type_id = @LeaveTypeId AND balance_year = @Year
                   FOR UPDATE", key, transaction);
            if (locked == null) return (BalanceWrite.NotFound, 0);

            var used = await connection.ExecuteScalarAsync<int>(@"
                SELECT CAST(COALESCE(SUM(requested_days), 0) AS SIGNED) FROM leave_requests
                 WHERE employee_id = @EmployeeId AND leave_type_id = @LeaveTypeId
                   AND balance_year = @Year AND status = 'Approved'", key, transaction);

            if (values.Entitlement + values.Carryover + values.Adjustment < used)
                return (BalanceWrite.BelowUsed, used);

            var before = await AuditWriter.LeaveBalanceSnapshotAsync(connection, transaction, values.EmployeeId, values.LeaveTypeId, values.Year);

            await connection.ExecuteAsync(@"
                UPDATE employee_leave_balances
                   SET entitlement_days = @Entitlement,
                       carryover_days = @Carryover,
                       adjustment_days = @Adjustment
                 WHERE employee_id = @EmployeeId AND leave_type_id = @LeaveTypeId AND balance_year = @Year",
                new { values.Entitlement, values.Carryover, values.Adjustment, values.EmployeeId, values.LeaveTypeId, values.Year },
                transaction);

            var after = await AuditWriter.LeaveBalanceSnapshotAsync(connection, transaction, values.EmployeeId, values.LeaveTypeId, values.Year);
            if (before == after) return (BalanceWrite.Unchanged, used);   // nothing to save; rollback on dispose

            await AuditWriter.AddAsync(connection, transaction, new AuditEntry(
                actorId, AuditEvents.BalanceUpdated, "leave_balance", BalanceKey(values.EmployeeId, values.LeaveTypeId, values.Year),
                before, after, values.Reason));

            await transaction.CommitAsync();
            return (BalanceWrite.Saved, used);
        }

        /// <summary>
        /// Creates the missing balances of a year (active people in scope x active leave types) with the
        /// leave type's default entitlement. Returns how many were created; one audit entry for the batch.
        /// </summary>
        public async Task<int> CreateMissingAsync(int year, bool includeHrAdmins, int actorId)
        {
            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            const string sql = @"
                INSERT INTO employee_leave_balances (employee_id, leave_type_id, balance_year, entitlement_days)
                SELECT e.employee_id, lt.leave_type_id, @Year, lt.default_entitlement_days
                  FROM employees e
                 CROSS JOIN leave_types lt
                 WHERE lt.is_active = TRUE
                   AND " + ScopeSql + @"
                   AND NOT EXISTS (SELECT 1 FROM employee_leave_balances b
                                    WHERE b.employee_id = e.employee_id
                                      AND b.leave_type_id = lt.leave_type_id
                                      AND b.balance_year = @Year)";

            var created = await connection.ExecuteAsync(sql, new { Year = year, IncludeHrAdmins = includeHrAdmins }, transaction);

            if (created > 0)
                await AuditWriter.AddAsync(connection, transaction, new AuditEntry(
                    actorId, AuditEvents.BalancesCreated, "leave_balance_year", year.ToString(CultureInfo.InvariantCulture),
                    null, AuditWriter.Json(new { year, balancesCreated = created }), null));

            await transaction.CommitAsync();
            return created;
        }

        // =====================================================================
        // Carryover (rule R58 in Services/AdminLeaveBalanceService.cs)
        // =====================================================================

        /// <summary>
        /// The balances of @Year (in the page's scope, never the actor's own) whose carryover is not what the
        /// unused days of @Year - 1 allow:
        ///   NewCarryover = min(max carryover of the type, max(0, total(Y-1) - approved(Y-1) - pending(Y-1)))
        /// Only leave types that allow carryover (max &gt; 0) and balances that have a row for the previous year.
        /// UsedDays = days already Approved from the target balance (rule R51 decides whether it can be applied).
        /// </summary>
        private const string CarryoverPlanSql = @"
            SELECT x.EmployeeId, x.LeaveTypeId, x.CurrentCarryover, x.NewCarryover, x.BaseDays, x.UsedDays
              FROM (
                    SELECT b.employee_id AS EmployeeId,
                           b.leave_type_id AS LeaveTypeId,
                           b.carryover_days AS CurrentCarryover,
                           CAST(LEAST(lt.max_carryover_days,
                                      GREATEST(0, p.entitlement_days + p.carryover_days + p.adjustment_days
                                                  - COALESCE((SELECT SUM(lr.requested_days) FROM leave_requests lr
                                                               WHERE lr.employee_id = p.employee_id
                                                                 AND lr.leave_type_id = p.leave_type_id
                                                                 AND lr.balance_year = p.balance_year
                                                                 AND lr.status IN ('Approved', 'Pending')), 0)))
                                AS SIGNED) AS NewCarryover,
                           CAST(b.entitlement_days + b.adjustment_days AS SIGNED) AS BaseDays,
                           CAST(COALESCE((SELECT SUM(lr.requested_days) FROM leave_requests lr
                                           WHERE lr.employee_id = b.employee_id
                                             AND lr.leave_type_id = b.leave_type_id
                                             AND lr.balance_year = b.balance_year
                                             AND lr.status = 'Approved'), 0) AS SIGNED) AS UsedDays
                      FROM employee_leave_balances b
                      JOIN employees e ON e.employee_id = b.employee_id
                      JOIN leave_types lt ON lt.leave_type_id = b.leave_type_id
                      JOIN employee_leave_balances p ON p.employee_id = b.employee_id
                                                    AND p.leave_type_id = b.leave_type_id
                                                    AND p.balance_year = b.balance_year - 1
                     WHERE b.balance_year = @Year
                       AND lt.max_carryover_days > 0
                       AND e.employee_id <> @ActorId
                       AND " + ScopeSql + @"
                   ) x
             WHERE x.NewCarryover <> x.CurrentCarryover";

        private sealed class CarryoverPlanRow
        {
            public int EmployeeId { get; set; }
            public int LeaveTypeId { get; set; }
            public int CurrentCarryover { get; set; }
            public int NewCarryover { get; set; }
            public long BaseDays { get; set; }
            public int UsedDays { get; set; }

            /// <summary>R51: the new total may not drop below the days already approved.</summary>
            public bool CanApply => BaseDays + NewCarryover >= UsedDays;
        }

        /// <summary>How many balances of the year would change if the carryover were applied now.</summary>
        public async Task<int> CountCarryoverAsync(int year, bool includeHrAdmins, int actorId)
        {
            using var connection = new MySqlConnection(_connectionString);
            var plan = await connection.QueryAsync<CarryoverPlanRow>(CarryoverPlanSql,
                new { Year = year, IncludeHrAdmins = includeHrAdmins, ActorId = actorId });
            return plan.Count(p => p.CanApply);
        }

        /// <summary>
        /// Sets the carryover of every balance in the plan, in ONE transaction. The target balances are locked
        /// first (the same row lock a leave approval takes), the plan is worked out again under that lock, and every
        /// changed balance gets a "balance.updated" audit entry with its before / after values.
        /// Returns how many balances changed and how many were skipped because of rule R51.
        /// </summary>
        public async Task<(int Applied, int Skipped)> ApplyCarryoverAsync(int year, bool includeHrAdmins, int actorId)
        {
            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            var args = new { Year = year, IncludeHrAdmins = includeHrAdmins, ActorId = actorId };

            await connection.QueryAsync<int>(@"
                SELECT 1
                  FROM employee_leave_balances b
                  JOIN employees e ON e.employee_id = b.employee_id
                 WHERE b.balance_year = @Year
                   AND " + ScopeSql + @"
                   FOR UPDATE", args, transaction);

            var plan = (await connection.QueryAsync<CarryoverPlanRow>(CarryoverPlanSql, args, transaction)).ToList();
            var reason = string.Create(CultureInfo.InvariantCulture, $"Carryover of unused {year - 1} days applied");

            var applied = 0;
            foreach (var row in plan.Where(p => p.CanApply))
            {
                var before = await AuditWriter.LeaveBalanceSnapshotAsync(connection, transaction, row.EmployeeId, row.LeaveTypeId, year);

                await connection.ExecuteAsync(@"
                    UPDATE employee_leave_balances
                       SET carryover_days = @NewCarryover
                     WHERE employee_id = @EmployeeId AND leave_type_id = @LeaveTypeId AND balance_year = @Year",
                    new { row.NewCarryover, row.EmployeeId, row.LeaveTypeId, Year = year }, transaction);

                var after = await AuditWriter.LeaveBalanceSnapshotAsync(connection, transaction, row.EmployeeId, row.LeaveTypeId, year);
                await AuditWriter.AddAsync(connection, transaction, new AuditEntry(
                    actorId, AuditEvents.BalanceUpdated, "leave_balance", BalanceKey(row.EmployeeId, row.LeaveTypeId, year),
                    before, after, reason));
                applied++;
            }

            await transaction.CommitAsync();
            return (applied, plan.Count - applied);
        }

        /// <summary>audit_events.entity_id of one balance: "employeeId:leaveTypeId:year".</summary>
        public static string BalanceKey(int employeeId, int leaveTypeId, int year) =>
            string.Create(CultureInfo.InvariantCulture, $"{employeeId}:{leaveTypeId}:{year}");
    }
}
