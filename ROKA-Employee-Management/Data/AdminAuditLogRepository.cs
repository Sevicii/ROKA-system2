using Dapper;
using MySqlConnector;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// The SQL for the Audit Log page (Dapper). READ ONLY: this class has no INSERT, no UPDATE and no DELETE.
    /// Entries are appended by Data/AuditWriter.cs (and by the coverage change), always inside the transaction of
    /// the change they describe. Who may read the log is decided in Services/AdminAuditLogService.cs.
    /// </summary>
    public class AuditLogRepository
    {
        private readonly string _connectionString;

        public AuditLogRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        /// <summary>One audit event with the name and role of the person who did it (a WHERE and an ORDER BY follow).</summary>
        public const string EventSelect = @"
            SELECT a.audit_event_id            AS EventId,
                   a.occurred_at               AS OccurredAt,
                   a.actor_employee_id         AS ActorId,
                   CONCAT(ae.first_name, ' ', ae.last_name) AS ActorName,
                   ae.access_role              AS ActorRole,
                   a.event_type                AS EventType,
                   a.entity_type               AS EntityType,
                   a.entity_id                 AS EntityId,
                   CAST(a.old_values AS CHAR)  AS OldValues,
                   CAST(a.new_values AS CHAR)  AS NewValues,
                   a.reason                    AS Reason
              FROM audit_events a
              LEFT JOIN employees ae ON ae.employee_id = a.actor_employee_id";

        public const string EventOrder = " ORDER BY a.occurred_at DESC, a.audit_event_id DESC";

        /// <summary>The numbers of the stat cards: this calendar month, by event group.</summary>
        public const string StatsSql = @"
            SELECT CAST(COUNT(*) AS SIGNED) AS LoggedThisMonth,
                   CAST(COALESCE(SUM(SUBSTRING_INDEX(event_type, '.', 1) = 'decision'), 0) AS SIGNED) AS DecisionsThisMonth,
                   CAST(COALESCE(SUM(SUBSTRING_INDEX(event_type, '.', 1) IN ('account', 'role')), 0) AS SIGNED) AS AccountEditsThisMonth,
                   CAST(COALESCE(SUM(SUBSTRING_INDEX(event_type, '.', 1) IN ('coverage', 'routing')), 0) AS SIGNED) AS CoverageThisMonth,
                   CAST((SELECT COUNT(*) FROM audit_events) AS SIGNED) AS TotalEvents
              FROM audit_events
             WHERE occurred_at >= DATE_FORMAT(CURDATE(), '%Y-%m-01')
               AND occurred_at <  DATE_ADD(DATE_FORMAT(CURDATE(), '%Y-%m-01'), INTERVAL 1 MONTH)";

        public async Task<AuditStats> GetStatsAsync()
        {
            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleAsync<AuditStats>(StatsSql);
        }

        /// <summary>The newest events (the table of the page).</summary>
        public async Task<List<AuditEventRow>> GetLatestAsync(int limit)
        {
            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<AuditEventRow>(EventSelect + EventOrder + " LIMIT @Limit", new { Limit = limit })).ToList();
        }

        /// <summary>
        /// The events of one tab (groups = null means every event), newest first, for the CSV file.
        /// The groups come from AuditCategories (a fixed list), never from the request.
        /// </summary>
        public async Task<List<AuditEventRow>> GetForExportAsync(string[]? groups, int limit)
        {
            var where = groups == null ? string.Empty : " WHERE SUBSTRING_INDEX(a.event_type, '.', 1) IN @Groups";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<AuditEventRow>(
                EventSelect + where + EventOrder + " LIMIT @Limit", new { Groups = groups, Limit = limit })).ToList();
        }

        /// <summary>id -> "First Last", to turn the reviewer ids stored in routing entries into names.</summary>
        public async Task<Dictionary<int, string>> GetEmployeeNamesAsync()
        {
            using var connection = new MySqlConnection(_connectionString);
            var rows = await connection.QueryAsync<(int Id, string Name)>(
                "SELECT employee_id AS Id, CONCAT(first_name, ' ', last_name) AS Name FROM employees");
            return rows.ToDictionary(r => r.Id, r => r.Name);
        }

        /// <summary>id -> department name, for the coverage entries.</summary>
        public async Task<Dictionary<int, string>> GetDepartmentNamesAsync()
        {
            using var connection = new MySqlConnection(_connectionString);
            var rows = await connection.QueryAsync<(int Id, string Name)>(
                "SELECT department_id AS Id, department_name AS Name FROM departments");
            return rows.ToDictionary(r => r.Id, r => r.Name);
        }
    }
}
