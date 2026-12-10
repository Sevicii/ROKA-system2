-- =============================================================================
-- Demo data for the Admin dashboard (DEVELOPMENT ONLY).
-- Run after 01_create_schema.sql and 02_seed_login_accounts.sql
-- (and, on a database created before them, 03 and 04).
--
-- Role   Email                    Password       Account
-- Admin  hr.admin@roka.local      Password123!   Active
--
-- Every other person added here can log in with the same password too
-- (alex.mercer@roka.local, mark.ernes@roka.local, ...).
--
-- What it creates, so every part of the Admin dashboard has something to show:
--   * Departments with a fallback manager: Engineering, Sales, Marketing
--     (plus Operations from 02_seed_login_accounts.sql)
--   * Logistics: NO fallback manager -> "Uncovered, routes to Admin"
--   * Human Resources: holds only the HR Admin; no fallback manager either
--   * Pending requests in the Admin queue:
--       - 3 Manager requests (Leave, Overtime, Undertime), still unclaimed
--       - 2 requests of Logistics employees (no manager, no fallback),
--         one of them already claimed by the Admin
--   * Leave Configuration page: Vacation Leave may carry 5 days into next year,
--     and an Inactive "Bereavement Leave" type
--
-- Demo leaves never cross 31 December: the app splits such a leave into two
-- linked requests, so a single row across the year end is data the app would
-- never create. A leave that would cross is moved to start on 4 January.
--
-- It is safe to run again: a row that is already there is not added twice.
-- =============================================================================

USE roka_ems;

SET @pwd = '$2a$11$l00aHZtra6UnQqXnn03VzOLURjM..LtxkgaPwij54i.c72OBjYvYi'; -- BCrypt of "Password123!"

-- 1 Departments --------------------------------------------------------------
INSERT INTO departments (department_name, description)
SELECT d.department_name, d.description
  FROM (SELECT 'Human Resources' AS department_name, 'Demo department' AS description
        UNION ALL SELECT 'Engineering', 'Demo department'
        UNION ALL SELECT 'Sales',       'Demo department'
        UNION ALL SELECT 'Marketing',   'Demo department'
        UNION ALL SELECT 'Logistics',   'Demo department with no fallback manager') d
 WHERE NOT EXISTS (SELECT 1 FROM departments x WHERE x.department_name = d.department_name);

SET @d_hr        = (SELECT department_id FROM departments WHERE department_name = 'Human Resources');
SET @d_eng       = (SELECT department_id FROM departments WHERE department_name = 'Engineering');
SET @d_sales     = (SELECT department_id FROM departments WHERE department_name = 'Sales');
SET @d_marketing = (SELECT department_id FROM departments WHERE department_name = 'Marketing');
SET @d_logistics = (SELECT department_id FROM departments WHERE department_name = 'Logistics');

-- 2 Employees ----------------------------------------------------------------
-- The HR Admin and the Managers (no manager of their own: their requests wait for an Admin)
INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email,
                       job_title, wage_per_day, employment_type, hire_date, access_role)
SELECT p.employee_no, p.department_id, NULL, p.first_name, p.last_name, p.email,
       p.job_title, p.wage_per_day, 'Regular', p.hire_date, p.access_role
  FROM (SELECT 'EMP-0100' AS employee_no, @d_hr AS department_id, 'Hana' AS first_name, 'Villanueva' AS last_name,
               'hr.admin@roka.local' AS email, 'HR Administrator' AS job_title, 1300.00 AS wage_per_day,
               DATE '2020-03-02' AS hire_date, 'Admin' AS access_role
        UNION ALL SELECT 'EMP-0101', @d_eng,       'Alex',  'Mercer',  'alex.mercer@roka.local',
               'Engineering Manager', 1500.00, DATE '2019-08-12', 'Manager'
        UNION ALL SELECT 'EMP-0104', @d_sales,     'Sarah', 'Jenkins', 'sarah.jenkins@roka.local',
               'Sales Manager',       1400.00, DATE '2020-01-20', 'Manager'
        UNION ALL SELECT 'EMP-0106', @d_marketing, 'Elena', 'Rostova', 'elena.rostova@roka.local',
               'Marketing Manager',   1400.00, DATE '2021-05-03', 'Manager') p
 WHERE NOT EXISTS (SELECT 1 FROM employees e WHERE e.employee_no = p.employee_no OR e.email = p.email);

SET @admin_id = (SELECT employee_id FROM employees WHERE employee_no = 'EMP-0100');
SET @alex_id  = (SELECT employee_id FROM employees WHERE employee_no = 'EMP-0101');
SET @sarah_id = (SELECT employee_id FROM employees WHERE employee_no = 'EMP-0104');
SET @elena_id = (SELECT employee_id FROM employees WHERE employee_no = 'EMP-0106');

