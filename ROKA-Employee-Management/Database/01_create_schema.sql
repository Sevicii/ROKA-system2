-- =============================================================================
-- ROKA Employee Leave & Overtime Management - database schema (MySQL 8)
--
-- DEVELOPMENT ONLY: this script DELETES the roka_ems database and builds it
-- again from scratch. Run 02_seed_login_accounts.sql afterwards.
--
-- Script order (the number is the run order):
--   01 this script                      always (fresh database)
--   02 seed login accounts              always (demo data)
--   03, 04, 07, 09 upgrades             ONLY for a database created before they existed;
--                                       this script already contains their changes
--   05 seed admin demo                  optional demo data for the Admin pages
--   06 seed review queue demo           optional, needs 05
--   08 seed super admins                optional: two Super Admin logins (development only)
--
-- The database only stores data. It has NO triggers, NO stored procedures and
-- NO CHECK constraints. Every business rule (who may file, edit or review a
-- request, leave credits, valid dates...) is enforced by the application in
-- one place: Services/RequestService.cs (rules R1-R8).
--
-- What the database still guarantees: primary keys, foreign keys (a row cannot
-- point to an employee that does not exist), UNIQUE values and NOT NULL.
-- =============================================================================
SET NAMES utf8mb4;

DROP DATABASE IF EXISTS roka_ems;

CREATE DATABASE roka_ems
    DEFAULT CHARACTER SET utf8mb4
    DEFAULT COLLATE utf8mb4_0900_ai_ci;

USE roka_ems;

