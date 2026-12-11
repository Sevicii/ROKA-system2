using Dapper;
using MySqlConnector;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// The SQL for the Admin dashboard (Dapper).
    ///
    /// Same rules as RequestRepository: this class only reads and writes rows.
    /// Whether an Admin is ALLOWED to do something is decided in
    /// Services/AdminService.cs, which calls these methods afterwards.
    /// Deciding (Approve / Reject) reuses RequestRepository.DecideAsync and
    /// RequestRepository.ApproveLeaveAsync, so there is only one copy of that SQL.
    /// </summary>
    public class AdminRepository
    {
        private readonly string _connectionString;

        public AdminRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        /// <summary>Table and id column for each request type (fixed list, never user input).</summary>
        private static (string Table, string IdColumn) TableFor(string requestType) => requestType switch
        {
            RequestTypes.Leave => ("leave_requests", "leave_request_id"),
            RequestTypes.Overtime => ("overtime_requests", "overtime_request_id"),
            RequestTypes.Undertime => ("undertime_requests", "undertime_request_id"),
            _ => throw new ArgumentException("Unknown request type: " + requestType)
        };

        // =====================================================================
        // Reading
        // =====================================================================

        /// <summary>
        /// R11 Admin scope in SQL (twin of AdminService.IsInAdminScope; keep them the same).
        /// Uses the view alias "v" and the parameter @ActorId (the administrator looking at the page).
        ///   Employee / Manager requests     -> any HR Admin or Super Admin
        ///   HR Admin / Super Admin requests -> Super Admins only
        ///   Your own requests               -> never
        /// </summary>
        private const string AdminScopeSql = @"v.requester_id <> @ActorId
                        AND (v.requester_role IN ('Employee', 'Manager')
                             OR (v.requester_role IN ('Admin', 'Super Admin')
                                 AND (SELECT sa.access_role FROM employees sa WHERE sa.employee_id = @ActorId) = 'Super Admin'))";

        private static object Scope(int actorId) => new { ActorId = actorId };

        /// <summary>The four numbers behind the stat cards (Pending count follows the actor's R11 scope).</summary>
        public async Task<AdminStats> GetStatsAsync(int actorId)
        {
            var sql = @"
                SELECT
                    (SELECT COUNT(*)
                       FROM v_request_overview v
                       LEFT JOIN employees ar ON ar.employee_id = v.assigned_reviewer_id
                      WHERE v.status = 'Pending'
                        AND " + AdminScopeSql + @"
                        AND (v.assigned_reviewer_id IS NULL
                             OR ar.access_role IN ('Admin', 'Super Admin'))) AS PendingAdminReview,

                    (SELECT COUNT(*)
                       FROM employees e
                       JOIN user_accounts ua ON ua.employee_id = e.employee_id
                      WHERE e.access_role = 'Manager'
                        AND e.employment_status = 'Active'
                        AND ua.account_status = 'Active') AS ActiveManagers,

                    (SELECT COUNT(*)
                       FROM employees e
                       JOIN user_accounts ua ON ua.employee_id = e.employee_id
                      WHERE e.access_role = 'Employee'
                        AND e.employment_status = 'Active'
                        AND ua.account_status = 'Active') AS ActiveEmployees,

                    (SELECT COUNT(*) FROM departments WHERE is_active = TRUE) AS TotalTeams,

                    (SELECT COUNT(*)
                       FROM departments d
                       JOIN employees f ON f.employee_id = d.fallback_manager_id
                       JOIN user_accounts fua ON fua.employee_id = f.employee_id
                      WHERE d.is_active = TRUE
                        AND " + CoverageSql.EligibleManager("f", "fua") + @") AS CoveredTeams";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleAsync<AdminStats>(sql, Scope(actorId));
        }

        /// <summary>
        /// One row per active department: its fallback manager (if any) and how many
        /// active employees have no manager and therefore depend on that fallback.
        /// </summary>
        public async Task<List<DepartmentCoverageRow>> GetDepartmentCoverageAsync()
        {
            var sql = @"
                SELECT d.department_id AS DepartmentId,
                       d.department_name AS DepartmentName,
                       CONCAT(f.first_name, ' ', f.last_name) AS FallbackManagerName,
                       " + CoverageSql.FallbackIssue("f", "fua") + @" AS FallbackIssue,
                       (SELECT COUNT(*)
                          FROM employees e
                         WHERE e.department_id = d.department_id
                           AND e.access_role = 'Employee'
                           AND e.employment_status = 'Active'
                           AND e.manager_id IS NULL) AS DirectReports
                FROM departments d
                LEFT JOIN employees f ON f.employee_id = d.fallback_manager_id
                LEFT JOIN user_accounts fua ON fua.employee_id = f.employee_id
                WHERE d.is_active = TRUE
                ORDER BY d.department_name";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<DepartmentCoverageRow>(sql)).ToList();
        }

        /// <summary>
        /// Pending requests an Admin can claim or has claimed: Manager requests and
        /// requests of employees who have no reviewer, either still unassigned or
        /// assigned to an Admin. Requests of Admins themselves are not included.
        /// </summary>
        public async Task<List<RequestOverview>> GetAdminQueueAsync(int actorId)
        {
            const string sql = @"
                SELECT v.request_type AS RequestType,
                       v.request_id AS RequestId,
                       v.requester_id AS RequesterId,
                       v.requester_name AS RequesterName,
                       v.requester_role AS RequesterRole,
                       v.leave_type_id AS LeaveTypeId,
                       v.leave_type_name AS LeaveTypeName,
                       v.start_at AS StartAt,
                       v.end_at AS EndAt,
                       v.requested_days AS RequestedDays,
                       v.requested_minutes AS RequestedMinutes,
                       v.reason AS Reason,
                       v.status AS Status,
                       v.submitted_at AS SubmittedAt,
                       v.assigned_reviewer_id AS AssignedReviewerId,
                       v.assigned_reviewer_name AS AssignedReviewerName,
                       v.reviewed_by AS ReviewedBy,
                       v.reviewer_name AS ReviewerName,
                       v.reviewed_at AS ReviewedAt,
                       v.review_remarks AS ReviewRemarks
                FROM v_request_overview v
                LEFT JOIN employees ar ON ar.employee_id = v.assigned_reviewer_id
                WHERE v.status = 'Pending'
                  AND " + AdminScopeSql + @"
                  AND (v.assigned_reviewer_id IS NULL
                       OR ar.access_role IN ('Admin', 'Super Admin'))
                ORDER BY v.submitted_at DESC, v.request_id DESC";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<RequestOverview>(sql, Scope(actorId))).ToList();
        }

        // =====================================================================
        // Reading: the Admin Review Queue page
        // =====================================================================

        // The same columns for the pending list and the decided list, plus the requester's department.
        private const string ReviewQueueSelect = @"
                SELECT v.request_type AS RequestType,
                       v.request_id AS RequestId,
                       v.requester_id AS RequesterId,
                       v.requester_name AS RequesterName,
                       v.requester_role AS RequesterRole,
                       d.department_name AS DepartmentName,
                       v.leave_type_id AS LeaveTypeId,
                       v.leave_type_name AS LeaveTypeName,
                       v.start_at AS StartAt,
                       v.end_at AS EndAt,
                       v.requested_days AS RequestedDays,
                       v.requested_minutes AS RequestedMinutes,
                       v.reason AS Reason,
                       v.status AS Status,
                       v.submitted_at AS SubmittedAt,
                       v.assigned_reviewer_id AS AssignedReviewerId,
                       v.assigned_reviewer_name AS AssignedReviewerName,
                       v.reviewed_by AS ReviewedBy,
                       v.reviewer_name AS ReviewerName,
                       v.reviewed_at AS ReviewedAt,
                       v.review_remarks AS ReviewRemarks,
                       " + AttachmentRepository.HasAttachmentAliasVSql + @" AS HasAttachment
                FROM v_request_overview v
                JOIN employees e ON e.employee_id = v.requester_id
                JOIN departments d ON d.department_id = e.department_id
                LEFT JOIN employees ar ON ar.employee_id = v.assigned_reviewer_id
                LEFT JOIN employees rv ON rv.employee_id = v.reviewed_by";

        /// <summary>
        /// Every Pending request an Admin can claim or has claimed (same scope as
        /// GetAdminQueueAsync), newest first, with the requester's department.
        /// </summary>
        public async Task<List<ReviewQueueRow>> GetPendingReviewQueueAsync(int actorId)
        {
            const string sql = ReviewQueueSelect + @"
                WHERE v.status = 'Pending'
                  AND " + AdminScopeSql + @"
                  AND (v.assigned_reviewer_id IS NULL
                       OR ar.access_role IN ('Admin', 'Super Admin'))
                ORDER BY v.submitted_at DESC, v.request_id DESC";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<ReviewQueueRow>(sql, Scope(actorId))).ToList();
        }

        /// <summary>
        /// The most recent Approved / Rejected requests that an Admin decided
        /// (decisions of Managers are not part of this page), newest decision first.
        /// </summary>
        public async Task<List<ReviewQueueRow>> GetDecidedReviewQueueAsync(int actorId, int limit)
        {
            const string sql = ReviewQueueSelect + @"
                WHERE v.status IN ('Approved', 'Rejected')
                  AND " + AdminScopeSql + @"
                  AND rv.access_role IN ('Admin', 'Super Admin')
                ORDER BY v.reviewed_at DESC, v.request_id DESC
                LIMIT @Limit";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<ReviewQueueRow>(sql, new { Limit = limit, ActorId = actorId })).ToList();
        }

        /// <summary>The numbers behind the four stat cards of the Admin Review Queue page.</summary>
        public async Task<ReviewQueueStats> GetReviewQueueStatsAsync(int actorId)
        {
            const string sql = @"
                SELECT
                    (SELECT COUNT(*)
                       FROM v_request_overview v
                       LEFT JOIN employees ar ON ar.employee_id = v.assigned_reviewer_id
                      WHERE v.status = 'Pending'
                        AND v.requester_role IN ('Manager', 'Admin', 'Super Admin')
                        AND " + AdminScopeSql + @"
                        AND (v.assigned_reviewer_id IS NULL
                             OR ar.access_role IN ('Admin', 'Super Admin'))) AS PendingManager,

                    (SELECT COUNT(*)
                       FROM v_request_overview v
                       LEFT JOIN employees ar ON ar.employee_id = v.assigned_reviewer_id
                      WHERE v.status = 'Pending'
                        AND v.requester_role = 'Employee'
                        AND v.requester_id <> @ActorId
                        AND (v.assigned_reviewer_id IS NULL
                             OR ar.access_role IN ('Admin', 'Super Admin'))) AS PendingUncovered,

                    (SELECT COUNT(*)
                       FROM v_request_overview v
                       JOIN employees rv ON rv.employee_id = v.reviewed_by
                      WHERE v.status IN ('Approved', 'Rejected')
                        AND " + AdminScopeSql + @"
                        AND rv.access_role IN ('Admin', 'Super Admin')
                        AND v.reviewed_at >= DATE_SUB(CURDATE(), INTERVAL DAYOFMONTH(CURDATE()) - 1 DAY)
                        AND v.reviewed_at <  DATE_ADD(DATE_SUB(CURDATE(), INTERVAL DAYOFMONTH(CURDATE()) - 1 DAY),
                                                      INTERVAL 1 MONTH)) AS DecidedThisMonth";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleAsync<ReviewQueueStats>(sql, Scope(actorId));
        }

        // =====================================================================
        // Writing
        // =====================================================================

        /// <summary>
        /// Claims an unassigned Pending request for this Admin. Returns rows changed
        /// (0 = someone else claimed or decided it already). Like every UPDATE in
        /// RequestRepository, the SQL only touches Pending rows (rule R8).
        /// </summary>
        public async Task<int> ClaimAsync(string requestType, int requestId, int adminId)
        {
            var (table, idColumn) = TableFor(requestType);
            var sql = $@"
                UPDATE {table}
                SET assigned_reviewer_id = @AdminId
                WHERE {idColumn} = @RequestId
                  AND assigned_reviewer_id IS NULL
                  AND status = 'Pending'";

            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            using var transaction = await connection.BeginTransactionAsync();

            var changed = await connection.ExecuteAsync(sql, new { RequestId = requestId, AdminId = adminId }, transaction);

            // Audit (workflow section 10: routing changes are audited): the claim, saved together with it.
            if (changed == 1)
                await AuditWriter.RecordRoutingAsync(connection, transaction, AuditEvents.RoutingClaimed, adminId, requestType, requestId);

            await transaction.CommitAsync();
            return changed;
        }
    }
}
