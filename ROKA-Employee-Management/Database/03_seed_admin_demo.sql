-- =============================================================================
-- Demo data for the Admin dashboard (DEVELOPMENT ONLY).
-- Run after 01_create_schema.sql and 02_seed_login_accounts.sql.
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
--   * Pending requests in the Admin queue:
--       - 3 Manager requests (Leave, Overtime, Undertime), still unclaimed
--       - 2 requests of Logistics employees (no manager, no fallback),
--         one of them already claimed by the Admin
-- =============================================================================

USE roka_ems;

SET @pwd = '$2a$11$l00aHZtra6UnQqXnn03VzOLURjM..LtxkgaPwij54i.c72OBjYvYi'; -- BCrypt of "Password123!"

-- 1 Departments --------------------------------------------------------------
INSERT INTO departments (department_name, description) VALUES
    ('Human Resources', 'Demo department'),
    ('Engineering',     'Demo department'),
    ('Sales',           'Demo department'),
    ('Marketing',       'Demo department'),
    ('Logistics',       'Demo department with no fallback manager');

SET @d_hr        = (SELECT department_id FROM departments WHERE department_name = 'Human Resources');
SET @d_eng       = (SELECT department_id FROM departments WHERE department_name = 'Engineering');
SET @d_sales     = (SELECT department_id FROM departments WHERE department_name = 'Sales');
SET @d_marketing = (SELECT department_id FROM departments WHERE department_name = 'Marketing');
SET @d_logistics = (SELECT department_id FROM departments WHERE department_name = 'Logistics');

-- 2 Employees ----------------------------------------------------------------
-- The HR Admin
INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email,
                       job_title, wage_per_day, employment_type, hire_date, access_role)
VALUES ('EMP-0100', @d_hr, NULL, 'Hana', 'Villanueva', 'hr.admin@roka.local',
        'HR Administrator', 1300.00, 'Regular', '2020-03-02', 'Admin');
SET @admin_id = LAST_INSERT_ID();

-- Managers (no manager of their own: their requests wait for an Admin)
INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email,
                       job_title, wage_per_day, employment_type, hire_date, access_role)
VALUES ('EMP-0101', @d_eng, NULL, 'Alex', 'Mercer', 'alex.mercer@roka.local',
        'Engineering Manager', 1500.00, 'Regular', '2019-08-12', 'Manager');
SET @alex_id = LAST_INSERT_ID();

INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email,
                       job_title, wage_per_day, employment_type, hire_date, access_role)
VALUES ('EMP-0104', @d_sales, NULL, 'Sarah', 'Jenkins', 'sarah.jenkins@roka.local',
        'Sales Manager', 1400.00, 'Regular', '2020-01-20', 'Manager');
SET @sarah_id = LAST_INSERT_ID();

INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email,
                       job_title, wage_per_day, employment_type, hire_date, access_role)
VALUES ('EMP-0106', @d_marketing, NULL, 'Elena', 'Rostova', 'elena.rostova@roka.local',
        'Marketing Manager', 1400.00, 'Regular', '2021-05-03', 'Manager');
SET @elena_id = LAST_INSERT_ID();

-- Each of these managers is the fallback of their department.
UPDATE departments SET fallback_manager_id = @alex_id  WHERE department_id = @d_eng;
UPDATE departments SET fallback_manager_id = @sarah_id WHERE department_id = @d_sales;
UPDATE departments SET fallback_manager_id = @elena_id WHERE department_id = @d_marketing;

-- Employees. Some report to a manager, some have none (they depend on the fallback).
INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email,
                       job_title, wage_per_day, employment_type, hire_date, access_role)
VALUES ('EMP-0102', @d_eng,       @alex_id,  'Dana', 'Cruz',   'dana.cruz@roka.local',   'Software Engineer', 1000.00, 'Regular', '2022-04-11', 'Employee'),
       ('EMP-0103', @d_eng,       NULL,      'Ivan', 'Lopez',  'ivan.lopez@roka.local',  'Software Engineer', 1000.00, 'Regular', '2023-06-19', 'Employee'),
       ('EMP-0105', @d_sales,     NULL,      'Paolo','Reyes',  'paolo.reyes@roka.local', 'Sales Associate',    850.00, 'Regular', '2023-09-04', 'Employee'),
       ('EMP-0107', @d_marketing, NULL,      'Kim',  'Tan',    'kim.tan@roka.local',     'Marketing Associate',850.00, 'Regular', '2024-02-12', 'Employee'),
       ('EMP-0108', @d_logistics, NULL,      'Mark', 'Ernes',  'mark.ernes@roka.local',  'Logistics Associate',800.00, 'Regular', '2022-11-07', 'Employee'),
       ('EMP-0109', @d_logistics, NULL,      'Lia',  'Gomez',  'lia.gomez@roka.local',   'Logistics Associate',800.00, 'Regular', '2024-05-20', 'Employee');
