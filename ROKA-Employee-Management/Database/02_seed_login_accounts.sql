-- =============================================================================
-- Demo data (DEVELOPMENT ONLY). Run after 01_create_schema.sql.
--
--   Role      Email                       Password       Account
--   Manager   mark.delacruz@roka.local    Password123!   Active
--   Employee  maria.santos@roka.local     Password123!   Active
--   Employee  juan.reyes@roka.local       Password123!   Inactive
--
-- Maria and Juan report to Mark, so Mark reviews their requests.
-- Every employee gets leave balances for this year and next year.
--
-- It is safe to run again: a row that is already there is not added twice.
-- =============================================================================

USE roka_ems;

-- 1 Department -------------------------------------------------------------
INSERT INTO departments (department_name, description)
SELECT 'Operations', 'Demo department'
 WHERE NOT EXISTS (SELECT 1 FROM departments WHERE department_name = 'Operations');
SET @department_id = (SELECT department_id FROM departments WHERE department_name = 'Operations');

-- 2 Employees --------------------------------------------------------------
INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email,
                       job_title, wage_per_day, employment_type, hire_date, access_role)
SELECT 'EMP-0001', @department_id, NULL, 'Mark', 'Dela Cruz', 'mark.delacruz@roka.local',
       'Operations Manager', 1100.00, 'Regular', '2021-06-14', 'Manager'
 WHERE NOT EXISTS (SELECT 1 FROM employees WHERE employee_no = 'EMP-0001');
SET @manager_id = (SELECT employee_id FROM employees WHERE employee_no = 'EMP-0001');

-- Mark also covers Operations employees who have no direct manager
-- (only when no fallback manager is set yet, so a later change on the Coverage page is kept).
UPDATE departments SET fallback_manager_id = @manager_id
 WHERE department_id = @department_id AND fallback_manager_id IS NULL;

INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email,
                       job_title, wage_per_day, employment_type, hire_date, access_role)
SELECT 'EMP-0002', @department_id, @manager_id, 'Maria', 'Santos', 'maria.santos@roka.local',
       'Operations Associate', 800.00, 'Regular', '2023-02-01', 'Employee'
 WHERE NOT EXISTS (SELECT 1 FROM employees WHERE employee_no = 'EMP-0002');
SET @employee_id = (SELECT employee_id FROM employees WHERE employee_no = 'EMP-0002');

INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email,
                       job_title, wage_per_day, employment_type, hire_date, access_role)
SELECT 'EMP-0003', @department_id, @manager_id, 'Juan', 'Reyes', 'juan.reyes@roka.local',
       'Operations Associate', 800.00, 'Regular', '2024-01-15', 'Employee'
 WHERE NOT EXISTS (SELECT 1 FROM employees WHERE employee_no = 'EMP-0003');
SET @inactive_employee_id = (SELECT employee_id FROM employees WHERE employee_no = 'EMP-0003');

-- 3 Login accounts (BCrypt hashes of "Password123!") -----------------------
INSERT INTO user_accounts (employee_id, login_email, password_hash, account_status)
SELECT a.employee_id, a.login_email, a.password_hash, a.account_status
  FROM (SELECT @manager_id AS employee_id, 'mark.delacruz@roka.local' AS login_email,
               '$2a$11$IvhJrlvP4EKFG0NlpMVdy.JTieA3xcLTkJAbXZoMihoonFqbNnH4G' AS password_hash, 'Active' AS account_status
        UNION ALL
        SELECT @employee_id, 'maria.santos@roka.local',
               '$2a$11$8WrAjJKr5h5Z8Xq5qtw0ZeiIk8UBuMwRJ.Wv5U3.cbRfuzqBxcLsq', 'Active'
        UNION ALL
        SELECT @inactive_employee_id, 'juan.reyes@roka.local',
               '$2a$11$sSYJGZdQTHV24JMk0lck8.zHDEM4Oi1p/EbrLLFP2.Xp/sSX5OIoC', 'Inactive') a
 WHERE NOT EXISTS (SELECT 1 FROM user_accounts ua WHERE ua.employee_id = a.employee_id);

-- 4 Leave types --------------------------------------------------------------
INSERT INTO leave_types (leave_type_name, description, is_paid, default_entitlement_days)
SELECT t.leave_type_name, t.description, t.is_paid, t.default_entitlement_days
  FROM (SELECT 'Vacation Leave' AS leave_type_name, 'Planned time off' AS description,
               TRUE AS is_paid, 15 AS default_entitlement_days
        UNION ALL SELECT 'Sick Leave',      'Illness or medical appointment', TRUE, 15
        UNION ALL SELECT 'Emergency Leave', 'Urgent personal matters',        TRUE, 5) t
 WHERE NOT EXISTS (SELECT 1 FROM leave_types lt WHERE lt.leave_type_name = t.leave_type_name);

-- 5 Leave balances: every employee x every active leave type, this year and
--   next year (so a request filed in December for January also works).
INSERT INTO employee_leave_balances (employee_id, leave_type_id, balance_year, entitlement_days)
SELECT e.employee_id, lt.leave_type_id, y.balance_year, lt.default_entitlement_days
  FROM employees e
 CROSS JOIN leave_types lt
 CROSS JOIN (SELECT YEAR(CURDATE()) AS balance_year
             UNION ALL
             SELECT YEAR(CURDATE()) + 1) y
 WHERE lt.is_active = TRUE
   AND NOT EXISTS (SELECT 1 FROM employee_leave_balances b
                    WHERE b.employee_id = e.employee_id
                      AND b.leave_type_id = lt.leave_type_id
                      AND b.balance_year = y.balance_year);

-- Check the result
SELECT e.employee_id, CONCAT(e.first_name, ' ', e.last_name) AS full_name,
       e.access_role, ua.login_email, ua.account_status
  FROM user_accounts ua
  JOIN employees e ON e.employee_id = ua.employee_id;
