using System.Data;
using System.Text.Json;
using Dapper;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Data
{
    /// <summary>One row to append to audit_events.</summary>
    public record AuditEntry(int? ActorId, string EventType, string EntityType, string EntityId,
                             string? OldValues, string? NewValues, string? Reason);

    /// <summary>
    /// The event names written to audit_events.event_type ("group.what"). The part before the dot is the group:
    /// the Audit Log page sorts events into its tabs by that group (see AuditCategories).
    /// </summary>
    public static class AuditEvents
    {
        public const string DecisionApproved = "decision.approved";
        public const string DecisionRejected = "decision.rejected";

        public const string RoutingAssigned = "routing.assigned";       // a request was filed and the router picked its reviewer
        public const string RoutingClaimed = "routing.claimed";         // an HR Admin claimed an unassigned request
        public const string RoutingReassigned = "routing.reassigned";   // coverage changed and Pending requests were re-routed

        public const string CoverageFallbackChanged = "coverage.fallback_changed";
        public const string DepartmentCreated = "coverage.department_created";
        public const string DepartmentUpdated = "coverage.department_updated";
        public const string DepartmentActivated = "coverage.department_activated";
        public const string DepartmentDeactivated = "coverage.department_deactivated";
        public const string ManagerAway = "coverage.manager_away";             // a Manager was marked unavailable for review
        public const string ManagerAvailable = "coverage.manager_available";   // ... and back

        public const string AccountCreated = "account.created";
        public const string AccountUpdated = "account.updated";
        public const string AccountActivated = "account.activated";
        public const string AccountDeactivated = "account.deactivated";
        public const string RoleChanged = "role.changed";
        public const string AccountPasswordChanged = "account.password_changed";   // the owner changed their own password
        public const string AccountPasswordReset = "account.password_reset";       // an administrator reset someone's password

        public const string LeaveTypeCreated = "leave_type.created";
        public const string LeaveTypeUpdated = "leave_type.updated";
        public const string LeaveTypeActivated = "leave_type.activated";
        public const string LeaveTypeDeactivated = "leave_type.deactivated";

        public const string BalanceUpdated = "balance.updated";   // HR changed entitlement / carryover / adjustment of one balance
        public const string BalancesCreated = "balance.created";  // HR created the missing balances of a year
    }

    /// <summary>
    /// The ONLY place that appends to audit_events (apart from the coverage change, which writes its own rows in
    /// AdminCoverageRepository). Every method takes the connection AND the transaction of the change it describes,
    /// so the change and its audit entry are saved together or not at all (workflow sections 8 and 9).
    ///
    /// Two rules for everything written here:
    ///   1. Never a credential: no password, no password hash, no token. The snapshots below list their columns
    ///      one by one, so a new column added to a table later can never leak into the log by accident.
    ///   2. Append only: this class has no UPDATE and no DELETE, and neither does any other code in the application.
    /// </summary>
    public static class AuditWriter
    {
        public static string EntityTypeFor(string requestType) => requestType switch
        {
            RequestTypes.Leave => "leave_request",
            RequestTypes.Overtime => "overtime_request",
            RequestTypes.Undertime => "undertime_request",
            _ => throw new ArgumentException("Unknown request type: " + requestType)
        };

        public static string Json(object value) => JsonSerializer.Serialize(value);

        // ------------------------------------------------------------------
        // SQL (public so the tests can run exactly this text)
        // ------------------------------------------------------------------

        public const string InsertSql = @"
            INSERT INTO audit_events
                (actor_employee_id, event_type, entity_type, entity_id, old_values, new_values, reason)
            VALUES (@ActorId, @EventType, @EntityType, @EntityId, @OldValues, @NewValues, @Reason)";

        /// <summary>The profile of one employee as the Audit Log shows it. No credentials.</summary>
        public const string EmployeeSnapshotSql = @"
            SELECT JSON_OBJECT(
                       'employeeNo', e.employee_no,
                       'name', CONCAT(e.first_name, ' ', e.last_name),
                       'email', e.email,
                       'jobTitle', e.job_title,
                       'accessRole', e.access_role,
                       'department', d.department_name,
                       'manager', CONCAT(m.first_name, ' ', m.last_name),
                       'wagePerDay', e.wage_per_day,
                       'employmentType', e.employment_type,
                       'hireDate', e.hire_date,
                       'employmentStatus', e.employment_status,
                       'accountStatus', ua.account_status)
              FROM employees e
              JOIN departments d ON d.department_id = e.department_id
              LEFT JOIN employees m ON m.employee_id = e.manager_id
              LEFT JOIN user_accounts ua ON ua.employee_id = e.employee_id
             WHERE e.employee_id = @EmployeeId";

        public const string LeaveTypeSnapshotSql = @"
            SELECT JSON_OBJECT(
                       'name', leave_type_name,
                       'description', description,
                       'isPaid', is_paid,
                       'entitlementDays', default_entitlement_days,
                       'maxCarryoverDays', max_carryover_days,
                       'allowAdjustments', allow_adjustments,
                       'isActive', is_active)
              FROM leave_types
             WHERE leave_type_id = @LeaveTypeId";

        /// <summary>One leave balance (employee x type x year). Days only: never a wage or allowance.</summary>
        public const string LeaveBalanceSnapshotSql = @"
            SELECT JSON_OBJECT(
                       'employee', CONCAT(e.first_name, ' ', e.last_name),
                       'employeeNo', e.employee_no,
                       'leaveType', lt.leave_type_name,
                       'year', b.balance_year,
                       'entitlement', b.entitlement_days,
                       'carryover', b.carryover_days,
                       'adjustment', b.adjustment_days)
              FROM employee_leave_balances b
              JOIN employees e ON e.employee_id = b.employee_id
              JOIN leave_types lt ON lt.leave_type_id = b.leave_type_id
             WHERE b.employee_id = @EmployeeId AND b.leave_type_id = @LeaveTypeId AND b.balance_year = @Year";

        /// <summary>
        /// The decision on a request. Written AFTER the UPDATE, inside the same transaction, from v_request_overview,
        /// so it carries who the request belonged to and what it asked for at the moment it was decided.
        /// </summary>
        public const string DecisionSql = @"
            INSERT INTO audit_events
                (actor_employee_id, event_type, entity_type, entity_id, old_values, new_values, reason)
            SELECT @ActorId, @EventType, @EntityType, CAST(v.request_id AS CHAR),
                   JSON_OBJECT('status', 'Pending'),
                   JSON_OBJECT('status', v.status,
                               'requestType', v.request_type,
                               'requesterId', v.requester_id,
                               'requester', v.requester_name,
                               'requesterRole', v.requester_role,
                               'leaveType', v.leave_type_name,
                               'days', v.requested_days,
                               'minutes', v.requested_minutes),
                   @Reason
              FROM v_request_overview v
             WHERE v.request_type = @RequestType AND v.request_id = @RequestId";

        /// <summary>
        /// Who a request was routed to (filing: ActorId NULL = the router; claiming: the HR Admin who claimed it).
        /// </summary>
        public const string RoutingSql = @"
            INSERT INTO audit_events
                (actor_employee_id, event_type, entity_type, entity_id, old_values, new_values, reason)
            SELECT @ActorId, @EventType, @EntityType, CAST(v.request_id AS CHAR),
                   @OldValues,
                   JSON_OBJECT('assignedReviewerId', v.assigned_reviewer_id,
                               'assignedReviewer', v.assigned_reviewer_name,
                               'requestType', v.request_type,
                               'requesterId', v.requester_id,
                               'requester', v.requester_name,
                               'requesterRole', v.requester_role,
                               'department', d.department_name),
                   NULL
              FROM v_request_overview v
              JOIN employees e ON e.employee_id = v.requester_id
              JOIN departments d ON d.department_id = e.department_id
             WHERE v.request_type = @RequestType AND v.request_id = @RequestId";

        // ------------------------------------------------------------------
        // Writing
        // ------------------------------------------------------------------

        public static Task AddAsync(IDbConnection connection, IDbTransaction? transaction, AuditEntry entry) =>
            connection.ExecuteAsync(InsertSql, entry, transaction);

        public static Task<string?> EmployeeSnapshotAsync(IDbConnection connection, IDbTransaction? transaction, int employeeId) =>
            connection.ExecuteScalarAsync<string?>(EmployeeSnapshotSql, new { EmployeeId = employeeId }, transaction);

        public static Task<string?> LeaveTypeSnapshotAsync(IDbConnection connection, IDbTransaction? transaction, int leaveTypeId) =>
            connection.ExecuteScalarAsync<string?>(LeaveTypeSnapshotSql, new { LeaveTypeId = leaveTypeId }, transaction);

        public static Task<string?> LeaveBalanceSnapshotAsync(IDbConnection connection, IDbTransaction? transaction,
                                                              int employeeId, int leaveTypeId, int year) =>
            connection.ExecuteScalarAsync<string?>(LeaveBalanceSnapshotSql,
                new { EmployeeId = employeeId, LeaveTypeId = leaveTypeId, Year = year }, transaction);

        /// <summary>Call after the decision UPDATE changed one row. status is "Approved" or "Rejected".</summary>
        public static Task RecordDecisionAsync(IDbConnection connection, IDbTransaction? transaction, int actorId,
                                               string requestType, int requestId, string status, string? remarks) =>
            connection.ExecuteAsync(DecisionSql, new
            {
                ActorId = actorId,
                EventType = status == "Approved" ? AuditEvents.DecisionApproved : AuditEvents.DecisionRejected,
                EntityType = EntityTypeFor(requestType),
                RequestType = requestType,
                RequestId = requestId,
                Reason = remarks
            }, transaction);

        /// <summary>Call after the request row was inserted (assigned, actor NULL) or claimed (claimed, the Admin).</summary>
        public static Task RecordRoutingAsync(IDbConnection connection, IDbTransaction? transaction, string eventType,
                                              int? actorId, string requestType, int requestId) =>
            connection.ExecuteAsync(RoutingSql, new
            {
                ActorId = actorId,
                EventType = eventType,
                EntityType = EntityTypeFor(requestType),
                RequestType = requestType,
                RequestId = requestId,
                OldValues = eventType == AuditEvents.RoutingClaimed ? Json(new { assignedReviewerId = (int?)null }) : null
            }, transaction);
    }
}
