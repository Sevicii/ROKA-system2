-- LEGACY REFERENCE ONLY: new installations use EF Core Update-Database.
-- Do not run this script against the migration-managed database.
-- =============================================================================
-- ROKA Employee Leave, Overtime and Undertime Management System
-- Database schema - MySQL 8.0.16 or later (CHECK constraints are enforced)
--
-- Based on "Employee_Leave_and_Overtime_Database_Design" and revised to match
-- "New workflow Rokakaka". Changes from the original design:
--
--   R0  requested_days counts inclusive calendar days:
--       DATEDIFF(end_date, start_date) + 1. 26-27 Nov is 2 days.
--   R1  A leave request stays inside one calendar year. A span crossing
--       31 December is split into 30-31 Dec (that year) and 1 Jan onward
--       (next year); continues_leave_request_id links the second segment to
--       the first.
--   R2  The database itself refuses an approval or a credit edit that would
--       make remaining leave credits negative. employee_leave_balances keeps
--       approved_days, maintained only by the leave_requests triggers, so
--       approvals lock request -> balance and credit edits lock only the
--       balance row. No path locks balance -> requests, which removes the
--       approval/credit-edit deadlock.
--   R3  While a request is Pending its requester may edit the details (leave
--       type, dates or times, reason) or delete it. Approved and Rejected
--       requests are read-only and cannot be deleted. An edit cannot also
--       change the review fields, and the requester, submission time, wage
--       snapshot and year-end segment link never change. Linked year-end
--       segments keep their joining dates and leave type; delete the later
--       segment first. The database cannot see who is signed in: the
--       application must check the actor is the requester and write the
--       audit event (upgrade script: upgrade_001_pending_edit_delete.sql).
--   R4  Reviewer rules enforced on assignment and decision: Active employee and
--       account, review_available, Manager/Admin/Super Admin role, Manager only
--       for Employee requesters in direct-report or team-fallback scope,
--       personal Manager/Admin requests only to Admin or Super Admin, decider
--       must be the assigned (or claiming) reviewer, no self-review.
--   R5  New requests need an Active requester and account; new leave requests
--       need an active leave type. Overtime/undertime times are whole minutes.
--   R6  Super Admin role, employment status, login email and account status
--       change only in controlled setup mode.
--   R7  leave_types.default_entitlement_days for creating yearly balances.
--   R8  v_request_overview: one queue across leave, overtime and undertime
--       with no wage or allowance columns, for Manager screens and exports.
--   R9  Indexes for review queues, routing lookups and conflict checks.
--
-- CONTROLLED SETUP MODE
--   SET @roka_controlled_setup = 1;  ... ;  SET @roka_controlled_setup = NULL;
--   Use only for initial Super Admin provisioning and legacy data migration.
--   It bypasses the R3/R4/R5/R6 guards for that session. It never bypasses the
--   audit append-only rule, the reporting-cycle rule or the credit rule (R2).
--   This is protection against application mistakes, not a security boundary:
--   the application's database account should not be used to set it.
--
-- The application still owns: login/session, picking the route (direct
-- Manager, then fallback Manager, then Admin queue), re-routing, live
-- authorization of the logged-in actor, permission-safe screens, transactions
-- and writing audit_events.
-- =============================================================================

SET NAMES utf8mb4;

CREATE DATABASE IF NOT EXISTS roka_employee_management
    DEFAULT CHARACTER SET utf8mb4
    DEFAULT COLLATE utf8mb4_0900_ai_ci;

USE roka_employee_management;

