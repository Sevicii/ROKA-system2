-- LEGACY REFERENCE ONLY: new installations use EF Core Update-Database.
-- Do not run this script against the migration-managed database.
-- =============================================================================
-- Upgrade 001: requesters may edit or delete their own Pending requests (R3)
--
-- For a database created from an earlier roka_schema_mysql.sql, where every
-- submitted request was read-only and could not be deleted. A database created
-- from the current roka_schema_mysql.sql already has these changes; running
-- this script on it again is harmless.
--
-- Changes:
--   * new procedure sp_assert_pending_edit
--   * leave, overtime and undertime BEFORE UPDATE triggers allow detail edits
--     while the request is Pending (not combined with review changes)
--   * BEFORE DELETE triggers allow deleting Pending requests only; a leave
--     segment with a next-year continuation must be deleted after it
--
-- No table, column or data changes. Run it with an account that can create
-- triggers, in a quiet period (DROP/CREATE TRIGGER briefly locks each table).
-- =============================================================================

USE roka_employee_management;

DROP PROCEDURE IF EXISTS sp_assert_pending_edit;
DROP TRIGGER IF EXISTS trg_leave_requests_bu;
DROP TRIGGER IF EXISTS trg_leave_requests_bd;
DROP TRIGGER IF EXISTS trg_overtime_requests_bu;
DROP TRIGGER IF EXISTS trg_overtime_requests_bd;
DROP TRIGGER IF EXISTS trg_undertime_requests_bu;
DROP TRIGGER IF EXISTS trg_undertime_requests_bd;

DELIMITER $$

-- R3: shared checks for a requester editing their request's details.
-- p_review_unchanged is TRUE when status, assignment and review columns are
-- the same in OLD and NEW.
CREATE PROCEDURE sp_assert_pending_edit(IN p_old_status VARCHAR(10), IN p_review_unchanged BOOLEAN)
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
END$$

-- Leave requests: Pending edits, reviewer rules, credit check (R2-R4).
CREATE TRIGGER trg_leave_requests_bu BEFORE UPDATE ON leave_requests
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
END$$

CREATE TRIGGER trg_leave_requests_bd BEFORE DELETE ON leave_requests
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
END$$

CREATE TRIGGER trg_overtime_requests_bu BEFORE UPDATE ON overtime_requests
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
END$$

CREATE TRIGGER trg_overtime_requests_bd BEFORE DELETE ON overtime_requests
FOR EACH ROW
BEGIN
    IF COALESCE(@roka_controlled_setup, 0) <> 1 AND OLD.status <> 'Pending' THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Only Pending requests can be deleted. Approved and Rejected requests are retained.';
    END IF;
END$$

CREATE TRIGGER trg_undertime_requests_bu BEFORE UPDATE ON undertime_requests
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
END$$

CREATE TRIGGER trg_undertime_requests_bd BEFORE DELETE ON undertime_requests
FOR EACH ROW
BEGIN
    IF COALESCE(@roka_controlled_setup, 0) <> 1 AND OLD.status <> 'Pending' THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'Only Pending requests can be deleted. Approved and Rejected requests are retained.';
    END IF;
END$$

DELIMITER ;
