using Dapper;
using MySqlConnector;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// All the SQL for Leave, Overtime and Undertime requests (Dapper).
    ///
    /// This class only reads and writes rows. It does NOT decide whether an
    /// action is allowed: Services/RequestService.cs checks the rules first and
    /// then calls these methods.
    ///
    /// Safety net (rule R8): every UPDATE and DELETE below includes
    /// "status = 'Pending'", so a request that was reviewed a moment ago is never
    /// changed. Those methods return how many rows changed; 0 means "not changed".
    ///
    /// Audit (workflow sections 9 and 10): filing a request writes a "routing.assigned" entry and every
    /// decision writes a "decision.approved" / "decision.rejected" entry (Data/AuditWriter.cs), in the SAME
    /// transaction as the change, so a change and its audit entry are saved together or not at all.
    /// </summary>
    public class RequestRepository
    {
        private readonly string _connectionString;

        public RequestRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        /// <summary>
        /// Table and id column for each request type. The table name is picked from
        /// this fixed list (never from user input), so it is safe to put in the SQL.
        /// </summary>
        private static (string Table, string IdColumn) TableFor(string requestType) => requestType switch
        {
            RequestTypes.Leave => ("leave_requests", "leave_request_id"),
            RequestTypes.Overtime => ("overtime_requests", "overtime_request_id"),
            RequestTypes.Undertime => ("undertime_requests", "undertime_request_id"),
            _ => throw new ArgumentException("Unknown request type: " + requestType)
        };

        // Columns of v_request_overview, renamed to match Models/RequestOverview.
        private const string OverviewColumns = @"
                request_type           AS RequestType,
                request_id             AS RequestId,
                requester_id           AS RequesterId,
                requester_name         AS RequesterName,
                requester_role         AS RequesterRole,
                leave_type_id          AS LeaveTypeId,
                leave_type_name        AS LeaveTypeName,
                start_at               AS StartAt,
                end_at                 AS EndAt,
                requested_days         AS RequestedDays,
                requested_minutes      AS RequestedMinutes,
                reason                 AS Reason,
                status                 AS Status,
                submitted_at           AS SubmittedAt,
                assigned_reviewer_id   AS AssignedReviewerId,
                assigned_reviewer_name AS AssignedReviewerName,
                reviewed_by            AS ReviewedBy,
                reviewer_name          AS ReviewerName,
                reviewed_at            AS ReviewedAt,
                review_remarks         AS ReviewRemarks,
                " + AttachmentRepository.HasAttachmentOverviewSql + @" AS HasAttachment";

        // =====================================================================
        // Reading
        // =====================================================================

        /// <summary>The employee's role, status, manager and wage (null if not found).</summary>
        public async Task<RequesterInfo?> GetRequesterAsync(int employeeId)
        {
            const string sql = @"
                SELECT e.employee_id           AS EmployeeId,
                       e.access_role           AS AccessRole,
                       e.employment_status     AS EmploymentStatus,
                       ua.account_status       AS AccountStatus,
                       e.manager_id            AS ManagerId,
                       d.fallback_manager_id   AS FallbackManagerId,
                       e.wage_per_day          AS WagePerDay,
                       e.review_available      AS ReviewAvailable
                  FROM employees e
                  JOIN departments d ON d.department_id = e.department_id
                  LEFT JOIN user_accounts ua ON ua.employee_id = e.employee_id
                 WHERE e.employee_id = @EmployeeId";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleOrDefaultAsync<RequesterInfo>(sql, new { EmployeeId = employeeId });
        }

        /// <summary>Leave types an employee can choose from.</summary>
        public async Task<List<LeaveTypeOption>> GetActiveLeaveTypesAsync()
        {
            const string sql = @"
                SELECT leave_type_id   AS Id,
                       leave_type_name AS Name
                  FROM leave_types
                 WHERE is_active = TRUE
                 ORDER BY leave_type_name";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<LeaveTypeOption>(sql)).ToList();
        }

        /// <summary>The employee's balance for every leave type in one year.</summary>
        public async Task<List<LeaveBalanceRow>> GetLeaveBalancesAsync(int employeeId, int year)
        {
            const string sql = @"
                SELECT leave_type_id   AS LeaveTypeId,
                       leave_type_name AS LeaveTypeName,
                       total_days      AS TotalDays,
                       used_days       AS UsedDays,
                       pending_days    AS PendingDays
                  FROM v_employee_leave_balances
                 WHERE employee_id = @EmployeeId AND balance_year = @Year
                 ORDER BY leave_type_name";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<LeaveBalanceRow>(sql, new { EmployeeId = employeeId, Year = year })).ToList();
        }

        /// <summary>Every request the employee filed, newest first.</summary>
        public async Task<List<RequestOverview>> GetMyRequestsAsync(int employeeId)
        {
            var sql = $@"
                SELECT {OverviewColumns}
                  FROM v_request_overview
                 WHERE requester_id = @EmployeeId
                 ORDER BY submitted_at DESC, request_id DESC";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<RequestOverview>(sql, new { EmployeeId = employeeId })).ToList();
        }

        /// <summary>One request (null if it does not exist).</summary>
        public async Task<RequestOverview?> GetRequestAsync(string requestType, int requestId)
        {
            var sql = $@"
                SELECT {OverviewColumns}
                  FROM v_request_overview
                 WHERE request_type = @RequestType AND request_id = @RequestId";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleOrDefaultAsync<RequestOverview>(sql, new { RequestType = requestType, RequestId = requestId });
        }

        /// <summary>Requests a reviewer must decide on. requestType null = all types.</summary>
        public async Task<List<RequestOverview>> GetAssignedRequestsAsync(int reviewerId, string? requestType)
        {
            var sql = $@"
                SELECT {OverviewColumns}
                  FROM v_request_overview
                 WHERE assigned_reviewer_id = @ReviewerId
                   AND (@RequestType IS NULL OR request_type = @RequestType)
                 ORDER BY submitted_at DESC, request_id DESC";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<RequestOverview>(sql, new { ReviewerId = reviewerId, RequestType = requestType })).ToList();
        }

        /// <summary>Leave allowance (days x wage at submission) per leave request id.</summary>
        public async Task<Dictionary<int, decimal>> GetLeaveAllowancesAsync(int employeeId)
        {
            const string sql = @"
                SELECT leave_request_id AS Id, leave_allowance AS Allowance
                  FROM leave_requests
                 WHERE employee_id = @EmployeeId";

            using var connection = new MySqlConnection(_connectionString);
            var rows = await connection.QueryAsync<(int Id, decimal Allowance)>(sql, new { EmployeeId = employeeId });
            return rows.ToDictionary(r => r.Id, r => r.Allowance);
        }

        /// <summary>Numbers for the Manager dashboard. The team = active employees whose manager_id is this manager.</summary>
        public async Task<TeamStats> GetTeamStatsAsync(int managerId)
        {
            const string sql = @"
                SELECT
                  (SELECT COUNT(*) FROM employees
                    WHERE manager_id = @ManagerId AND employment_status = 'Active') AS TeamSize,

                  (SELECT COUNT(DISTINCT lr.employee_id) FROM leave_requests lr
                     JOIN employees e ON e.employee_id = lr.employee_id
                    WHERE e.manager_id = @ManagerId AND lr.status = 'Approved'
                      AND CURDATE() BETWEEN lr.start_date AND lr.end_date) AS OnLeaveToday,

                  (SELECT COUNT(DISTINCT u.employee_id) FROM undertime_requests u
                     JOIN employees e ON e.employee_id = u.employee_id
                    WHERE e.manager_id = @ManagerId AND u.status = 'Approved'
                      AND DATE(u.start_at) = CURDATE()) AS UndertimeToday,

                  (SELECT COALESCE(SUM(TIMESTAMPDIFF(MINUTE, o.start_at, o.end_at)), 0) / 60
                     FROM overtime_requests o
                     JOIN employees e ON e.employee_id = o.employee_id
                    WHERE e.manager_id = @ManagerId AND o.status = 'Approved'
                      AND YEAR(o.start_at) = YEAR(CURDATE())
                      AND MONTH(o.start_at) = MONTH(CURDATE())) AS OvertimeHoursThisMonth";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleAsync<TeamStats>(sql, new { ManagerId = managerId });
        }

        // =====================================================================
        // Writing: the requester
        // =====================================================================

        /// <summary>Saves a new Pending leave request. Returns its id.</summary>
        public async Task<int> InsertLeaveAsync(int employeeId, int leaveTypeId, DateTime startDate, DateTime endDate,
                                                decimal wagePerDay, string reason, int? reviewerId)
        {
            const string sql = @"
                INSERT INTO leave_requests
                       (employee_id, leave_type_id, balance_year, start_date, end_date,
                        wage_per_day_applied, reason, status, assigned_reviewer_id)
                VALUES (@EmployeeId, @LeaveTypeId, @Year, @StartDate, @EndDate,
                        @WagePerDay, @Reason, 'Pending', @ReviewerId);
                SELECT LAST_INSERT_ID();";

            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            using var transaction = await connection.BeginTransactionAsync();

            var id = await connection.ExecuteScalarAsync<int>(sql, new
            {
                EmployeeId = employeeId,
                LeaveTypeId = leaveTypeId,
                Year = startDate.Year,
                StartDate = startDate.Date,
                EndDate = endDate.Date,
                WagePerDay = wagePerDay,
                Reason = reason,
                ReviewerId = reviewerId
            }, transaction);

            // Audit: who the router picked (actor NULL = the system router).
            await AuditWriter.RecordRoutingAsync(connection, transaction, AuditEvents.RoutingAssigned, null, RequestTypes.Leave, id);

            await transaction.CommitAsync();
            return id;
        }

        /// <summary>
        /// Saves a new Pending leave request as one or more calendar-year segments, in one
        /// transaction. Each segment uses its own start year as the balance year; every
        /// segment after the first stores linked_leave_request_id = the first segment's id.
        /// Returns the new ids in segment order.
        /// </summary>
        public async Task<List<int>> InsertLeaveSegmentsAsync(int employeeId, int leaveTypeId, IReadOnlyList<Services.LeaveSegment> segments,
                                                              decimal wagePerDay, string reason, int? reviewerId,
                                                              StoredAttachment? attachment = null)
        {
            const string sql = @"
                INSERT INTO leave_requests
                       (employee_id, leave_type_id, balance_year, start_date, end_date,
                        wage_per_day_applied, reason, status, assigned_reviewer_id, linked_leave_request_id)
                VALUES (@EmployeeId, @LeaveTypeId, @Year, @StartDate, @EndDate,
                        @WagePerDay, @Reason, 'Pending', @ReviewerId, @LinkedId);
                SELECT LAST_INSERT_ID();";

            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            using var transaction = await connection.BeginTransactionAsync();

            var ids = new List<int>();
            foreach (var segment in segments)
            {
                ids.Add(await connection.ExecuteScalarAsync<int>(sql, new
                {
                    EmployeeId = employeeId,
                    LeaveTypeId = leaveTypeId,
                    Year = segment.Start.Year,
                    StartDate = segment.Start.Date,
                    EndDate = segment.End.Date,
                    WagePerDay = wagePerDay,
                    Reason = reason,
                    ReviewerId = reviewerId,
                    LinkedId = ids.Count == 0 ? (int?)null : ids[0]
                }, transaction));
            }

            // The file belongs to the first segment; the others link to it.
            if (attachment != null)
                await AttachmentRepository.InsertAsync(connection, transaction, ids[0], attachment);

            await transaction.CommitAsync();
            return ids;
        }

        /// <summary>Saves a new Pending overtime or undertime request. Returns its id.</summary>
        public async Task<int> InsertTimeRequestAsync(string requestType, int employeeId, DateTime startAt, DateTime endAt,
                                                      string reason, int? reviewerId)
        {
            var (table, _) = TableFor(requestType);
            var sql = $@"
                INSERT INTO {table} (employee_id, start_at, end_at, reason, status, assigned_reviewer_id)
                VALUES (@EmployeeId, @StartAt, @EndAt, @Reason, 'Pending', @ReviewerId);
                SELECT LAST_INSERT_ID();";

            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            using var transaction = await connection.BeginTransactionAsync();

            var id = await connection.ExecuteScalarAsync<int>(sql, new
            {
                EmployeeId = employeeId,
                StartAt = startAt,
                EndAt = endAt,
                Reason = reason,
                ReviewerId = reviewerId
            }, transaction);

            // Audit: who the router picked (actor NULL = the system router).
            await AuditWriter.RecordRoutingAsync(connection, transaction, AuditEvents.RoutingAssigned, null, requestType, id);

            await transaction.CommitAsync();
            return id;
        }

        /// <summary>Changes a Pending leave request of this employee. Returns rows changed (0 or 1).</summary>
        public async Task<int> UpdateLeaveAsync(int requestId, int employeeId, int leaveTypeId,
                                                DateTime startDate, DateTime endDate, string reason)
        {
            const string sql = @"
                UPDATE leave_requests
                   SET leave_type_id = @LeaveTypeId,
                       balance_year  = @Year,
                       start_date    = @StartDate,
                       end_date      = @EndDate,
                       reason        = @Reason
                 WHERE leave_request_id = @RequestId
                   AND employee_id = @EmployeeId
                   AND status = 'Pending'";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.ExecuteAsync(sql, new
            {
                RequestId = requestId,
                EmployeeId = employeeId,
                LeaveTypeId = leaveTypeId,
                Year = startDate.Year,
                StartDate = startDate.Date,
                EndDate = endDate.Date,
                Reason = reason
            });
        }

        /// <summary>Changes a Pending overtime / undertime request of this employee. Returns rows changed.</summary>
        public async Task<int> UpdateTimeRequestAsync(string requestType, int requestId, int employeeId,
                                                      DateTime startAt, DateTime endAt, string reason)
        {
            var (table, idColumn) = TableFor(requestType);
            var sql = $@"
                UPDATE {table}
                   SET start_at = @StartAt,
                       end_at   = @EndAt,
                       reason   = @Reason
                 WHERE {idColumn} = @RequestId
                   AND employee_id = @EmployeeId
                   AND status = 'Pending'";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.ExecuteAsync(sql, new
            {
                RequestId = requestId,
                EmployeeId = employeeId,
                StartAt = startAt,
                EndAt = endAt,
                Reason = reason
            });
        }

        /// <summary>Deletes a Pending request of this employee. Returns rows deleted (0 or 1).</summary>
        public async Task<int> DeleteAsync(string requestType, int requestId, int employeeId)
        {
            var (table, idColumn) = TableFor(requestType);
            var sql = $@"
                DELETE FROM {table}
                 WHERE {idColumn} = @RequestId
                   AND employee_id = @EmployeeId
                   AND status = 'Pending'";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.ExecuteAsync(sql, new { RequestId = requestId, EmployeeId = employeeId });
        }

        // =====================================================================
        // Writing: the reviewer
        // =====================================================================

        /// <summary>
        /// Saves an Approved / Rejected decision on a Pending request assigned to
        /// this reviewer. Returns rows changed (0 = someone decided it already).
        /// </summary>
        public async Task<int> DecideAsync(string requestType, int requestId, int reviewerId, string status, string? remarks)
        {
            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            using var transaction = await connection.BeginTransactionAsync();

            var changed = await connection.ExecuteAsync(DecideSql(requestType),
                new { RequestId = requestId, ReviewerId = reviewerId, Status = status, Remarks = remarks }, transaction);

            // Audit: only when this call really decided the request (0 rows = someone decided it first).
            if (changed == 1)
                await AuditWriter.RecordDecisionAsync(connection, transaction, reviewerId, requestType, requestId, status, remarks);

            await transaction.CommitAsync();
            return changed;
        }

        private static string DecideSql(string requestType)
        {
            var (table, idColumn) = TableFor(requestType);
            return $@"
                UPDATE {table}
                   SET status         = @Status,
                       reviewed_by    = @ReviewerId,
                       reviewed_at    = NOW(),
                       review_remarks = @Remarks
                 WHERE {idColumn} = @RequestId
                   AND assigned_reviewer_id = @ReviewerId
                   AND status = 'Pending'";
        }

        public enum LeaveApproval { Approved, NotEnoughCredits, NoLongerPending }

        /// <summary>
        /// Approves a leave request only if the employee still has enough credits
        /// (rule R7). Runs in one transaction: the balance row is locked first
        /// (SELECT ... FOR UPDATE), so two approvals that use the same balance run
        /// one after the other and can never spend the same days twice.
        /// </summary>
        public async Task<LeaveApproval> ApproveLeaveAsync(RequestOverview request, int reviewerId, string? remarks)
        {
            const string lockBalanceSql = @"
                SELECT entitlement_days + carryover_days + adjustment_days
                  FROM employee_leave_balances
                 WHERE employee_id = @EmployeeId AND leave_type_id = @LeaveTypeId AND balance_year = @Year
                   FOR UPDATE";

            const string usedDaysSql = @"
                SELECT COALESCE(SUM(requested_days), 0)
                  FROM leave_requests
                 WHERE employee_id = @EmployeeId AND leave_type_id = @LeaveTypeId AND balance_year = @Year
                   AND status = 'Approved'";

            var balanceKey = new { EmployeeId = request.RequesterId, LeaveTypeId = request.LeaveTypeId, Year = request.StartAt.Year };

            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            using var transaction = await connection.BeginTransactionAsync();

            var totalDays = await connection.ExecuteScalarAsync<long?>(lockBalanceSql, balanceKey, transaction);
            var usedDays = await connection.ExecuteScalarAsync<long>(usedDaysSql, balanceKey, transaction);

            if (totalDays == null || usedDays + (request.RequestedDays ?? 0) > totalDays)
            {
                await transaction.RollbackAsync();
                return LeaveApproval.NotEnoughCredits;
            }

            var changed = await connection.ExecuteAsync(DecideSql(RequestTypes.Leave),
                new { RequestId = request.RequestId, ReviewerId = reviewerId, Status = "Approved", Remarks = remarks },
                transaction);

            if (changed == 1)
                await AuditWriter.RecordDecisionAsync(connection, transaction, reviewerId, RequestTypes.Leave, request.RequestId, "Approved", remarks);

            await transaction.CommitAsync();
            return changed == 1 ? LeaveApproval.Approved : LeaveApproval.NoLongerPending;
        }
    }
}
