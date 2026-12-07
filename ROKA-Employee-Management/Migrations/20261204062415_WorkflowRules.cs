using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace ROKA_Employee_Management.Migrations;
// ROKA-specific extension to the lab: EF cannot infer procedures, triggers or views.
// These definitions are frozen here so future edits to legacy SQL cannot change this migration.
public partial class WorkflowRules : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
            migrationBuilder.Sql(@"CREATE PROCEDURE sp_assert_requester_active(IN p_employee_id INT)
    READS SQL DATA
BEGIN
    DECLARE v_status VARCHAR(10) DEFAULT NULL;
    DECLARE v_active_accounts INT DEFAULT 0;

    SELECT e.employment_status,
           (SELECT COUNT(*) FROM user_accounts ua
             WHERE ua.employee_id = e.employee_id AND ua.account_status = 'Active')
      INTO v_status, v_active_accounts
      FROM employees e
     WHERE e.employee_id = p_employee_id;

    IF v_status IS NULL THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Requester does not exist.';
    END IF;
    IF v_status <> 'Active' OR v_active_accounts = 0 THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Requester employee record and login account must both be Active.';
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE PROCEDURE sp_assert_reviewer_allowed(IN p_requester_id INT, IN p_reviewer_id INT)
    READS SQL DATA
BEGIN
    DECLARE v_req_role VARCHAR(20) DEFAULT NULL;
    DECLARE v_req_manager INT DEFAULT NULL;
    DECLARE v_req_fallback INT DEFAULT NULL;
    DECLARE v_rev_role VARCHAR(20) DEFAULT NULL;
    DECLARE v_rev_status VARCHAR(10) DEFAULT NULL;
    DECLARE v_rev_available BOOLEAN DEFAULT FALSE;
    DECLARE v_rev_active_accounts INT DEFAULT 0;

    IF p_reviewer_id = p_requester_id THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'A requester cannot review their own request.';
    END IF;

    SELECT e.access_role, e.manager_id, d.fallback_manager_id
      INTO v_req_role, v_req_manager, v_req_fallback
      FROM employees e
      JOIN departments d ON d.department_id = e.department_id
     WHERE e.employee_id = p_requester_id;

    SELECT e.access_role, e.employment_status, e.review_available,
           (SELECT COUNT(*) FROM user_accounts ua
             WHERE ua.employee_id = e.employee_id AND ua.account_status = 'Active')
      INTO v_rev_role, v_rev_status, v_rev_available, v_rev_active_accounts
      FROM employees e
     WHERE e.employee_id = p_reviewer_id;

    IF v_rev_role IS NULL THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Reviewer does not exist.';
    END IF;
    IF v_rev_status <> 'Active' OR v_rev_active_accounts = 0 THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Reviewer employee record and login account must both be Active.';
    END IF;
    IF NOT v_rev_available THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Reviewer is marked unavailable for review.';
    END IF;
    IF v_rev_role NOT IN ('Manager', 'Admin', 'Super Admin') THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Only a Manager, Admin or Super Admin can review requests.';
    END IF;
    IF v_rev_role = 'Manager' THEN
        IF v_req_role <> 'Employee' THEN
            SIGNAL SQLSTATE '45000'
                SET MESSAGE_TEXT = 'Manager, Admin and Super Admin requests must be reviewed by an Admin or Super Admin.';
        END IF;
        IF NOT (p_reviewer_id <=> v_req_manager OR p_reviewer_id <=> v_req_fallback) THEN
            SIGNAL SQLSTATE '45000'
                SET MESSAGE_TEXT = 'Manager is neither the direct manager nor the team fallback manager of the requester.';
        END IF;
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE PROCEDURE sp_assert_pending_edit(IN p_old_status VARCHAR(10), IN p_review_unchanged BOOLEAN)
    NO SQL
BEGIN
    IF p_old_status <> 'Pending' THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Only Pending requests can be edited. Approved and Rejected requests are read-only.';
    END IF;
    IF NOT p_review_unchanged THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Edit the request details and record a review assignment or decision in separate updates.';
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE PROCEDURE sp_assert_review_update(
    IN p_requester_id INT,
    IN p_old_status VARCHAR(10),
    IN p_new_status VARCHAR(10),
    IN p_old_assigned INT,
    IN p_new_assigned INT,
    IN p_reviewed_by INT)
    READS SQL DATA
BEGIN
    IF p_old_status <> 'Pending' THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Finalized requests are read-only. Cancellation or reversal needs a separate workflow.';
    END IF;
    IF p_new_assigned IS NOT NULL AND NOT (p_new_assigned <=> p_old_assigned) THEN
        CALL sp_assert_reviewer_allowed(p_requester_id, p_new_assigned);
    END IF;
    IF p_new_status <> 'Pending' THEN
        IF NOT (p_reviewed_by <=> p_new_assigned) THEN
            SIGNAL SQLSTATE '45000'
                SET MESSAGE_TEXT = 'The deciding reviewer must be the assigned reviewer (an Admin claims by assigning themself in the same update).';
        END IF;
        CALL sp_assert_reviewer_allowed(p_requester_id, p_reviewed_by);
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE PROCEDURE sp_apply_approved_days(
    IN p_employee_id INT,
    IN p_leave_type_id INT,
    IN p_balance_year SMALLINT,
    IN p_delta INT)
    MODIFIES SQL DATA
BEGIN
    DECLARE v_credits INT DEFAULT NULL;
    DECLARE v_approved INT DEFAULT 0;
    DECLARE EXIT HANDLER FOR SQLEXCEPTION
    BEGIN
        SET @roka_balance_sync = NULL;
        RESIGNAL;
    END;

    IF p_delta <> 0 THEN
        SELECT entitlement_days + carryover_days + adjustment_days, approved_days
          INTO v_credits, v_approved
          FROM employee_leave_balances
         WHERE employee_id = p_employee_id
           AND leave_type_id = p_leave_type_id
           AND balance_year = p_balance_year
           FOR UPDATE;

        IF v_credits IS NULL THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Leave balance record not found.';
        END IF;
        IF p_delta > 0 AND v_approved + p_delta > v_credits THEN
            SIGNAL SQLSTATE '45000'
                SET MESSAGE_TEXT = 'Insufficient remaining leave credits. The request stays Pending.';
        END IF;

        SET @roka_balance_sync = 1;
        UPDATE employee_leave_balances
           SET approved_days = approved_days + p_delta
         WHERE employee_id = p_employee_id
           AND leave_type_id = p_leave_type_id
           AND balance_year = p_balance_year;
        SET @roka_balance_sync = NULL;
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_employees_bi BEFORE INSERT ON employees
FOR EACH ROW
BEGIN
    IF NEW.manager_id IS NOT NULL AND NEW.manager_id = NEW.employee_id THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'An employee cannot report to themself.';
    END IF;
    IF NEW.access_role = 'Super Admin' AND COALESCE(@roka_controlled_setup, 0) <> 1 THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'A Super Admin can only be created during controlled initial setup.';
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_employees_bu BEFORE UPDATE ON employees
FOR EACH ROW
BEGIN
    DECLARE v_current INT;
    DECLARE v_depth INT DEFAULT 0;

    IF NEW.employee_id <> OLD.employee_id THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'employee_id cannot be changed.';
    END IF;

    IF NEW.manager_id IS NOT NULL AND NOT (NEW.manager_id <=> OLD.manager_id) THEN
        SET v_current = NEW.manager_id;
        WHILE v_current IS NOT NULL DO
            IF v_current = NEW.employee_id THEN
                SIGNAL SQLSTATE '45000'
                    SET MESSAGE_TEXT = 'This manager assignment would create a reporting cycle.';
            END IF;
            SET v_depth = v_depth + 1;
            IF v_depth > 1000 THEN
                SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Reporting chain is too deep.';
            END IF;
            SET @roka_next_manager = NULL;
            SELECT manager_id INTO @roka_next_manager FROM employees WHERE employee_id = v_current;
            SET v_current = @roka_next_manager;
        END WHILE;
    END IF;

    IF COALESCE(@roka_controlled_setup, 0) <> 1
       AND (OLD.access_role = 'Super Admin' OR NEW.access_role = 'Super Admin')
       AND (NEW.access_role <> OLD.access_role OR NEW.employment_status <> OLD.employment_status) THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Routine administration cannot create, promote, demote or deactivate a Super Admin.';
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_balances_bi BEFORE INSERT ON employee_leave_balances
FOR EACH ROW
BEGIN
    IF NEW.approved_days <> 0 THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'approved_days starts at 0 and is maintained by leave request approvals.';
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_balances_bu BEFORE UPDATE ON employee_leave_balances
FOR EACH ROW
BEGIN
    IF NEW.employee_id <> OLD.employee_id
       OR NEW.leave_type_id <> OLD.leave_type_id
       OR NEW.balance_year <> OLD.balance_year THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Leave balance keys cannot be changed.';
    END IF;

    IF NEW.approved_days <> OLD.approved_days AND COALESCE(@roka_balance_sync, 0) <> 1 THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'approved_days is maintained by leave request approvals and cannot be edited.';
    END IF;

    IF NEW.entitlement_days + NEW.carryover_days + NEW.adjustment_days < NEW.approved_days THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Credit change would make remaining leave credits negative.';
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_leave_requests_bi BEFORE INSERT ON leave_requests
FOR EACH ROW
BEGIN
    DECLARE v_wage DECIMAL(12,2) DEFAULT NULL;
    DECLARE v_type_active BOOLEAN DEFAULT FALSE;
    DECLARE v_prev_employee INT DEFAULT NULL;
    DECLARE v_prev_type INT DEFAULT NULL;
    DECLARE v_prev_year SMALLINT DEFAULT NULL;
    DECLARE v_prev_end DATE DEFAULT NULL;

    IF COALESCE(@roka_controlled_setup, 0) <> 1 THEN
        CALL sp_assert_requester_active(NEW.employee_id);

        SELECT is_active INTO v_type_active FROM leave_types WHERE leave_type_id = NEW.leave_type_id;
        IF NOT v_type_active THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This leave type is not active.';
        END IF;

        IF NEW.status <> 'Pending' OR NEW.reviewed_by IS NOT NULL OR NEW.reviewed_at IS NOT NULL THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'New requests must be saved as Pending.';
        END IF;
        IF NEW.assigned_reviewer_id IS NOT NULL THEN
            CALL sp_assert_reviewer_allowed(NEW.employee_id, NEW.assigned_reviewer_id);
        END IF;

        -- Snapshot the current daily wage; later wage edits do not change it.
        SELECT wage_per_day INTO v_wage FROM employees WHERE employee_id = NEW.employee_id;
        SET NEW.wage_per_day_applied = v_wage;
    END IF;

    IF NEW.continues_leave_request_id IS NOT NULL THEN
        SELECT employee_id, leave_type_id, balance_year, end_date
          INTO v_prev_employee, v_prev_type, v_prev_year, v_prev_end
          FROM leave_requests
         WHERE leave_request_id = NEW.continues_leave_request_id;

        IF NOT (v_prev_employee <=> NEW.employee_id
                AND v_prev_type <=> NEW.leave_type_id
                AND v_prev_year <=> NEW.balance_year - 1
                AND v_prev_end <=> NEW.start_date - INTERVAL 1 DAY) THEN
            SIGNAL SQLSTATE '45000'
                SET MESSAGE_TEXT = 'A continuation must match employee and leave type, start on 1 January, and follow a segment ending 31 December.';
        END IF;
    END IF;

    -- Only controlled setup can insert an already Approved (legacy) request.
    IF NEW.status = 'Approved' THEN
        CALL sp_apply_approved_days(NEW.employee_id, NEW.leave_type_id, NEW.balance_year,
                                    DATEDIFF(NEW.end_date, NEW.start_date) + 1);
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_leave_requests_bu BEFORE UPDATE ON leave_requests
FOR EACH ROW
BEGIN
    DECLARE v_old_days INT DEFAULT 0;
    DECLARE v_new_days INT DEFAULT 0;
    DECLARE v_type_active BOOLEAN DEFAULT FALSE;

    IF COALESCE(@roka_controlled_setup, 0) <> 1 THEN
        IF NOT (NEW.leave_request_id <=> OLD.leave_request_id
                AND NEW.employee_id <=> OLD.employee_id
                AND NEW.wage_per_day_applied <=> OLD.wage_per_day_applied
                AND NEW.submitted_at <=> OLD.submitted_at
                AND NEW.continues_leave_request_id <=> OLD.continues_leave_request_id) THEN
            SIGNAL SQLSTATE '45000'
                SET MESSAGE_TEXT = 'The requester, submission time, wage snapshot and year-end segment link cannot be changed.';
        END IF;

        IF NOT (NEW.leave_type_id <=> OLD.leave_type_id
                AND NEW.balance_year <=> OLD.balance_year
                AND NEW.start_date <=> OLD.start_date
                AND NEW.end_date <=> OLD.end_date
                AND CAST(NEW.reason AS BINARY) <=> CAST(OLD.reason AS BINARY)) THEN
            -- R3: the requester edits a Pending request.
            CALL sp_assert_pending_edit(OLD.status,
                NEW.status <=> OLD.status
                AND NEW.assigned_reviewer_id <=> OLD.assigned_reviewer_id
                AND NEW.reviewed_by <=> OLD.reviewed_by
                AND NEW.reviewed_at <=> OLD.reviewed_at
                AND CAST(NEW.review_remarks AS BINARY) <=> CAST(OLD.review_remarks AS BINARY));
            CALL sp_assert_requester_active(NEW.employee_id);

            IF NOT (NEW.leave_type_id <=> OLD.leave_type_id) THEN
                SELECT is_active INTO v_type_active FROM leave_types WHERE leave_type_id = NEW.leave_type_id;
                IF NOT v_type_active THEN
                    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'This leave type is not active.';
                END IF;
            END IF;

            IF NOT EXISTS (SELECT 1 FROM employee_leave_balances
                            WHERE employee_id = NEW.employee_id
                              AND leave_type_id = NEW.leave_type_id
                              AND balance_year = NEW.balance_year) THEN
                SIGNAL SQLSTATE '45000'
                    SET MESSAGE_TEXT = 'No leave balance exists for this leave type and year.';
            END IF;

            -- Keep year-end segments joined (R1).
            IF OLD.continues_leave_request_id IS NOT NULL
               AND NOT (NEW.leave_type_id <=> OLD.leave_type_id AND NEW.start_date <=> OLD.start_date) THEN
                SIGNAL SQLSTATE '45000'
                    SET MESSAGE_TEXT = 'This request continues a leave from the previous year, so its leave type and start date cannot be changed.';
            END IF;
            IF NOT (NEW.leave_type_id <=> OLD.leave_type_id AND NEW.end_date <=> OLD.end_date)
               AND EXISTS (SELECT 1 FROM leave_requests
                            WHERE continues_leave_request_id = OLD.leave_request_id) THEN
                SIGNAL SQLSTATE '45000'
                    SET MESSAGE_TEXT = 'This request continues into the next year, so its leave type and end date cannot be changed.';
            END IF;
        ELSE
            CALL sp_assert_review_update(NEW.employee_id, OLD.status, NEW.status,
                                         OLD.assigned_reviewer_id, NEW.assigned_reviewer_id,
                                         NEW.reviewed_by);
        END IF;
    END IF;

    -- Keep approved_days in step. Outside controlled setup this only ever
    -- runs for Pending -> Approved: edits need Pending before and after, and
    -- final rows are locked.
    IF OLD.status = 'Approved' THEN
        SET v_old_days = DATEDIFF(OLD.end_date, OLD.start_date) + 1;
    END IF;
    IF NEW.status = 'Approved' THEN
        SET v_new_days = DATEDIFF(NEW.end_date, NEW.start_date) + 1;
    END IF;

    IF NEW.employee_id = OLD.employee_id
       AND NEW.leave_type_id = OLD.leave_type_id
       AND NEW.balance_year = OLD.balance_year THEN
        CALL sp_apply_approved_days(NEW.employee_id, NEW.leave_type_id, NEW.balance_year,
                                    v_new_days - v_old_days);
    ELSE
        CALL sp_apply_approved_days(OLD.employee_id, OLD.leave_type_id, OLD.balance_year, -v_old_days);
        CALL sp_apply_approved_days(NEW.employee_id, NEW.leave_type_id, NEW.balance_year, v_new_days);
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_leave_requests_bd BEFORE DELETE ON leave_requests
FOR EACH ROW
BEGIN
    IF COALESCE(@roka_controlled_setup, 0) <> 1 THEN
        IF OLD.status <> 'Pending' THEN
            SIGNAL SQLSTATE '45000'
                SET MESSAGE_TEXT = 'Only Pending requests can be deleted. Approved and Rejected requests are retained.';
        END IF;
        IF EXISTS (SELECT 1 FROM leave_requests
                    WHERE continues_leave_request_id = OLD.leave_request_id) THEN
            SIGNAL SQLSTATE '45000'
                SET MESSAGE_TEXT = 'Delete the next-year continuation of this leave request first.';
        END IF;
    END IF;
    IF OLD.status = 'Approved' THEN
        CALL sp_apply_approved_days(OLD.employee_id, OLD.leave_type_id, OLD.balance_year,
                                    -(DATEDIFF(OLD.end_date, OLD.start_date) + 1));
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_overtime_requests_bi BEFORE INSERT ON overtime_requests
FOR EACH ROW
BEGIN
    IF COALESCE(@roka_controlled_setup, 0) <> 1 THEN
        CALL sp_assert_requester_active(NEW.employee_id);
        IF NEW.status <> 'Pending' OR NEW.reviewed_by IS NOT NULL OR NEW.reviewed_at IS NOT NULL THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'New requests must be saved as Pending.';
        END IF;
        IF NEW.assigned_reviewer_id IS NOT NULL THEN
            CALL sp_assert_reviewer_allowed(NEW.employee_id, NEW.assigned_reviewer_id);
        END IF;
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_overtime_requests_bu BEFORE UPDATE ON overtime_requests
FOR EACH ROW
BEGIN
    IF COALESCE(@roka_controlled_setup, 0) <> 1 THEN
        IF NOT (NEW.overtime_request_id <=> OLD.overtime_request_id
                AND NEW.employee_id <=> OLD.employee_id
                AND NEW.submitted_at <=> OLD.submitted_at) THEN
            SIGNAL SQLSTATE '45000'
                SET MESSAGE_TEXT = 'The requester and submission time cannot be changed.';
        END IF;

        IF NOT (NEW.start_at <=> OLD.start_at
                AND NEW.end_at <=> OLD.end_at
                AND CAST(NEW.reason AS BINARY) <=> CAST(OLD.reason AS BINARY)) THEN
            -- R3: the requester edits a Pending request.
            CALL sp_assert_pending_edit(OLD.status,
                NEW.status <=> OLD.status
                AND NEW.assigned_reviewer_id <=> OLD.assigned_reviewer_id
                AND NEW.reviewed_by <=> OLD.reviewed_by
                AND NEW.reviewed_at <=> OLD.reviewed_at
                AND CAST(NEW.review_remarks AS BINARY) <=> CAST(OLD.review_remarks AS BINARY));
            CALL sp_assert_requester_active(NEW.employee_id);
        ELSE
            CALL sp_assert_review_update(NEW.employee_id, OLD.status, NEW.status,
                                         OLD.assigned_reviewer_id, NEW.assigned_reviewer_id,
                                         NEW.reviewed_by);
        END IF;
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_overtime_requests_bd BEFORE DELETE ON overtime_requests
FOR EACH ROW
BEGIN
    IF COALESCE(@roka_controlled_setup, 0) <> 1 AND OLD.status <> 'Pending' THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Only Pending requests can be deleted. Approved and Rejected requests are retained.';
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_undertime_requests_bi BEFORE INSERT ON undertime_requests
FOR EACH ROW
BEGIN
    IF COALESCE(@roka_controlled_setup, 0) <> 1 THEN
        CALL sp_assert_requester_active(NEW.employee_id);
        IF NEW.status <> 'Pending' OR NEW.reviewed_by IS NOT NULL OR NEW.reviewed_at IS NOT NULL THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'New requests must be saved as Pending.';
        END IF;
        IF NEW.assigned_reviewer_id IS NOT NULL THEN
            CALL sp_assert_reviewer_allowed(NEW.employee_id, NEW.assigned_reviewer_id);
        END IF;
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_undertime_requests_bu BEFORE UPDATE ON undertime_requests
FOR EACH ROW
BEGIN
    IF COALESCE(@roka_controlled_setup, 0) <> 1 THEN
        IF NOT (NEW.undertime_request_id <=> OLD.undertime_request_id
                AND NEW.employee_id <=> OLD.employee_id
                AND NEW.submitted_at <=> OLD.submitted_at) THEN
            SIGNAL SQLSTATE '45000'
                SET MESSAGE_TEXT = 'The requester and submission time cannot be changed.';
        END IF;

        IF NOT (NEW.start_at <=> OLD.start_at
                AND NEW.end_at <=> OLD.end_at
                AND CAST(NEW.reason AS BINARY) <=> CAST(OLD.reason AS BINARY)) THEN
            -- R3: the requester edits a Pending request.
            CALL sp_assert_pending_edit(OLD.status,
                NEW.status <=> OLD.status
                AND NEW.assigned_reviewer_id <=> OLD.assigned_reviewer_id
                AND NEW.reviewed_by <=> OLD.reviewed_by
                AND NEW.reviewed_at <=> OLD.reviewed_at
                AND CAST(NEW.review_remarks AS BINARY) <=> CAST(OLD.review_remarks AS BINARY));
            CALL sp_assert_requester_active(NEW.employee_id);
        ELSE
            CALL sp_assert_review_update(NEW.employee_id, OLD.status, NEW.status,
                                         OLD.assigned_reviewer_id, NEW.assigned_reviewer_id,
                                         NEW.reviewed_by);
        END IF;
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_undertime_requests_bd BEFORE DELETE ON undertime_requests
FOR EACH ROW
BEGIN
    IF COALESCE(@roka_controlled_setup, 0) <> 1 AND OLD.status <> 'Pending' THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Only Pending requests can be deleted. Approved and Rejected requests are retained.';
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_user_accounts_bi BEFORE INSERT ON user_accounts
FOR EACH ROW
BEGIN
    IF COALESCE(@roka_controlled_setup, 0) <> 1
       AND EXISTS (SELECT 1 FROM employees
                    WHERE employee_id = NEW.employee_id AND access_role = 'Super Admin') THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'A Super Admin account can only be created during controlled initial setup.';
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_user_accounts_bu BEFORE UPDATE ON user_accounts
FOR EACH ROW
BEGIN
    IF COALESCE(@roka_controlled_setup, 0) <> 1 THEN
        IF NEW.employee_id <> OLD.employee_id THEN
            SIGNAL SQLSTATE '45000'
                SET MESSAGE_TEXT = 'A login account cannot be moved to another employee.';
        END IF;
        IF (NEW.account_status <> OLD.account_status
            OR CAST(NEW.login_email AS BINARY) <> CAST(OLD.login_email AS BINARY))
           AND EXISTS (SELECT 1 FROM employees
                        WHERE employee_id = OLD.employee_id AND access_role = 'Super Admin') THEN
            SIGNAL SQLSTATE '45000'
                SET MESSAGE_TEXT = 'Super Admin login email and account status can only change during controlled setup.';
        END IF;
    END IF;
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_audit_events_bu BEFORE UPDATE ON audit_events
FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Audit events are append-only.';
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE TRIGGER trg_audit_events_bd BEFORE DELETE ON audit_events
FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Audit events are append-only.';
END", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE VIEW v_employee_leave_balances AS
SELECT b.employee_id,
       b.leave_type_id,
       lt.leave_type_name,
       b.balance_year,
       b.entitlement_days,
       b.carryover_days,
       b.adjustment_days,
       b.entitlement_days + b.carryover_days + b.adjustment_days AS total_credit_days,
       b.approved_days,
       CAST(COALESCE(u.pending_days, 0) AS SIGNED) AS pending_days,
       b.entitlement_days + b.carryover_days + b.adjustment_days - b.approved_days AS remaining_days,
       CAST(COALESCE(u.approved_days, 0) AS SIGNED) AS approved_days_check
  FROM employee_leave_balances b
  JOIN leave_types lt ON lt.leave_type_id = b.leave_type_id
  LEFT JOIN (
        SELECT employee_id, leave_type_id, balance_year,
               SUM(CASE WHEN status = 'Approved' THEN requested_days ELSE 0 END) AS approved_days,
               SUM(CASE WHEN status = 'Pending'  THEN requested_days ELSE 0 END) AS pending_days
          FROM leave_requests
         GROUP BY employee_id, leave_type_id, balance_year
       ) u
    ON u.employee_id = b.employee_id
   AND u.leave_type_id = b.leave_type_id
   AND u.balance_year = b.balance_year;", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE VIEW v_overtime_request_durations AS
SELECT o.overtime_request_id,
       o.employee_id,
       o.start_at,
       o.end_at,
       DATE(o.start_at) AS work_date,
       TIMESTAMPDIFF(MINUTE, o.start_at, o.end_at) AS requested_minutes,
       TIMESTAMPDIFF(MINUTE, o.start_at, o.end_at) / 60 AS requested_hours,
       o.reason,
       o.status,
       o.submitted_at,
       o.assigned_reviewer_id,
       o.reviewed_by,
       o.reviewed_at,
       o.review_remarks
  FROM overtime_requests o;", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE VIEW v_undertime_request_durations AS
SELECT u.undertime_request_id,
       u.employee_id,
       u.start_at,
       u.end_at,
       DATE(u.start_at) AS work_date,
       TIMESTAMPDIFF(MINUTE, u.start_at, u.end_at) AS requested_minutes,
       TIMESTAMPDIFF(MINUTE, u.start_at, u.end_at) / 60 AS requested_hours,
       u.reason,
       u.status,
       u.submitted_at,
       u.assigned_reviewer_id,
       u.reviewed_by,
       u.reviewed_at,
       u.review_remarks
  FROM undertime_requests u;", suppressTransaction: true);

            migrationBuilder.Sql(@"CREATE VIEW v_request_overview AS
SELECT 'Leave' AS request_type,
       lr.leave_request_id AS request_id,
       lr.employee_id AS requester_id,
       CONCAT(e.first_name, ' ', e.last_name) AS requester_name,
       e.access_role AS requester_role,
       e.department_id AS requester_department_id,
       e.manager_id AS requester_manager_id,
       lt.leave_type_name,
       CAST(lr.start_date AS DATETIME) AS start_at,
       CAST(lr.end_date AS DATETIME) AS end_at,
       lr.requested_days,
       CAST(NULL AS SIGNED) AS requested_minutes,
       lr.reason,
       lr.status,
       lr.submitted_at,
       lr.assigned_reviewer_id,
       lr.reviewed_by,
       lr.reviewed_at,
       lr.review_remarks,
       lr.continues_leave_request_id
  FROM leave_requests lr
  JOIN employees e ON e.employee_id = lr.employee_id
  JOIN leave_types lt ON lt.leave_type_id = lr.leave_type_id
UNION ALL
SELECT 'Overtime',
       o.overtime_request_id,
       o.employee_id,
       CONCAT(e.first_name, ' ', e.last_name),
       e.access_role,
       e.department_id,
       e.manager_id,
       NULL,
       o.start_at,
       o.end_at,
       NULL,
       TIMESTAMPDIFF(MINUTE, o.start_at, o.end_at),
       o.reason,
       o.status,
       o.submitted_at,
       o.assigned_reviewer_id,
       o.reviewed_by,
       o.reviewed_at,
       o.review_remarks,
       NULL
  FROM overtime_requests o
  JOIN employees e ON e.employee_id = o.employee_id
UNION ALL
SELECT 'Undertime',
       u.undertime_request_id,
       u.employee_id,
       CONCAT(e.first_name, ' ', e.last_name),
       e.access_role,
       e.department_id,
       e.manager_id,
       NULL,
       u.start_at,
       u.end_at,
       NULL,
       TIMESTAMPDIFF(MINUTE, u.start_at, u.end_at),
       u.reason,
       u.status,
       u.submitted_at,
       u.assigned_reviewer_id,
       u.reviewed_by,
       u.reviewed_at,
       u.review_remarks,
       NULL
  FROM undertime_requests u
  JOIN employees e ON e.employee_id = u.employee_id;", suppressTransaction: true);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
            migrationBuilder.Sql("DROP VIEW IF EXISTS v_request_overview;", suppressTransaction: true);
            migrationBuilder.Sql("DROP VIEW IF EXISTS v_undertime_request_durations;", suppressTransaction: true);
            migrationBuilder.Sql("DROP VIEW IF EXISTS v_overtime_request_durations;", suppressTransaction: true);
            migrationBuilder.Sql("DROP VIEW IF EXISTS v_employee_leave_balances;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_audit_events_bd;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_audit_events_bu;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_user_accounts_bu;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_user_accounts_bi;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_undertime_requests_bd;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_undertime_requests_bu;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_undertime_requests_bi;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_overtime_requests_bd;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_overtime_requests_bu;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_overtime_requests_bi;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_leave_requests_bd;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_leave_requests_bu;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_leave_requests_bi;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_balances_bu;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_balances_bi;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_employees_bu;", suppressTransaction: true);
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_employees_bi;", suppressTransaction: true);
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS sp_apply_approved_days;", suppressTransaction: true);
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS sp_assert_review_update;", suppressTransaction: true);
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS sp_assert_pending_edit;", suppressTransaction: true);
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS sp_assert_reviewer_allowed;", suppressTransaction: true);
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS sp_assert_requester_active;", suppressTransaction: true);
    }
}