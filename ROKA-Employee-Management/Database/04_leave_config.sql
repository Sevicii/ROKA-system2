-- =============================================================================
-- ROKA - Leave Configuration page: two new columns on leave_types (MySQL 8)
--
-- Run this ONCE in MySQL Workbench, on the roka_ems database, after
-- 01_create_schema.sql and 02_seed_login_accounts.sql. It is safe to run again:
-- a column that already exists is skipped and the demo row is only added once.
--
-- It does NOT delete or rebuild anything.
--
--   max_carryover_days  how many unused days an employee may carry into the next year
--                       (0 = "No Carryover"). Stored policy only: the app has no
--                       year-end carryover workflow yet.
--   allow_adjustments   TRUE = HR may add a signed adjustment (+ / - days) to a balance
--                       of this leave type (employee_leave_balances.adjustment_days).
-- =============================================================================
USE roka_ems;

-- 1 max_carryover_days -------------------------------------------------------
SET @sql = IF(
    (SELECT COUNT(*) FROM information_schema.COLUMNS
      WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'leave_types' AND COLUMN_NAME = 'max_carryover_days') = 0,
    'ALTER TABLE leave_types ADD COLUMN max_carryover_days INT NOT NULL DEFAULT 0 AFTER default_entitlement_days',
    'SELECT ''max_carryover_days already exists'' AS info');
PREPARE stmt FROM @sql;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;

-- 2 allow_adjustments --------------------------------------------------------
SET @sql = IF(
    (SELECT COUNT(*) FROM information_schema.COLUMNS
      WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'leave_types' AND COLUMN_NAME = 'allow_adjustments') = 0,
    'ALTER TABLE leave_types ADD COLUMN allow_adjustments BOOLEAN NOT NULL DEFAULT TRUE AFTER max_carryover_days',
    'SELECT ''allow_adjustments already exists'' AS info');
PREPARE stmt FROM @sql;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;

-- 3 Demo data (optional) -----------------------------------------------------
-- Vacation Leave may carry 5 unused days into the next year (only while it is still 0).
UPDATE leave_types
   SET max_carryover_days = 5
 WHERE leave_type_name = 'Vacation Leave'
   AND max_carryover_days = 0;

-- An Inactive leave type, so the Active / Inactive switch on the page has something to show.
-- (It has no balances yet: turning it on creates them for every employee.)
INSERT INTO leave_types (leave_type_name, description, is_paid, default_entitlement_days, max_carryover_days, allow_adjustments, is_active)
SELECT 'Bereavement Leave', 'Death of an immediate family member', TRUE, 3, 0, TRUE, FALSE
 WHERE NOT EXISTS (SELECT 1 FROM leave_types WHERE leave_type_name = 'Bereavement Leave');

-- Check the result
SELECT leave_type_id, leave_type_name, is_paid, default_entitlement_days,
       max_carryover_days, allow_adjustments, is_active
  FROM leave_types
 ORDER BY leave_type_name;