SET @mark_ernes_id = (SELECT employee_id FROM employees WHERE employee_no = 'EMP-0108');
SET @lia_id        = (SELECT employee_id FROM employees WHERE employee_no = 'EMP-0109');

-- 3 Login accounts (same demo password for everyone added here) --------------
INSERT INTO user_accounts (employee_id, login_email, password_hash, account_status)
SELECT employee_id, email, @pwd, 'Active'
FROM employees
WHERE employee_no IN ('EMP-0100', 'EMP-0101', 'EMP-0102', 'EMP-0103', 'EMP-0104',
                      'EMP-0105', 'EMP-0106', 'EMP-0107', 'EMP-0108', 'EMP-0109');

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
                        'EMP-0105', 'EMP-0106', 'EMP-0107', 'EMP-0108', 'EMP-0109');

-- 5 Pending requests for the Admin queue -------------------------------------
SET @vacation = (SELECT leave_type_id FROM leave_types WHERE leave_type_name = 'Vacation Leave');

-- A Manager's leave (nobody assigned yet -> an Admin must review it)
INSERT INTO leave_requests (employee_id, leave_type_id, balance_year, start_date, end_date,
                            wage_per_day_applied, reason, status, assigned_reviewer_id)
VALUES (@alex_id, @vacation, YEAR(CURDATE() + INTERVAL 5 DAY),
        CURDATE() + INTERVAL 5 DAY, CURDATE() + INTERVAL 8 DAY,
        1500.00, 'Family trip', 'Pending', NULL);

-- A Manager's overtime
INSERT INTO overtime_requests (employee_id, start_at, end_at, reason, status, assigned_reviewer_id)
VALUES (@sarah_id, TIMESTAMP(CURDATE() - INTERVAL 1 DAY, '18:00:00'), TIMESTAMP(CURDATE() - INTERVAL 1 DAY, '21:30:00'),
        'Quarter-end sales report', 'Pending', NULL);

-- A Manager's undertime
INSERT INTO undertime_requests (employee_id, start_at, end_at, reason, status, assigned_reviewer_id)
VALUES (@elena_id, TIMESTAMP(CURDATE() + INTERVAL 2 DAY, '14:00:00'), TIMESTAMP(CURDATE() + INTERVAL 2 DAY, '17:00:00'),
        'Medical appointment', 'Pending', NULL);

-- Logistics has no manager and no fallback manager, so its requests wait for an Admin.
-- Lia's request is still unclaimed; Mark's is already claimed by the Admin ("Review & Decide").
INSERT INTO leave_requests (employee_id, leave_type_id, balance_year, start_date, end_date,
                            wage_per_day_applied, reason, status, assigned_reviewer_id)
VALUES (@lia_id, @vacation, YEAR(CURDATE() + INTERVAL 12 DAY),
        CURDATE() + INTERVAL 12 DAY, CURDATE() + INTERVAL 14 DAY,
        800.00, 'Moving to a new apartment', 'Pending', NULL),
       (@mark_ernes_id, @vacation, YEAR(CURDATE() + INTERVAL 20 DAY),
        CURDATE() + INTERVAL 20 DAY, CURDATE() + INTERVAL 22 DAY,
        800.00, 'Year-end holiday', 'Pending', @admin_id);

-- Check the result
SELECT d.department_name,
       CONCAT(f.first_name, ' ', f.last_name) AS fallback_manager,
       (SELECT COUNT(*) FROM employees e
         WHERE e.department_id = d.department_id AND e.access_role = 'Employee'
           AND e.employment_status = 'Active' AND e.manager_id IS NULL) AS direct_reports
FROM departments d
LEFT JOIN employees f ON f.employee_id = d.fallback_manager_id
ORDER BY d.department_name;