-- Each of these managers is the fallback of their department
-- (only when none is set yet, so a later change on the Coverage page is kept).
UPDATE departments SET fallback_manager_id = @alex_id  WHERE department_id = @d_eng       AND fallback_manager_id IS NULL;
UPDATE departments SET fallback_manager_id = @sarah_id WHERE department_id = @d_sales     AND fallback_manager_id IS NULL;
UPDATE departments SET fallback_manager_id = @elena_id WHERE department_id = @d_marketing AND fallback_manager_id IS NULL;

-- Employees. Some report to a manager, some have none (they depend on the fallback).
INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email,
                       job_title, wage_per_day, employment_type, hire_date, access_role)
SELECT p.employee_no, p.department_id, p.manager_id, p.first_name, p.last_name, p.email,
       p.job_title, p.wage_per_day, 'Regular', p.hire_date, 'Employee'
  FROM (SELECT 'EMP-0102' AS employee_no, @d_eng AS department_id, @alex_id AS manager_id,
               'Dana' AS first_name, 'Cruz' AS last_name, 'dana.cruz@roka.local' AS email,
               'Software Engineer' AS job_title, 1000.00 AS wage_per_day, DATE '2022-04-11' AS hire_date
        UNION ALL SELECT 'EMP-0103', @d_eng,       NULL, 'Ivan',  'Lopez', 'ivan.lopez@roka.local',  'Software Engineer',   1000.00, DATE '2023-06-19'
        UNION ALL SELECT 'EMP-0105', @d_sales,     NULL, 'Paolo', 'Reyes', 'paolo.reyes@roka.local', 'Sales Associate',      850.00, DATE '2023-09-04'
        UNION ALL SELECT 'EMP-0107', @d_marketing, NULL, 'Kim',   'Tan',   'kim.tan@roka.local',     'Marketing Associate',  850.00, DATE '2024-02-12'
        UNION ALL SELECT 'EMP-0108', @d_logistics, NULL, 'Mark',  'Ernes', 'mark.ernes@roka.local',  'Logistics Associate',  800.00, DATE '2022-11-07'
        UNION ALL SELECT 'EMP-0109', @d_logistics, NULL, 'Lia',   'Gomez', 'lia.gomez@roka.local',   'Logistics Associate',  800.00, DATE '2024-05-20') p
 WHERE NOT EXISTS (SELECT 1 FROM employees e WHERE e.employee_no = p.employee_no OR e.email = p.email);

SET @mark_ernes_id = (SELECT employee_id FROM employees WHERE employee_no = 'EMP-0108');
SET @lia_id        = (SELECT employee_id FROM employees WHERE employee_no = 'EMP-0109');

-- 3 Login accounts (same demo password for everyone added here) --------------
INSERT INTO user_accounts (employee_id, login_email, password_hash, account_status)
SELECT e.employee_id, e.email, @pwd, 'Active'
  FROM employees e
 WHERE e.employee_no IN ('EMP-0100', 'EMP-0101', 'EMP-0102', 'EMP-0103', 'EMP-0104',
                         'EMP-0105', 'EMP-0106', 'EMP-0107', 'EMP-0108', 'EMP-0109')
   AND NOT EXISTS (SELECT 1 FROM user_accounts ua WHERE ua.employee_id = e.employee_id);

-- 4 Leave balances for the new people (this year and next year) ---------------
INSERT INTO employee_leave_balances (employee_id, leave_type_id, balance_year, entitlement_days)
SELECT e.employee_id, lt.leave_type_id, y.balance_year, lt.default_entitlement_days
  FROM employees e
 CROSS JOIN leave_types lt
 CROSS JOIN (SELECT YEAR(CURDATE()) AS balance_year
             UNION ALL
             SELECT YEAR(CURDATE()) + 1) y
 WHERE lt.is_active = TRUE
   AND e.employee_no IN ('EMP-0100', 'EMP-0101', 'EMP-0102', 'EMP-0103', 'EMP-0104',
                         'EMP-0105', 'EMP-0106', 'EMP-0107', 'EMP-0108', 'EMP-0109')
   AND NOT EXISTS (SELECT 1 FROM employee_leave_balances b
                    WHERE b.employee_id = e.employee_id
                      AND b.leave_type_id = lt.leave_type_id
                      AND b.balance_year = y.balance_year);

-- 5 Leave Configuration page demo values ---------------------------------------
-- Vacation Leave may carry 5 unused days into the next year (only while it is still 0).
UPDATE leave_types
   SET max_carryover_days = 5
 WHERE leave_type_name = 'Vacation Leave'
   AND max_carryover_days = 0;

-- An Inactive leave type, so the Active / Inactive switch on the page has something to show.
-- (It has no balances yet: turning it on creates them for every employee.)
INSERT INTO leave_types (leave_type_name, description, is_paid, default_entitlement_days,
                         max_carryover_days, allow_adjustments, is_active)
