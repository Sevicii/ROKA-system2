-- =============================================================================
-- ROKA Employee Leave & Overtime Management - starting data (DEVELOPMENT / DEMO)
-- Run right after 01_create_schema.sql.
--
-- This script seeds ONLY what the app cannot create by itself:
--
--   3 departments    Human Resources, IT, Finance
--                    (the app has no "create department" page; every department
--                    starts WITHOUT a fallback manager, so all three teams show
--                    "Uncovered" on the Team Coverage page)
--
--   2 Super Admins   the app can never create or promote a Super Admin
--                    (workflow section 11: the first Super Admins are set up here).
--                    Two are needed because a Super Admin's own request must be
--                    decided by ANOTHER Super Admin (AdminService R11).
--
--   1 Manager        in IT, but NOT the fallback (coverage) manager of any
--                    department yet. The demo assigns him on Team Coverage.
--
--   Role         Name             Email                      Password       Department
--   Super Admin  Rafael Santos    super.admin@roka.local     Password123!   Human Resources
--   Super Admin  Bianca Lim       super.admin2@roka.local    Password123!   Human Resources
--   Manager      Mark Dela Cruz   mark.delacruz@roka.local   Password123!   IT
--
-- Everything else is created through the app during the demo:
--   * Leave types (Leave Configuration page). Creating a leave type also gives
--     EVERY employee a balance for it, this year and next year
--     (AdminLeaveConfigRepository.AddMissingBalancesAsync), so no balances are seeded here.
--   * HR Admin, Employees (Accounts & Profiles page; each new account also gets
--     its leave balances).
--   * Fallback managers (Team Coverage page), requests, decisions...
--
-- Employee numbers: EMP-0001..EMP-0003 here; the Accounts page continues with
-- EMP-0004, EMP-0005 ... (AdminAccountRepository.CreateAccountAsync).
--
-- These three accounts do NOT have to change their password at first login
-- (must_change_password = FALSE). Accounts created in the app do.
--
-- It is safe to run again: a row that is already there is not added twice.
-- =============================================================================

USE roka_ems;

SET @pwd = '$2a$11$l00aHZtra6UnQqXnn03VzOLURjM..LtxkgaPwij54i.c72OBjYvYi'; -- BCrypt of "Password123!"

-- 1 Departments (no fallback manager yet) ------------------------------------
INSERT INTO departments (department_name, description)
SELECT d.department_name, d.description
  FROM (SELECT 'Human Resources' AS department_name, 'People, payroll and administration' AS description
        UNION ALL SELECT 'IT',      'Information technology and systems'
        UNION ALL SELECT 'Finance', 'Accounting and budgeting') d
 WHERE NOT EXISTS (SELECT 1 FROM departments x WHERE x.department_name = d.department_name);

SET @d_hr = (SELECT department_id FROM departments WHERE department_name = 'Human Resources');
SET @d_it = (SELECT department_id FROM departments WHERE department_name = 'IT');

-- 2 Employees ----------------------------------------------------------------
-- Nobody here reports to anyone (manager_id NULL):
--   Super Admin requests go to the other Super Admin, Manager requests go to an Admin.
INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email,
                       job_title, wage_per_day, employment_type, hire_date, access_role)
SELECT p.employee_no, p.department_id, NULL, p.first_name, p.last_name, p.email,
       p.job_title, p.wage_per_day, 'Regular', p.hire_date, p.access_role
  FROM (SELECT 'EMP-0001' AS employee_no, @d_hr AS department_id, 'Rafael' AS first_name, 'Santos' AS last_name,
               'super.admin@roka.local' AS email, 'System Administrator' AS job_title, 1600.00 AS wage_per_day,
               DATE '2018-01-15' AS hire_date, 'Super Admin' AS access_role
        UNION ALL SELECT 'EMP-0002', @d_hr, 'Bianca', 'Lim',       'super.admin2@roka.local',
               'System Administrator', 1600.00, DATE '2019-02-04', 'Super Admin'
        UNION ALL SELECT 'EMP-0003', @d_it, 'Mark',   'Dela Cruz', 'mark.delacruz@roka.local',
               'IT Manager',           1100.00, DATE '2021-06-14', 'Manager') p
 WHERE NOT EXISTS (SELECT 1 FROM employees e WHERE e.employee_no = p.employee_no OR e.email = p.email);

-- 3 Login accounts (Active, same demo password) ------------------------------
INSERT INTO user_accounts (employee_id, login_email, password_hash, account_status, must_change_password)
SELECT e.employee_id, e.email, @pwd, 'Active', FALSE
  FROM employees e
 WHERE e.employee_no IN ('EMP-0001', 'EMP-0002', 'EMP-0003')
   AND NOT EXISTS (SELECT 1 FROM user_accounts ua WHERE ua.employee_id = e.employee_id);

-- Check the result -----------------------------------------------------------
-- Expected: 3 rows; fallback_manager is NULL for every department.
SELECT d.department_name, d.fallback_manager_id AS fallback_manager
  FROM departments d
 ORDER BY d.department_name;

-- Expected: 3 rows (2 Super Admins in Human Resources, 1 Manager in IT).
SELECT e.employee_no, CONCAT(e.first_name, ' ', e.last_name) AS full_name, e.access_role,
       d.department_name, ua.login_email, ua.account_status
  FROM employees e
  JOIN departments d ON d.department_id = e.department_id
  JOIN user_accounts ua ON ua.employee_id = e.employee_id
 ORDER BY e.employee_no;
