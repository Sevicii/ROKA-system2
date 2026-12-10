using System.Globalization;
using System.Text.Json;
using Dapper;
using MySqlConnector;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Data
{
    /// <summary>How a "save coverage" attempt ended (the rules that need a message are in AdminCoverageService).</summary>
    public enum CoverageSaveStatus
    {
        Saved,
        NoChange,
        DepartmentMissing,
        DepartmentInactive,
        ManagerNotEligible
    }

    /// <summary>The result of saving: what happened plus the numbers the confirmation message prints.</summary>
    public record CoverageSaveOutcome(CoverageSaveStatus Status, string DepartmentName, string? OldFallbackName, CoverageImpact Impact);

    /// <summary>
    /// The SQL for the Team Coverage page (Dapper).
    ///
    /// Same rules as the other repositories: this class only reads and writes rows.
    /// Whether an Admin is ALLOWED to do something is decided in
    /// Services/AdminCoverageService.cs, which calls these methods afterwards.
    ///
    /// Saving a coverage change is ONE transaction (workflow sections 8 and 10):
    ///   1. lock the department row, then every Pending request of that department (the same request lock
    ///      that claiming and deciding use, so nobody can decide a request while it is being re-routed),
    ///   2. change departments.fallback_manager_id,
    ///   3. re-route the affected Pending requests (the SQL in ReroutePlanSql decides who reviews them),
    ///   4. write the audit events (the coverage change and every re-routed request).
    /// Routing only ever changes assigned_reviewer_id. A status, a decision or a valid assignment is never touched.
    /// </summary>
    public class AdminCoverageRepository
    {
        private readonly string _connectionString;

        public AdminCoverageRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        /// <summary>Request tables with their id column and the entity name used in audit_events (fixed list, never user input).</summary>
        private static readonly (string Type, string Table, string IdColumn, string EntityType)[] RequestTables =
        {
            (RequestTypes.Leave, "leave_requests", "leave_request_id", "leave_request"),
            (RequestTypes.Overtime, "overtime_requests", "overtime_request_id", "overtime_request"),
            (RequestTypes.Undertime, "undertime_requests", "undertime_request_id", "undertime_request")
        };

        // =====================================================================
        // Reads
        // =====================================================================

        /// <summary>One row per department (a WHERE is added by each method below).</summary>
        private static readonly string CoverageSelect = $@"
            SELECT d.department_id AS DepartmentId,
                   d.department_name AS DepartmentName,
                   d.is_active AS IsActive,
                   d.fallback_manager_id AS FallbackManagerId,
                   CASE WHEN f.employee_id IS NULL THEN NULL
                        ELSE CONCAT(f.first_name, ' ', f.last_name) END AS FallbackName,
                   {CoverageSql.FallbackIssue("f", "fua")} AS FallbackIssue,
                   CAST((SELECT COUNT(*)
                           FROM departments x
                          WHERE x.is_active = TRUE
                            AND x.fallback_manager_id = d.fallback_manager_id) AS SIGNED) AS FallbackCoversTeams,
                   (SELECT GROUP_CONCAT(CONCAT(m.first_name, ' ', m.last_name)
                                        ORDER BY m.first_name, m.last_name SEPARATOR '|')
                      FROM employees m
                      JOIN user_accounts mua ON mua.employee_id = m.employee_id
                     WHERE {CoverageSql.EligibleManager("m", "mua")}
                       AND EXISTS (SELECT 1
                                     FROM employees r
                                    WHERE r.manager_id = m.employee_id
                                      AND r.department_id = d.department_id
                                      AND r.employment_status = 'Active')) AS DirectManagerNames,
                   CAST((SELECT COUNT(*)
                           FROM employees s
                           JOIN user_accounts sua ON sua.employee_id = s.employee_id
                          WHERE s.department_id = d.department_id
                            AND s.access_role IN ('Employee', 'Manager')
                            AND s.employment_status = 'Active'
                            AND sua.account_status = 'Active') AS SIGNED) AS ActiveStaff
              FROM departments d
              LEFT JOIN employees f ON f.employee_id = d.fallback_manager_id
              LEFT JOIN user_accounts fua ON fua.employee_id = f.employee_id";

        /// <summary>Every ACTIVE department (each one is a team), A-Z. The page sorts them for display.</summary>
        public async Task<List<CoverageRow>> GetCoverageAsync()
        {
            using var connection = new MySqlConnection(_connectionString);
            var rows = await connection.QueryAsync<CoverageRow>(
                CoverageSelect + " WHERE d.is_active = TRUE ORDER BY d.department_name");
            return rows.ToList();
        }

        /// <summary>One department, active or not (null when it does not exist).</summary>
        public async Task<CoverageRow?> GetDepartmentAsync(int departmentId)
        {
            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleOrDefaultAsync<CoverageRow>(
                CoverageSelect + " WHERE d.department_id = @DepartmentId",
                new { DepartmentId = departmentId });
        }

        /// <summary>The Managers the popup offers: eligible reviewers only, A-Z.</summary>
        public async Task<List<CoverageManagerOption>> GetEligibleManagersAsync()
        {
            var sql = $@"
                SELECT e.employee_id AS EmployeeId,
                       CONCAT(e.first_name, ' ', e.last_name) AS Name,
                       dp.department_name AS DepartmentName,
                       CAST((SELECT COUNT(*)
                               FROM departments x
                              WHERE x.is_active = TRUE
                                AND x.fallback_manager_id = e.employee_id) AS SIGNED) AS CoversTeams
                  FROM employees e
                  JOIN user_accounts ua ON ua.employee_id = e.employee_id
                  JOIN departments dp ON dp.department_id = e.department_id
                 WHERE {CoverageSql.EligibleManager("e", "ua")}
                 ORDER BY e.first_name, e.last_name";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<CoverageManagerOption>(sql)).ToList();
        }

        /// <summary>The facts about one employee that rule R30 checks (null when the id does not exist).</summary>
        public async Task<CoverageManager?> GetManagerAsync(int employeeId)
        {
            const string sql = @"
                SELECT e.employee_id AS EmployeeId,
                       CONCAT(e.first_name, ' ', e.last_name) AS FullName,
                       e.access_role AS AccessRole,
                       e.employment_status AS EmploymentStatus,
                       ua.account_status AS AccountStatus,
                       e.review_available AS ReviewAvailable
                  FROM employees e
                  LEFT JOIN user_accounts ua ON ua.employee_id = e.employee_id
                 WHERE e.employee_id = @EmployeeId";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleOrDefaultAsync<CoverageManager>(sql, new { EmployeeId = employeeId });
        }

        // =====================================================================
        // Re-routing plan
        // =====================================================================

        /// <summary>
        /// Every Pending request of the three tables (the plan below filters it down to one department).
        /// </summary>
        private static readonly string PendingUnion = string.Join(" UNION ALL ", RequestTables.Select(t =>
            $"SELECT '{t.Type}' AS RequestType, {t.IdColumn} AS RequestId, employee_id AS EmployeeId, " +
            $"assigned_reviewer_id AS AssignedReviewerId FROM {t.Table} WHERE status = 'Pending'"));

        /// <summary>
        /// Which Pending requests of one department change reviewer when its fallback goes from
        /// @OldFallbackId to @NewFallbackId (either may be NULL), and who reviews them afterwards.
        /// Workflow section 10, in this order, for Employee requests of Active employees only:
        ///   - Not assigned: take the route a new request would get, which is the employee's eligible direct
        ///     Manager, else the new eligible fallback, else NULL (the Admin queue).
        ///   - Assigned to an Admin (a claim): keep it only while no Manager route exists; otherwise the
        ///     request no longer qualifies for HR Admin review, so it goes to the Manager.
        ///   - Assigned to the OLD fallback: keep it only when that Manager is also the employee's eligible
        ///     direct Manager; otherwise re-route.
        /// Requests assigned to anybody else, decided requests and requests of Managers / Admins are not looked at.
        /// The caller passes a NewFallbackId that is already known to be eligible.
        /// </summary>
        private static readonly string ReroutePlanSql = $@"
            SELECT p.RequestType, p.RequestId, p.CurrentReviewerId, p.CurrentReviewerRole,
                   p.DirectManagerId, p.TargetReviewerId
              FROM (
                    SELECT b.RequestType, b.RequestId, b.CurrentReviewerId, b.CurrentReviewerRole, b.DirectManagerId,
                           CASE
                               WHEN b.CurrentReviewerId IS NULL THEN b.RouteId
                               WHEN b.CurrentReviewerRole IN ('Admin', 'Super Admin')
                                    THEN CASE WHEN b.RouteId IS NULL THEN b.CurrentReviewerId ELSE b.RouteId END
                               WHEN b.CurrentReviewerId = b.DirectManagerId AND b.DirectOk = 1 THEN b.CurrentReviewerId
                               WHEN b.CurrentReviewerId = @NewFallbackId THEN b.CurrentReviewerId
                               ELSE b.RouteId
                           END AS TargetReviewerId
                      FROM (
                            SELECT u.RequestType, u.RequestId,
                                   u.AssignedReviewerId AS CurrentReviewerId,
                                   a.access_role AS CurrentReviewerRole,
                                   e.manager_id AS DirectManagerId,
                                   CASE WHEN m.employee_id IS NOT NULL AND {CoverageSql.EligibleManager("m", "mua")}
                                        THEN 1 ELSE 0 END AS DirectOk,
                                   CASE WHEN m.employee_id IS NOT NULL AND {CoverageSql.EligibleManager("m", "mua")}
                                        THEN e.manager_id ELSE @NewFallbackId END AS RouteId
                              FROM ({PendingUnion}) u
                              JOIN employees e ON e.employee_id = u.EmployeeId
                              LEFT JOIN employees m ON m.employee_id = e.manager_id
                              LEFT JOIN user_accounts mua ON mua.employee_id = m.employee_id
                              LEFT JOIN employees a ON a.employee_id = u.AssignedReviewerId
                             WHERE e.department_id = @DepartmentId
                               AND e.access_role = 'Employee'
                               AND e.employment_status = 'Active'
                               AND (u.AssignedReviewerId IS NULL
                                    OR a.access_role IN ('Admin', 'Super Admin')
                                    OR u.AssignedReviewerId = @OldFallbackId)
                           ) b
                   ) p
             WHERE NOT (p.TargetReviewerId <=> p.CurrentReviewerId)
             ORDER BY p.RequestType, p.RequestId";

        /// <summary>The requests that would move (nothing is changed). Used by the confirm step of the popup.</summary>
        public async Task<List<ReroutePlanRow>> GetReroutePlanAsync(int departmentId, int? oldFallbackId, int? newFallbackId)
        {
            using var connection = new MySqlConnection(_connectionString);
            var rows = await connection.QueryAsync<ReroutePlanRow>(
                ReroutePlanSql,
                new { DepartmentId = departmentId, OldFallbackId = oldFallbackId, NewFallbackId = newFallbackId });
            return rows.ToList();
        }

        // =====================================================================
        // Writing
        // =====================================================================

        public record AuditRow(int Actor, string EventType, string EntityType, string EntityId,
            string? OldValues, string? NewValues, string? Reason);

        private static string Json(object value) => JsonSerializer.Serialize(value);

        /// <summary>
        /// Saves the new fallback (newFallbackId = null removes it) and re-routes the affected Pending requests,
        /// all in ONE transaction. The audit events never contain credentials.
        /// </summary>
        public async Task<CoverageSaveOutcome> SaveAsync(int departmentId, int? newFallbackId, int actorId, string? reason)
        {
            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            var empty = new CoverageImpact();

            // 1. Lock the department: two Admins editing the same team wait for each other.
            var locked = await connection.ExecuteScalarAsync<int?>(
                "SELECT department_id FROM departments WHERE department_id = @DepartmentId FOR UPDATE",
                new { DepartmentId = departmentId }, transaction);
            if (locked == null)
                return new CoverageSaveOutcome(CoverageSaveStatus.DepartmentMissing, string.Empty, null, empty);

            var department = await connection.QuerySingleAsync<CoverageRow>(
                CoverageSelect + " WHERE d.department_id = @DepartmentId",
                new { DepartmentId = departmentId }, transaction);

            if (!department.IsActive)
                return new CoverageSaveOutcome(CoverageSaveStatus.DepartmentInactive, department.DepartmentName, department.FallbackName, empty);
            if (department.FallbackManagerId == newFallbackId)
                return new CoverageSaveOutcome(CoverageSaveStatus.NoChange, department.DepartmentName, department.FallbackName, empty);

            // 2. The new fallback must still be eligible at the moment of saving.
            string? newName = null;
            if (newFallbackId != null)
            {
                newName = await connection.ExecuteScalarAsync<string?>($@"
                    SELECT CONCAT(e.first_name, ' ', e.last_name)
                      FROM employees e
                      JOIN user_accounts ua ON ua.employee_id = e.employee_id
                     WHERE e.employee_id = @EmployeeId
                       AND {CoverageSql.EligibleManager("e", "ua")}",
                    new { EmployeeId = newFallbackId }, transaction);
                if (newName == null)
                    return new CoverageSaveOutcome(CoverageSaveStatus.ManagerNotEligible, department.DepartmentName, department.FallbackName, empty);
            }

            // 3. Lock the Pending requests of this department (the same lock a decision takes first).
            foreach (var t in RequestTables)
            {
                await connection.QueryAsync<int>($@"
                    SELECT {t.IdColumn}
                      FROM {t.Table}
                     WHERE status = 'Pending'
                       AND employee_id IN (SELECT employee_id FROM employees WHERE department_id = @DepartmentId)
                       FOR UPDATE",
                    new { DepartmentId = departmentId }, transaction);
            }

            // 4. Who moves where.
            var plan = (await connection.QueryAsync<ReroutePlanRow>(
                ReroutePlanSql,
                new { DepartmentId = departmentId, OldFallbackId = department.FallbackManagerId, NewFallbackId = newFallbackId },
                transaction)).ToList();

            // 5. The coverage itself.
            await connection.ExecuteAsync(
                "UPDATE departments SET fallback_manager_id = @NewFallbackId WHERE department_id = @DepartmentId",
                new { DepartmentId = departmentId, NewFallbackId = newFallbackId }, transaction);

            // 6. Re-route. Only assigned_reviewer_id changes; the status stays Pending.
            foreach (var group in plan.GroupBy(p => p.RequestType))
            {
                var t = RequestTables.First(x => x.Type == group.Key);
                await connection.ExecuteAsync(
                    $"UPDATE {t.Table} SET assigned_reviewer_id = @Target WHERE {t.IdColumn} = @Id AND status = 'Pending'",
                    group.Select(p => new { Target = p.TargetReviewerId, Id = p.RequestId }).ToList(),
                    transaction);
            }

            // 7. Audit: the coverage change, then one event per re-routed request.
            var events = new List<AuditRow>
            {
                new(actorId, "coverage.fallback_changed", "department",
                    departmentId.ToString(CultureInfo.InvariantCulture),
                    Json(new { fallbackManagerId = department.FallbackManagerId, fallbackManager = department.FallbackName }),
                    Json(new { fallbackManagerId = newFallbackId, fallbackManager = newName }),
                    reason)
            };
            foreach (var p in plan)
            {
                var entity = RequestTables.First(x => x.Type == p.RequestType).EntityType;
                events.Add(new AuditRow(actorId, "routing.reassigned", entity,
                    p.RequestId.ToString(CultureInfo.InvariantCulture),
                    Json(new { assignedReviewerId = p.CurrentReviewerId }),
                    Json(new { assignedReviewerId = p.TargetReviewerId }),
                    $"Coverage of {department.DepartmentName} changed"));
            }

            await connection.ExecuteAsync(@"
                INSERT INTO audit_events
                    (actor_employee_id, event_type, entity_type, entity_id, old_values, new_values, reason)
                VALUES (@Actor, @EventType, @EntityType, @EntityId, @OldValues, @NewValues, @Reason)",
                events, transaction);

            await transaction.CommitAsync();
            return new CoverageSaveOutcome(CoverageSaveStatus.Saved, department.DepartmentName, department.FallbackName, CoverageImpact.From(plan));
        }
    }
}
