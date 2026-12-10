-- =============================================================================
-- Upgrade for an EXISTING roka_ems database (keeps your data).
-- Adds the two leave_types columns the Leave Configuration page needs.
-- Not needed if you (re)create the database with 01_create_schema.sql
-- (it already has both columns).
--
-- REQUIRED for an older database: without these columns the Leave Configuration
-- page shows an error and the audit log cannot record leave type changes.
--
-- It is safe to run again: a column that already exists is skipped.
-- It does NOT delete or rebuild anything, and it adds no demo data
-- (the demo values for this page are in 05_seed_admin_demo.sql).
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

-- Check the result
SELECT leave_type_id, leave_type_name, is_paid, default_entitlement_days,
       max_carryover_days, allow_adjustments, is_active
  FROM leave_types
 ORDER BY leave_type_name;