-- -----------------------------------------------------------------------------
-- 1 Departments (each department acts as a team)
-- -----------------------------------------------------------------------------
CREATE TABLE departments (
    department_id        INT           NOT NULL AUTO_INCREMENT,
    department_name      VARCHAR(100)  NOT NULL,
    description          VARCHAR(255)  NULL,
    is_active            BOOLEAN       NOT NULL DEFAULT TRUE,
    fallback_manager_id  INT           NULL,     -- FK added after employees

    CONSTRAINT pk_departments PRIMARY KEY (department_id),
    CONSTRAINT uq_departments_name UNIQUE (department_name),
    CONSTRAINT ck_departments_name_nonblank CHECK (CHAR_LENGTH(TRIM(department_name)) > 0)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 2 Leave types
-- -----------------------------------------------------------------------------
CREATE TABLE leave_types (
    leave_type_id             INT           NOT NULL AUTO_INCREMENT,
    leave_type_name           VARCHAR(50)   NOT NULL,
    description               VARCHAR(255)  NULL,
    is_paid                   BOOLEAN       NOT NULL,              -- company policy, no default
    default_entitlement_days  INT           NOT NULL DEFAULT 0,    -- R7
    is_active                 BOOLEAN       NOT NULL DEFAULT TRUE,

    CONSTRAINT pk_leave_types PRIMARY KEY (leave_type_id),
    CONSTRAINT uq_leave_types_name UNIQUE (leave_type_name),
    CONSTRAINT ck_leave_types_name_nonblank CHECK (CHAR_LENGTH(TRIM(leave_type_name)) > 0),
    CONSTRAINT ck_leave_types_default_days CHECK (default_entitlement_days >= 0)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 3 Employees
--   Status and role columns use utf8mb4_bin so the allowed values are
--   case-sensitive ('Active' is valid, 'active' is not).
-- -----------------------------------------------------------------------------
CREATE TABLE employees (
    employee_id        INT            NOT NULL AUTO_INCREMENT,
    employee_no        VARCHAR(30)    NOT NULL,
    department_id      INT            NOT NULL,
    manager_id         INT            NULL,
    first_name         VARCHAR(100)   NOT NULL,
    last_name          VARCHAR(100)   NOT NULL,
    email              VARCHAR(254)   NOT NULL,
    job_title          VARCHAR(100)   NOT NULL,
    wage_per_day       DECIMAL(12,2)  NOT NULL,
    employment_type    VARCHAR(30)    NOT NULL,
    hire_date          DATE           NOT NULL,
    employment_status  VARCHAR(10) COLLATE utf8mb4_bin NOT NULL DEFAULT 'Active',
    access_role        VARCHAR(20) COLLATE utf8mb4_bin NOT NULL DEFAULT 'Employee',
    review_available   BOOLEAN        NOT NULL DEFAULT TRUE,

    CONSTRAINT pk_employees PRIMARY KEY (employee_id),
    CONSTRAINT uq_employees_employee_no UNIQUE (employee_no),
    CONSTRAINT uq_employees_email UNIQUE (email),
    CONSTRAINT fk_employees_department FOREIGN KEY (department_id)
        REFERENCES departments (department_id),
    CONSTRAINT fk_employees_manager FOREIGN KEY (manager_id)
        REFERENCES employees (employee_id),
    CONSTRAINT ck_employees_no_nonblank CHECK (CHAR_LENGTH(TRIM(employee_no)) > 0),
    CONSTRAINT ck_employees_first_nonblank CHECK (CHAR_LENGTH(TRIM(first_name)) > 0),
    CONSTRAINT ck_employees_last_nonblank CHECK (CHAR_LENGTH(TRIM(last_name)) > 0),
    CONSTRAINT ck_employees_email_nonblank CHECK (CHAR_LENGTH(TRIM(email)) > 0),
    CONSTRAINT ck_employees_title_nonblank CHECK (CHAR_LENGTH(TRIM(job_title)) > 0),
    CONSTRAINT ck_employees_type_nonblank CHECK (CHAR_LENGTH(TRIM(employment_type)) > 0),
    CONSTRAINT ck_employees_wage CHECK (wage_per_day >= 0),
    CONSTRAINT ck_employees_status CHECK (employment_status IN ('Active', 'Inactive')),
    CONSTRAINT ck_employees_role CHECK (access_role IN ('Employee', 'Manager', 'Admin', 'Super Admin')),

    INDEX ix_employees_role_status (access_role, employment_status)
) ENGINE = InnoDB;

ALTER TABLE departments
    ADD CONSTRAINT fk_departments_fallback_manager FOREIGN KEY (fallback_manager_id)
        REFERENCES employees (employee_id);

-- -----------------------------------------------------------------------------
-- 4 Employee leave balances (one row per employee, leave type and year)
--   remaining = entitlement + carryover + adjustment - approved_days
--   approved_days always equals SUM(requested_days) of this balance's
--   Approved requests. Only the leave_requests triggers may change it.
-- -----------------------------------------------------------------------------
CREATE TABLE employee_leave_balances (
    employee_id       INT       NOT NULL,
    leave_type_id     INT       NOT NULL,
    balance_year      SMALLINT  NOT NULL,
    entitlement_days  INT       NOT NULL,
    carryover_days    INT       NOT NULL DEFAULT 0,
    adjustment_days   INT       NOT NULL DEFAULT 0,
    approved_days     INT       NOT NULL DEFAULT 0,   -- R2, trigger-maintained

    CONSTRAINT pk_employee_leave_balances PRIMARY KEY (employee_id, leave_type_id, balance_year),
    CONSTRAINT fk_balances_employee FOREIGN KEY (employee_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_balances_leave_type FOREIGN KEY (leave_type_id)
        REFERENCES leave_types (leave_type_id),
    CONSTRAINT ck_balances_year CHECK (balance_year BETWEEN 2000 AND 2999),
    CONSTRAINT ck_balances_entitlement CHECK (entitlement_days >= 0),
    CONSTRAINT ck_balances_carryover CHECK (carryover_days >= 0),
    CONSTRAINT ck_balances_total CHECK (entitlement_days + carryover_days + adjustment_days >= 0),
    CONSTRAINT ck_balances_approved CHECK (approved_days >= 0),
    CONSTRAINT ck_balances_remaining CHECK (
        entitlement_days + carryover_days + adjustment_days - approved_days >= 0)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 5 Leave requests
--   requested_days = DATEDIFF(end_date, start_date) + 1 (inclusive calendar
--   days, weekends and holidays included). start_date and end_date are in the
--   same year. A span crossing 31 December is split: the first segment ends on
--   31 December, the second starts on 1 January and points to the first
--   through continues_leave_request_id (R0, R1).
-- -----------------------------------------------------------------------------
CREATE TABLE leave_requests (
    leave_request_id            INT            NOT NULL AUTO_INCREMENT,
    employee_id                 INT            NOT NULL,
    leave_type_id               INT            NOT NULL,
    balance_year                SMALLINT       NOT NULL,
    start_date                  DATE           NOT NULL,
    end_date                    DATE           NOT NULL,
    requested_days              INT GENERATED ALWAYS AS (
                                    DATEDIFF(end_date, start_date) + 1
                                ) VIRTUAL NOT NULL,
    wage_per_day_applied        DECIMAL(12,2)  NOT NULL DEFAULT 0.00,   -- set by trigger
    leave_allowance             DECIMAL(18,2) GENERATED ALWAYS AS (
                                    requested_days * wage_per_day_applied
                                ) VIRTUAL NOT NULL,
    reason                      TEXT           NOT NULL,
    status                      VARCHAR(10) COLLATE utf8mb4_bin NOT NULL DEFAULT 'Pending',
    submitted_at                DATETIME       NOT NULL DEFAULT CURRENT_TIMESTAMP,
    assigned_reviewer_id        INT            NULL,
    reviewed_by                 INT            NULL,
    reviewed_at                 DATETIME       NULL,
    review_remarks              TEXT           NULL,
    continues_leave_request_id  INT            NULL,                    -- R1

    CONSTRAINT pk_leave_requests PRIMARY KEY (leave_request_id),
    CONSTRAINT uq_leave_requests_continues UNIQUE (continues_leave_request_id),
    CONSTRAINT fk_leave_requests_balance FOREIGN KEY (employee_id, leave_type_id, balance_year)
        REFERENCES employee_leave_balances (employee_id, leave_type_id, balance_year),
    CONSTRAINT fk_leave_requests_assigned_reviewer FOREIGN KEY (assigned_reviewer_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_leave_requests_reviewed_by FOREIGN KEY (reviewed_by)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_leave_requests_continues FOREIGN KEY (continues_leave_request_id)
        REFERENCES leave_requests (leave_request_id),
    CONSTRAINT ck_leave_requests_dates CHECK (end_date >= start_date),
    CONSTRAINT ck_leave_requests_year CHECK (balance_year = YEAR(start_date)),
    CONSTRAINT ck_leave_requests_same_year CHECK (YEAR(end_date) = YEAR(start_date)),
    CONSTRAINT ck_leave_requests_segment_start CHECK (
        continues_leave_request_id IS NULL
        OR (MONTH(start_date) = 1 AND DAYOFMONTH(start_date) = 1)),
    CONSTRAINT ck_leave_requests_wage CHECK (wage_per_day_applied >= 0),
    CONSTRAINT ck_leave_requests_reason CHECK (CHAR_LENGTH(TRIM(reason)) > 0),
    CONSTRAINT ck_leave_requests_status CHECK (status IN ('Pending', 'Approved', 'Rejected')),
    CONSTRAINT ck_leave_requests_decision CHECK (
        (status = 'Pending' AND reviewed_by IS NULL AND reviewed_at IS NULL)
        OR (status IN ('Approved', 'Rejected') AND reviewed_by IS NOT NULL AND reviewed_at IS NOT NULL)),
    CONSTRAINT ck_leave_requests_reject_remarks CHECK (
        status <> 'Rejected'
        OR (review_remarks IS NOT NULL AND CHAR_LENGTH(TRIM(review_remarks)) > 0)),
    CONSTRAINT ck_leave_requests_no_self_assign CHECK (
        assigned_reviewer_id IS NULL OR assigned_reviewer_id <> employee_id),
    CONSTRAINT ck_leave_requests_no_self_review CHECK (
        reviewed_by IS NULL OR reviewed_by <> employee_id),

    INDEX ix_leave_requests_queue (status, assigned_reviewer_id),
    INDEX ix_leave_requests_employee_dates (employee_id, start_date, end_date)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 6 Overtime requests (additional work interval)
-- -----------------------------------------------------------------------------
CREATE TABLE overtime_requests (
    overtime_request_id   INT       NOT NULL AUTO_INCREMENT,
    employee_id           INT       NOT NULL,
    start_at              DATETIME  NOT NULL,
    end_at                DATETIME  NOT NULL,
    reason                TEXT      NOT NULL,
    status                VARCHAR(10) COLLATE utf8mb4_bin NOT NULL DEFAULT 'Pending',
    submitted_at          DATETIME  NOT NULL DEFAULT CURRENT_TIMESTAMP,
    assigned_reviewer_id  INT       NULL,
    reviewed_by           INT       NULL,
    reviewed_at           DATETIME  NULL,
    review_remarks        TEXT      NULL,

    CONSTRAINT pk_overtime_requests PRIMARY KEY (overtime_request_id),
    CONSTRAINT fk_overtime_requests_employee FOREIGN KEY (employee_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_overtime_requests_assigned_reviewer FOREIGN KEY (assigned_reviewer_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_overtime_requests_reviewed_by FOREIGN KEY (reviewed_by)
        REFERENCES employees (employee_id),
    CONSTRAINT ck_overtime_requests_interval CHECK (end_at > start_at),
    CONSTRAINT ck_overtime_requests_whole_minutes CHECK (SECOND(start_at) = 0 AND SECOND(end_at) = 0),
    CONSTRAINT ck_overtime_requests_reason CHECK (CHAR_LENGTH(TRIM(reason)) > 0),
    CONSTRAINT ck_overtime_requests_status CHECK (status IN ('Pending', 'Approved', 'Rejected')),
    CONSTRAINT ck_overtime_requests_decision CHECK (
        (status = 'Pending' AND reviewed_by IS NULL AND reviewed_at IS NULL)
        OR (status IN ('Approved', 'Rejected') AND reviewed_by IS NOT NULL AND reviewed_at IS NOT NULL)),
    CONSTRAINT ck_overtime_requests_reject_remarks CHECK (
        status <> 'Rejected'
        OR (review_remarks IS NOT NULL AND CHAR_LENGTH(TRIM(review_remarks)) > 0)),
    CONSTRAINT ck_overtime_requests_no_self_assign CHECK (
        assigned_reviewer_id IS NULL OR assigned_reviewer_id <> employee_id),
    CONSTRAINT ck_overtime_requests_no_self_review CHECK (
        reviewed_by IS NULL OR reviewed_by <> employee_id),

    INDEX ix_overtime_requests_queue (status, assigned_reviewer_id),
    INDEX ix_overtime_requests_employee_time (employee_id, start_at, end_at)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 7 Undertime requests (absence within scheduled work; for early departure,
--   start_at = departure time and end_at = scheduled shift end)
-- -----------------------------------------------------------------------------
CREATE TABLE undertime_requests (
    undertime_request_id  INT       NOT NULL AUTO_INCREMENT,
    employee_id           INT       NOT NULL,
    start_at              DATETIME  NOT NULL,
    end_at                DATETIME  NOT NULL,
    reason                TEXT      NOT NULL,
    status                VARCHAR(10) COLLATE utf8mb4_bin NOT NULL DEFAULT 'Pending',
    submitted_at          DATETIME  NOT NULL DEFAULT CURRENT_TIMESTAMP,
    assigned_reviewer_id  INT       NULL,
    reviewed_by           INT       NULL,
    reviewed_at           DATETIME  NULL,
    review_remarks        TEXT      NULL,

    CONSTRAINT pk_undertime_requests PRIMARY KEY (undertime_request_id),
    CONSTRAINT fk_undertime_requests_employee FOREIGN KEY (employee_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_undertime_requests_assigned_reviewer FOREIGN KEY (assigned_reviewer_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_undertime_requests_reviewed_by FOREIGN KEY (reviewed_by)
        REFERENCES employees (employee_id),
    CONSTRAINT ck_undertime_requests_interval CHECK (end_at > start_at),
    CONSTRAINT ck_undertime_requests_whole_minutes CHECK (SECOND(start_at) = 0 AND SECOND(end_at) = 0),
    CONSTRAINT ck_undertime_requests_reason CHECK (CHAR_LENGTH(TRIM(reason)) > 0),
    CONSTRAINT ck_undertime_requests_status CHECK (status IN ('Pending', 'Approved', 'Rejected')),
    CONSTRAINT ck_undertime_requests_decision CHECK (
        (status = 'Pending' AND reviewed_by IS NULL AND reviewed_at IS NULL)
        OR (status IN ('Approved', 'Rejected') AND reviewed_by IS NOT NULL AND reviewed_at IS NOT NULL)),
    CONSTRAINT ck_undertime_requests_reject_remarks CHECK (
        status <> 'Rejected'
        OR (review_remarks IS NOT NULL AND CHAR_LENGTH(TRIM(review_remarks)) > 0)),
    CONSTRAINT ck_undertime_requests_no_self_assign CHECK (
        assigned_reviewer_id IS NULL OR assigned_reviewer_id <> employee_id),
    CONSTRAINT ck_undertime_requests_no_self_review CHECK (
        reviewed_by IS NULL OR reviewed_by <> employee_id),

    INDEX ix_undertime_requests_queue (status, assigned_reviewer_id),
    INDEX ix_undertime_requests_employee_time (employee_id, start_at, end_at)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 8 User accounts (at most one login per employee; role lives on employees)
-- -----------------------------------------------------------------------------
CREATE TABLE user_accounts (
    user_account_id         INT           NOT NULL AUTO_INCREMENT,
    employee_id             INT           NOT NULL,
    login_email             VARCHAR(254)  NOT NULL,
    password_hash           VARCHAR(512)  NOT NULL,
    account_status          VARCHAR(10) COLLATE utf8mb4_bin NOT NULL DEFAULT 'Inactive',
    created_by_employee_id  INT           NULL,
    created_at              DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT pk_user_accounts PRIMARY KEY (user_account_id),
    CONSTRAINT uq_user_accounts_employee UNIQUE (employee_id),
    CONSTRAINT uq_user_accounts_login_email UNIQUE (login_email),
    CONSTRAINT fk_user_accounts_employee FOREIGN KEY (employee_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_user_accounts_created_by FOREIGN KEY (created_by_employee_id)
        REFERENCES employees (employee_id),
    CONSTRAINT ck_user_accounts_login_nonblank CHECK (CHAR_LENGTH(TRIM(login_email)) > 0),
    CONSTRAINT ck_user_accounts_hash_nonblank CHECK (CHAR_LENGTH(TRIM(password_hash)) > 0),
    CONSTRAINT ck_user_accounts_status CHECK (account_status IN ('Active', 'Inactive')),
    CONSTRAINT ck_user_accounts_not_self_created CHECK (
        created_by_employee_id IS NULL OR created_by_employee_id <> employee_id)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 9 Audit events (append-only)
-- -----------------------------------------------------------------------------
CREATE TABLE audit_events (
    audit_event_id     BIGINT        NOT NULL AUTO_INCREMENT,
    actor_employee_id  INT           NULL,
    event_type         VARCHAR(60)   NOT NULL,
    entity_type        VARCHAR(50)   NOT NULL,
    entity_id          VARCHAR(100)  NOT NULL,
    occurred_at        DATETIME(6)   NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
    old_values         JSON          NULL,
    new_values         JSON          NULL,
    reason             TEXT          NULL,

    CONSTRAINT pk_audit_events PRIMARY KEY (audit_event_id),
    CONSTRAINT fk_audit_events_actor FOREIGN KEY (actor_employee_id)
        REFERENCES employees (employee_id),
    CONSTRAINT ck_audit_events_type_nonblank CHECK (CHAR_LENGTH(TRIM(event_type)) > 0),
    CONSTRAINT ck_audit_events_entity_type_nonblank CHECK (CHAR_LENGTH(TRIM(entity_type)) > 0),
    CONSTRAINT ck_audit_events_entity_id_nonblank CHECK (CHAR_LENGTH(TRIM(entity_id)) > 0),

    INDEX ix_audit_events_entity (entity_type, entity_id),
    INDEX ix_audit_events_occurred (occurred_at)
) ENGINE = InnoDB;

-- =============================================================================
-- Stored procedures used by triggers
-- =============================================================================
DELIMITER $$

-- R5: a new request needs an Active requester with an Active login account.
CREATE PROCEDURE sp_assert_requester_active(IN p_employee_id INT)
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
END$$

-- R4: reviewer eligibility and scope. Does not choose between direct and
-- fallback Manager, or decide whether the Admin queue applies; the
-- application's routing does that.
CREATE PROCEDURE sp_assert_reviewer_allowed(IN p_requester_id INT, IN p_reviewer_id INT)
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
END$$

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

-- R3/R4: shared checks for a Pending request being assigned or decided.
CREATE PROCEDURE sp_assert_review_update(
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
END$$

-- R2: add (or remove) Approved days on one balance row. Called only from the
-- leave_requests triggers, after the request row is already locked, so the
-- lock order is always request -> balance.
CREATE PROCEDURE sp_apply_approved_days(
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
END$$

-- =============================================================================
-- Triggers
-- =============================================================================

-- Employees: no self-reporting, no reporting cycles, Super Admin guard (R6).
CREATE TRIGGER trg_employees_bi BEFORE INSERT ON employees
FOR EACH ROW
BEGIN
    IF NEW.manager_id IS NOT NULL AND NEW.manager_id = NEW.employee_id THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'An employee cannot report to themself.';
    END IF;
    IF NEW.access_role = 'Super Admin' AND COALESCE(@roka_controlled_setup, 0) <> 1 THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'A Super Admin can only be created during controlled initial setup.';
    END IF;
END$$

CREATE TRIGGER trg_employees_bu BEFORE UPDATE ON employees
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
END$$

-- Leave balances: approved_days is trigger-maintained; credit edits cannot
-- drop below Approved usage (R2). Credit edits lock only this row.
CREATE TRIGGER trg_balances_bi BEFORE INSERT ON employee_leave_balances
FOR EACH ROW
BEGIN
    IF NEW.approved_days <> 0 THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'approved_days starts at 0 and is maintained by leave request approvals.';
    END IF;
END$$

CREATE TRIGGER trg_balances_bu BEFORE UPDATE ON employee_leave_balances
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
END$$

-- Leave requests: wage snapshot, new-request rules, segment link (R1, R5).
CREATE TRIGGER trg_leave_requests_bi BEFORE INSERT ON leave_requests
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

-- Overtime requests
CREATE TRIGGER trg_overtime_requests_bi BEFORE INSERT ON overtime_requests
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

-- Undertime requests
CREATE TRIGGER trg_undertime_requests_bi BEFORE INSERT ON undertime_requests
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

-- User accounts: Super Admin login identity and status guard (R6).
CREATE TRIGGER trg_user_accounts_bi BEFORE INSERT ON user_accounts
FOR EACH ROW
BEGIN
    IF COALESCE(@roka_controlled_setup, 0) <> 1
       AND EXISTS (SELECT 1 FROM employees
                    WHERE employee_id = NEW.employee_id AND access_role = 'Super Admin') THEN
        SIGNAL SQLSTATE '45000'
            SET MESSAGE_TEXT = 'A Super Admin account can only be created during controlled initial setup.';
    END IF;
END$$

CREATE TRIGGER trg_user_accounts_bu BEFORE UPDATE ON user_accounts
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
END$$

-- Audit events are append-only (no bypass).
CREATE TRIGGER trg_audit_events_bu BEFORE UPDATE ON audit_events
FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Audit events are append-only.';
END$$

CREATE TRIGGER trg_audit_events_bd BEFORE DELETE ON audit_events
FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Audit events are append-only.';
END$$

DELIMITER ;

-- =============================================================================
-- Read-only reporting views
-- =============================================================================

-- Credits, Approved and Pending days, and remaining credits.
-- Pending days are shown for information only; they do not reserve credits.
-- approved_days_check recomputes Approved usage from the requests; it should
-- always equal approved_days (useful for a periodic consistency report).
CREATE VIEW v_employee_leave_balances AS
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
   AND u.balance_year = b.balance_year;

CREATE VIEW v_overtime_request_durations AS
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
  FROM overtime_requests o;

CREATE VIEW v_undertime_request_durations AS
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
  FROM undertime_requests u;

-- R8: all request types in one list, with no wage or allowance columns.
-- Use for My requests, Manager queues/exports and the Admin queue. Filter by
-- assigned_reviewer_id (Manager queue) or by requester scope in the app.
-- Leave rows show start/end at midnight; requested_minutes is NULL for leave
-- and requested_days is NULL for overtime and undertime.
CREATE VIEW v_request_overview AS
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
  JOIN employees e ON e.employee_id = u.employee_id;

-- =============================================================================
-- First Super Admin (controlled initial setup) - example, run separately.
-- password_hash must come from the application's password hasher.
-- =============================================================================
-- SET @roka_controlled_setup = 1;
-- INSERT INTO departments (department_name) VALUES ('Administration');
-- INSERT INTO employees (employee_no, department_id, first_name, last_name, email,
--                        job_title, wage_per_day, employment_type, hire_date, access_role)
-- VALUES ('SA-0001', LAST_INSERT_ID(), 'System', 'Administrator', 'sa@example.com',
--         'System Administrator', 0, 'Regular', CURDATE(), 'Super Admin');
-- INSERT INTO user_accounts (employee_id, login_email, password_hash, account_status)
-- VALUES (LAST_INSERT_ID(), 'sa@example.com', '<hash from application>', 'Active');
-- SET @roka_controlled_setup = NULL;