-- -----------------------------------------------------------------------------
-- 1 Departments (each department acts as a team)
--   fallback_manager_id reviews requests of employees who have no manager.
-- -----------------------------------------------------------------------------
CREATE TABLE departments (
    department_id        INT           NOT NULL AUTO_INCREMENT,
    department_name      VARCHAR(100)  NOT NULL,
    description          VARCHAR(255)  NULL,
    is_active            BOOLEAN       NOT NULL DEFAULT TRUE,
    fallback_manager_id  INT           NULL,     -- FK added after employees

    CONSTRAINT pk_departments PRIMARY KEY (department_id),
    CONSTRAINT uq_departments_name UNIQUE (department_name)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 2 Leave types (Vacation Leave, Sick Leave, ...)
--   max_carryover_days  unused days an employee may carry into the next year
--                       (0 = "No Carryover"). Stored policy only: the app has no
--                       year-end carryover workflow yet.
--   allow_adjustments   TRUE = HR may add a signed adjustment (+ / - days) to a
--                       balance of this leave type (employee_leave_balances.adjustment_days).
-- -----------------------------------------------------------------------------
CREATE TABLE leave_types (
    leave_type_id             INT           NOT NULL AUTO_INCREMENT,
    leave_type_name           VARCHAR(50)   NOT NULL,
    description               VARCHAR(255)  NULL,
    is_paid                   BOOLEAN       NOT NULL,
    default_entitlement_days  INT           NOT NULL DEFAULT 0,
    max_carryover_days        INT           NOT NULL DEFAULT 0,
    allow_adjustments         BOOLEAN       NOT NULL DEFAULT TRUE,
    is_active                 BOOLEAN       NOT NULL DEFAULT TRUE,

    CONSTRAINT pk_leave_types PRIMARY KEY (leave_type_id),
    CONSTRAINT uq_leave_types_name UNIQUE (leave_type_name)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 3 Employees
--   employment_status: 'Active' / 'Inactive'
--   access_role:       'Employee' / 'Manager' / 'Admin' / 'Super Admin'
--   review_available:  FALSE = this Manager is away and cannot review requests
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
    employment_status  VARCHAR(10)    NOT NULL DEFAULT 'Active',
    access_role        VARCHAR(20)    NOT NULL DEFAULT 'Employee',
    review_available   BOOLEAN        NOT NULL DEFAULT TRUE,

    CONSTRAINT pk_employees PRIMARY KEY (employee_id),
    CONSTRAINT uq_employees_employee_no UNIQUE (employee_no),
    CONSTRAINT uq_employees_email UNIQUE (email),
    CONSTRAINT fk_employees_department FOREIGN KEY (department_id)
        REFERENCES departments (department_id),
    CONSTRAINT fk_employees_manager FOREIGN KEY (manager_id)
        REFERENCES employees (employee_id)
) ENGINE = InnoDB;

ALTER TABLE departments
    ADD CONSTRAINT fk_departments_fallback_manager FOREIGN KEY (fallback_manager_id)
        REFERENCES employees (employee_id);

-- -----------------------------------------------------------------------------
-- 4 Employee leave balances (one row per employee, leave type and year)
--   Total credits = entitlement + carryover + adjustment.
--   Days already used are NOT stored here: they are the sum of the employee's
--   Approved leave requests (see v_employee_leave_balances).
-- -----------------------------------------------------------------------------
CREATE TABLE employee_leave_balances (
    employee_id       INT       NOT NULL,
    leave_type_id     INT       NOT NULL,
    balance_year      SMALLINT  NOT NULL,
    entitlement_days  INT       NOT NULL,
    carryover_days    INT       NOT NULL DEFAULT 0,
    adjustment_days   INT       NOT NULL DEFAULT 0,

    CONSTRAINT pk_employee_leave_balances PRIMARY KEY (employee_id, leave_type_id, balance_year),
    CONSTRAINT fk_balances_employee FOREIGN KEY (employee_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_balances_leave_type FOREIGN KEY (leave_type_id)
        REFERENCES leave_types (leave_type_id)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 5 Leave requests
--   requested_days  = end_date - start_date + 1 (calendar days, calculated)
--   leave_allowance = requested_days * wage_per_day_applied (calculated)
--   wage_per_day_applied is copied from employees.wage_per_day when the
--   request is submitted, so a later wage change does not alter it.
--   status: 'Pending' / 'Approved' / 'Rejected'
--   A leave that crosses 31 December is saved as one row per calendar year;
--   later rows point to the first row through linked_leave_request_id.
-- -----------------------------------------------------------------------------
CREATE TABLE leave_requests (
    leave_request_id      INT            NOT NULL AUTO_INCREMENT,
    employee_id           INT            NOT NULL,
    leave_type_id         INT            NOT NULL,
    balance_year          SMALLINT       NOT NULL,
    start_date            DATE           NOT NULL,
    end_date              DATE           NOT NULL,
    requested_days        INT GENERATED ALWAYS AS (
                              DATEDIFF(end_date, start_date) + 1
                          ) VIRTUAL NOT NULL,
    wage_per_day_applied  DECIMAL(12,2)  NOT NULL DEFAULT 0.00,
    leave_allowance       DECIMAL(18,2) GENERATED ALWAYS AS (
                              requested_days * wage_per_day_applied
                          ) VIRTUAL NOT NULL,
    reason                TEXT           NOT NULL,
    status                VARCHAR(10)    NOT NULL DEFAULT 'Pending',
    submitted_at          DATETIME       NOT NULL DEFAULT CURRENT_TIMESTAMP,
    assigned_reviewer_id  INT            NULL,     -- NULL = waits for an Admin
    reviewed_by           INT            NULL,
    reviewed_at           DATETIME       NULL,
    review_remarks        TEXT           NULL,
    linked_leave_request_id INT          NULL,     -- set on the 2nd+ segment of a leave split at Dec 31

    CONSTRAINT pk_leave_requests PRIMARY KEY (leave_request_id),
    CONSTRAINT fk_leave_requests_balance FOREIGN KEY (employee_id, leave_type_id, balance_year)
        REFERENCES employee_leave_balances (employee_id, leave_type_id, balance_year),
    CONSTRAINT fk_leave_requests_assigned_reviewer FOREIGN KEY (assigned_reviewer_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_leave_requests_reviewed_by FOREIGN KEY (reviewed_by)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_leave_requests_linked FOREIGN KEY (linked_leave_request_id)
        REFERENCES leave_requests (leave_request_id) ON DELETE SET NULL,

    INDEX ix_leave_requests_queue (status, assigned_reviewer_id),
    INDEX ix_leave_requests_employee_dates (employee_id, start_date, end_date)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 6 Overtime requests (extra work interval)
-- -----------------------------------------------------------------------------
CREATE TABLE overtime_requests (
    overtime_request_id   INT          NOT NULL AUTO_INCREMENT,
    employee_id           INT          NOT NULL,
    start_at              DATETIME     NOT NULL,
    end_at                DATETIME     NOT NULL,
    reason                TEXT         NOT NULL,
    status                VARCHAR(10)  NOT NULL DEFAULT 'Pending',
    submitted_at          DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    assigned_reviewer_id  INT          NULL,
    reviewed_by           INT          NULL,
    reviewed_at           DATETIME     NULL,
    review_remarks        TEXT         NULL,

    CONSTRAINT pk_overtime_requests PRIMARY KEY (overtime_request_id),
    CONSTRAINT fk_overtime_requests_employee FOREIGN KEY (employee_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_overtime_requests_assigned_reviewer FOREIGN KEY (assigned_reviewer_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_overtime_requests_reviewed_by FOREIGN KEY (reviewed_by)
        REFERENCES employees (employee_id),

    INDEX ix_overtime_requests_queue (status, assigned_reviewer_id),
    INDEX ix_overtime_requests_employee_time (employee_id, start_at, end_at)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 7 Undertime requests (time away during scheduled work; for an early
--   departure, start_at = departure time and end_at = scheduled shift end)
-- -----------------------------------------------------------------------------
CREATE TABLE undertime_requests (
    undertime_request_id  INT          NOT NULL AUTO_INCREMENT,
    employee_id           INT          NOT NULL,
    start_at              DATETIME     NOT NULL,
    end_at                DATETIME     NOT NULL,
    reason                TEXT         NOT NULL,
    status                VARCHAR(10)  NOT NULL DEFAULT 'Pending',
    submitted_at          DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    assigned_reviewer_id  INT          NULL,
    reviewed_by           INT          NULL,
    reviewed_at           DATETIME     NULL,
    review_remarks        TEXT         NULL,

    CONSTRAINT pk_undertime_requests PRIMARY KEY (undertime_request_id),
    CONSTRAINT fk_undertime_requests_employee FOREIGN KEY (employee_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_undertime_requests_assigned_reviewer FOREIGN KEY (assigned_reviewer_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_undertime_requests_reviewed_by FOREIGN KEY (reviewed_by)
        REFERENCES employees (employee_id),

    INDEX ix_undertime_requests_queue (status, assigned_reviewer_id),
    INDEX ix_undertime_requests_employee_time (employee_id, start_at, end_at)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 8 User accounts (at most one login per employee; the role lives on employees)
--   account_status:       'Active' / 'Inactive'
--   must_change_password: TRUE after an administrator creates the account or resets
--                         its password; the user must choose a new password at next
--                         login before using anything else (cleared by the user's own change)
--   password_changed_at:  last change by the owner or reset by an administrator
--                         (NULL = unchanged since the account was created)
-- -----------------------------------------------------------------------------
CREATE TABLE user_accounts (
    user_account_id         INT           NOT NULL AUTO_INCREMENT,
    employee_id             INT           NOT NULL,
    login_email             VARCHAR(254)  NOT NULL,
    password_hash           VARCHAR(512)  NOT NULL,
    account_status          VARCHAR(10)   NOT NULL DEFAULT 'Inactive',
    must_change_password    BOOLEAN       NOT NULL DEFAULT FALSE,
    password_changed_at     DATETIME      NULL,
    created_by_employee_id  INT           NULL,
    created_at              DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT pk_user_accounts PRIMARY KEY (user_account_id),
    CONSTRAINT uq_user_accounts_employee UNIQUE (employee_id),
    CONSTRAINT uq_user_accounts_login_email UNIQUE (login_email),
    CONSTRAINT fk_user_accounts_employee FOREIGN KEY (employee_id)
        REFERENCES employees (employee_id),
    CONSTRAINT fk_user_accounts_created_by FOREIGN KEY (created_by_employee_id)
        REFERENCES employees (employee_id)
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 8b Leave request attachments (at most one file per leave request)
--   The file itself is stored on disk OUTSIDE wwwroot (Attachments:Path, default
--   App_Data/attachments) under stored_name, a random GUID name; the original file
--   name is only shown to people. A leave split at Dec 31 keeps its file on the
--   FIRST segment (the one the others link to). Deleting the request deletes this
--   row (ON DELETE CASCADE); the application deletes the file.
-- -----------------------------------------------------------------------------
CREATE TABLE leave_request_attachments (
    attachment_id     INT           NOT NULL AUTO_INCREMENT,
    leave_request_id  INT           NOT NULL,
    original_name     VARCHAR(255)  NOT NULL,
    stored_name       VARCHAR(64)   NOT NULL,
    content_type      VARCHAR(100)  NOT NULL,
    size_bytes        INT           NOT NULL,
    uploaded_at       DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT pk_leave_request_attachments PRIMARY KEY (attachment_id),
    CONSTRAINT uq_leave_request_attachments_request UNIQUE (leave_request_id),
    CONSTRAINT uq_leave_request_attachments_stored UNIQUE (stored_name),
    CONSTRAINT fk_leave_request_attachments_request FOREIGN KEY (leave_request_id)
        REFERENCES leave_requests (leave_request_id) ON DELETE CASCADE
) ENGINE = InnoDB;

-- -----------------------------------------------------------------------------
-- 9 Audit events (append-only history of Admin actions and request decisions)
--   The app only INSERTs here (Data/AuditWriter.cs and the coverage change in
--   Data/AdminCoverageRepository.cs); it never updates or deletes a row.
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

    INDEX ix_audit_events_entity (entity_type, entity_id),
    INDEX ix_audit_events_occurred (occurred_at)
) ENGINE = InnoDB;

-- =============================================================================
-- Read-only views (saved SELECTs the application reads from)
-- =============================================================================

-- One row per balance: total credits, days used (Approved requests) and days
-- waiting for review (Pending requests, for information only).
CREATE VIEW v_employee_leave_balances AS
SELECT b.employee_id,
       b.leave_type_id,
       lt.leave_type_name,
       b.balance_year,
       b.entitlement_days + b.carryover_days + b.adjustment_days AS total_days,
       CAST(COALESCE(SUM(CASE WHEN lr.status = 'Approved' THEN lr.requested_days END), 0) AS SIGNED) AS used_days,
       CAST(COALESCE(SUM(CASE WHEN lr.status = 'Pending'  THEN lr.requested_days END), 0) AS SIGNED) AS pending_days
  FROM employee_leave_balances b
  JOIN leave_types lt ON lt.leave_type_id = b.leave_type_id
  LEFT JOIN leave_requests lr
         ON lr.employee_id = b.employee_id
        AND lr.leave_type_id = b.leave_type_id
        AND lr.balance_year = b.balance_year
 GROUP BY b.employee_id, b.leave_type_id, lt.leave_type_name, b.balance_year,
          b.entitlement_days, b.carryover_days, b.adjustment_days;

-- All three request types in one list (no wage or allowance columns).
-- Leave rows have start/end at midnight and requested_minutes = NULL;
-- overtime and undertime rows have requested_days = NULL.
CREATE VIEW v_request_overview AS
SELECT 'Leave' AS request_type,
       lr.leave_request_id AS request_id,
       lr.employee_id AS requester_id,
       CONCAT(e.first_name, ' ', e.last_name) AS requester_name,
       e.access_role AS requester_role,
       lr.leave_type_id,
       lt.leave_type_name,
       CAST(lr.start_date AS DATETIME) AS start_at,
       CAST(lr.end_date AS DATETIME) AS end_at,
       lr.requested_days,
       CAST(NULL AS SIGNED) AS requested_minutes,
       lr.reason,
       lr.status,
       lr.submitted_at,
       lr.assigned_reviewer_id,
       CONCAT(ar.first_name, ' ', ar.last_name) AS assigned_reviewer_name,
       lr.reviewed_by,
       CONCAT(rv.first_name, ' ', rv.last_name) AS reviewer_name,
       lr.reviewed_at,
       lr.review_remarks
  FROM leave_requests lr
  JOIN employees e ON e.employee_id = lr.employee_id
  JOIN leave_types lt ON lt.leave_type_id = lr.leave_type_id
  LEFT JOIN employees ar ON ar.employee_id = lr.assigned_reviewer_id
  LEFT JOIN employees rv ON rv.employee_id = lr.reviewed_by
UNION ALL
SELECT 'Overtime',
       o.overtime_request_id,
       o.employee_id,
       CONCAT(e.first_name, ' ', e.last_name),
       e.access_role,
       NULL,
       NULL,
       o.start_at,
       o.end_at,
       NULL,
       TIMESTAMPDIFF(MINUTE, o.start_at, o.end_at),
       o.reason,
       o.status,
       o.submitted_at,
       o.assigned_reviewer_id,
       CONCAT(ar.first_name, ' ', ar.last_name),
       o.reviewed_by,
       CONCAT(rv.first_name, ' ', rv.last_name),
       o.reviewed_at,
       o.review_remarks
  FROM overtime_requests o
  JOIN employees e ON e.employee_id = o.employee_id
  LEFT JOIN employees ar ON ar.employee_id = o.assigned_reviewer_id
  LEFT JOIN employees rv ON rv.employee_id = o.reviewed_by
UNION ALL
SELECT 'Undertime',
       u.undertime_request_id,
       u.employee_id,
       CONCAT(e.first_name, ' ', e.last_name),
       e.access_role,
       NULL,
       NULL,
       u.start_at,
       u.end_at,
       NULL,
       TIMESTAMPDIFF(MINUTE, u.start_at, u.end_at),
       u.reason,
       u.status,
       u.submitted_at,
       u.assigned_reviewer_id,
       CONCAT(ar.first_name, ' ', ar.last_name),
       u.reviewed_by,
       CONCAT(rv.first_name, ' ', rv.last_name),
       u.reviewed_at,
       u.review_remarks
  FROM undertime_requests u
  JOIN employees e ON e.employee_id = u.employee_id
  LEFT JOIN employees ar ON ar.employee_id = u.assigned_reviewer_id
  LEFT JOIN employees rv ON rv.employee_id = u.reviewed_by;
