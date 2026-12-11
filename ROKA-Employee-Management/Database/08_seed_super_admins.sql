-- =============================================================================
-- Super Admin accounts (DEVELOPMENT ONLY).
-- Run after 01_create_schema.sql, 02_seed_login_accounts.sql and 05_seed_admin_demo.sql
-- (05 creates the Human Resources department these accounts belong to).
--
-- Role         Email                        Password       Account
-- Super Admin  super.admin@roka.local       Password123!   Active
-- Super Admin  super.admin2@roka.local      Password123!   Active
--
-- Workflow section 11: the first Super Admin is provisioned during controlled
-- initial setup; the app itself can never create, promote or change a Super Admin.
-- This script is that setup step for a development database.
--
-- Why two: a Super Admin's own request must be decided by ANOTHER Super Admin,
-- and HR Admin requests are decided by Super Admins only (AdminService R11).
-- With two accounts both cases can be tried out.
--
-- It is safe to run again: a row that is already there is not added twice.
-- =============================================================================

USE roka_ems;

SET @pwd = '$2a$11$l00aHZtra6UnQqXnn03VzOLURjM..LtxkgaPwij54i.c72OBjYvYi'; -- BCrypt of "Password123!"

-- Human Resources department (05 normally creates it; added here too so this script also works on its own).
INSERT INTO departments (department_name, description)
SELECT 'Human Resources', 'Demo department'
 WHERE NOT EXISTS (SELECT 1 FROM departments WHERE department_name = 'Human Resources');

SET @d_hr = (SELECT department_id FROM departments WHERE department_name = 'Human Resources');

-- 1 Employees (no manager: Super Admin requests go to another Super Admin) ----------
INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email,
                       job_title, wage_per_day, employment_type, hire_date, access_role)
SELECT p.employee_no, @d_hr, NULL, p.first_name, p.last_name, p.email,
       'System Administrator', p.wage_per_day, 'Regular', p.hire_date, 'Super Admin'
  FROM (SELECT 'EMP-0200' AS employee_no, 'Rafael' AS first_name, 'Santos' AS last_name,
               'super.admin@roka.local' AS email, 1600.00 AS wage_per_day, DATE '2018-01-15' AS hire_date
        UNION ALL SELECT 'EMP-0201', 'Bianca', 'Lim', 'super.admin2@roka.local', 1600.00, DATE '2019-02-04') p
 WHERE NOT EXISTS (SELECT 1 FROM employees e WHERE e.employee_no = p.employee_no OR e.email = p.email);

-- 2 Login accounts -------------------------------------------------------------
INSERT INTO user_accounts (employee_id, login_email, password_hash, account_status)
SELECT e.employee_id, e.email, @pwd, 'Active'
  FROM employees e
 WHERE e.employee_no IN ('EMP-0200', 'EMP-0201')
   AND NOT EXISTS (SELECT 1 FROM user_accounts ua WHERE ua.employee_id = e.employee_id);

-- 3 Leave balances (this year and next year), so they can file their own requests ----
INSERT INTO employee_leave_balances (employee_id, leave_type_id, balance_year, entitlement_days)
SELECT e.employee_id, lt.leave_type_id, y.balance_year, lt.default_entitlement_days
  FROM employees e
 CROSS JOIN leave_types lt
 CROSS JOIN (SELECT YEAR(CURDATE()) AS balance_year
             UNION ALL
             SELECT YEAR(CURDATE()) + 1) y
 WHERE lt.is_active = TRUE
   AND e.employee_no IN ('EMP-0200', 'EMP-0201')
   AND NOT EXISTS (SELECT 1 FROM employee_leave_balances b
                    WHERE b.employee_id = e.employee_id
                      AND b.leave_type_id = lt.leave_type_id
                      AND b.balance_year = y.balance_year);

-- Check -------------------------------------------------------------------------
SELECT e.employee_no, CONCAT(e.first_name, ' ', e.last_name) AS name, e.access_role,
       ua.login_email, ua.account_status
  FROM employees e
  JOIN user_accounts ua ON ua.employee_id = e.employee_id
 WHERE e.access_role IN ('Admin', 'Super Admin')
 ORDER BY e.access_role DESC, e.employee_no;