SELECT 'Bereavement Leave', 'Death of an immediate family member', TRUE, 3, 0, TRUE, FALSE
 WHERE NOT EXISTS (SELECT 1 FROM leave_types WHERE leave_type_name = 'Bereavement Leave');

-- 6 Pending requests for the Admin queue -------------------------------------
SET @vacation = (SELECT leave_type_id FROM leave_types WHERE leave_type_name = 'Vacation Leave');

-- Start dates, moved to 4 January when the leave would cross 31 December.
SET @alex_start = CURDATE() + INTERVAL 5 DAY;   -- 4-day leave (start + 3)
SET @alex_start = IF(YEAR(@alex_start) = YEAR(@alex_start + INTERVAL 3 DAY),
                     @alex_start, MAKEDATE(YEAR(@alex_start) + 1, 4));
SET @lia_start  = CURDATE() + INTERVAL 12 DAY;  -- 3-day leave (start + 2)
SET @lia_start  = IF(YEAR(@lia_start) = YEAR(@lia_start + INTERVAL 2 DAY),
                     @lia_start, MAKEDATE(YEAR(@lia_start) + 1, 4));
SET @mark_start = CURDATE() + INTERVAL 20 DAY;  -- 3-day leave (start + 2)
SET @mark_start = IF(YEAR(@mark_start) = YEAR(@mark_start + INTERVAL 2 DAY),
                     @mark_start, MAKEDATE(YEAR(@mark_start) + 1, 4));

-- A Manager's leave (nobody assigned yet -> an Admin must review it)
INSERT INTO leave_requests (employee_id, leave_type_id, balance_year, start_date, end_date,
                            wage_per_day_applied, reason, status, assigned_reviewer_id)
SELECT @alex_id, @vacation, YEAR(@alex_start), @alex_start, @alex_start + INTERVAL 3 DAY,
       1500.00, 'Family trip', 'Pending', NULL
 WHERE NOT EXISTS (SELECT 1 FROM leave_requests WHERE employee_id = @alex_id AND reason = 'Family trip');

-- A Manager's overtime
INSERT INTO overtime_requests (employee_id, start_at, end_at, reason, status, assigned_reviewer_id)
SELECT @sarah_id, TIMESTAMP(CURDATE() - INTERVAL 1 DAY, '18:00:00'), TIMESTAMP(CURDATE() - INTERVAL 1 DAY, '21:30:00'),
       'Quarter-end sales report', 'Pending', NULL
 WHERE NOT EXISTS (SELECT 1 FROM overtime_requests WHERE employee_id = @sarah_id AND reason = 'Quarter-end sales report');

-- A Manager's undertime
INSERT INTO undertime_requests (employee_id, start_at, end_at, reason, status, assigned_reviewer_id)
SELECT @elena_id, TIMESTAMP(CURDATE() + INTERVAL 2 DAY, '14:00:00'), TIMESTAMP(CURDATE() + INTERVAL 2 DAY, '17:00:00'),
       'Medical appointment', 'Pending', NULL
 WHERE NOT EXISTS (SELECT 1 FROM undertime_requests WHERE employee_id = @elena_id AND reason = 'Medical appointment');

-- Logistics has no manager and no fallback manager, so its requests wait for an Admin.
-- Lia's request is still unclaimed; Mark's is already claimed by the Admin ("Review & Decide").
INSERT INTO leave_requests (employee_id, leave_type_id, balance_year, start_date, end_date,
                            wage_per_day_applied, reason, status, assigned_reviewer_id)
SELECT @lia_id, @vacation, YEAR(@lia_start), @lia_start, @lia_start + INTERVAL 2 DAY,
       800.00, 'Moving to a new apartment', 'Pending', NULL
 WHERE NOT EXISTS (SELECT 1 FROM leave_requests WHERE employee_id = @lia_id AND reason = 'Moving to a new apartment');

INSERT INTO leave_requests (employee_id, leave_type_id, balance_year, start_date, end_date,
                            wage_per_day_applied, reason, status, assigned_reviewer_id)
SELECT @mark_ernes_id, @vacation, YEAR(@mark_start), @mark_start, @mark_start + INTERVAL 2 DAY,
       800.00, 'Year-end holiday', 'Pending', @admin_id
 WHERE NOT EXISTS (SELECT 1 FROM leave_requests WHERE employee_id = @mark_ernes_id AND reason = 'Year-end holiday');

-- Check the result: each department, its fallback manager, and how many active
-- Employees have no direct manager (they depend on the fallback, or on the Admin).
SELECT d.department_name,
       CONCAT(f.first_name, ' ', f.last_name) AS fallback_manager,
       (SELECT COUNT(*) FROM employees e
         WHERE e.department_id = d.department_id AND e.access_role = 'Employee'
           AND e.employment_status = 'Active' AND e.manager_id IS NULL) AS employees_without_manager
FROM departments d
LEFT JOIN employees f ON f.employee_id = d.fallback_manager_id
ORDER BY d.department_name;
