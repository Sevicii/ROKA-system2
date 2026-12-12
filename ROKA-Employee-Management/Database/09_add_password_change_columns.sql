-- =============================================================================
-- 09 Password change support (upgrade for a database created before this script)
--
--   user_accounts.must_change_password  TRUE after an administrator creates the
--                                       account or resets its password; the user
--                                       must set a new password at next login.
--   user_accounts.password_changed_at   last time the password was changed by its
--                                       owner or reset by an administrator
--                                       (NULL = unchanged since the account was created).
--
-- 01_create_schema.sql already contains these columns. It is safe to run again:
-- each column is only added when it does not exist yet. Existing accounts keep
-- must_change_password = FALSE, so current logins are not interrupted.
-- =============================================================================
USE roka_ems;

SET @sql = IF(
    (SELECT COUNT(*) FROM information_schema.COLUMNS
      WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'user_accounts' AND COLUMN_NAME = 'must_change_password') = 0,
    'ALTER TABLE user_accounts
         ADD COLUMN must_change_password BOOLEAN NOT NULL DEFAULT FALSE AFTER account_status',
    'SELECT ''must_change_password already exists'' AS info');
PREPARE stmt FROM @sql;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;

SET @sql = IF(
    (SELECT COUNT(*) FROM information_schema.COLUMNS
      WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'user_accounts' AND COLUMN_NAME = 'password_changed_at') = 0,
    'ALTER TABLE user_accounts
         ADD COLUMN password_changed_at DATETIME NULL AFTER must_change_password',
    'SELECT ''password_changed_at already exists'' AS info');
PREPARE stmt FROM @sql;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;
