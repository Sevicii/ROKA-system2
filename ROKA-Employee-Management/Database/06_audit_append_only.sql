-- =============================================================================
-- ROKA - OPTIONAL: make the audit log append-only inside MySQL itself
-- Place at: Database/06_audit_append_only.sql
--
-- The application only ever INSERTs into audit_events (see Data/AuditWriter.cs). These two triggers make the
-- database refuse any UPDATE or DELETE of an audit entry as well, whoever runs it (the app, MySQL Workbench,
-- a script), which is what the Audit Log page promises ("Immutable Activity Trail").
--
-- Run it once on the roka_ems database (safe to run again). It does not change any data.
-- To remove the protection later:  DROP TRIGGER trg_audit_events_no_update;  DROP TRIGGER trg_audit_events_no_delete;
-- Note: TRUNCATE TABLE and DROP TABLE are not stopped by triggers; keep those rights away from the application's MySQL user.
-- =============================================================================

USE roka_ems;

DROP TRIGGER IF EXISTS trg_audit_events_no_update;
DROP TRIGGER IF EXISTS trg_audit_events_no_delete;

DELIMITER $$

CREATE TRIGGER trg_audit_events_no_update
BEFORE UPDATE ON audit_events
FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000'
        SET MESSAGE_TEXT = 'audit_events is append-only: entries cannot be changed.';
END$$

CREATE TRIGGER trg_audit_events_no_delete
BEFORE DELETE ON audit_events
FOR EACH ROW
BEGIN
    SIGNAL SQLSTATE '45000'
        SET MESSAGE_TEXT = 'audit_events is append-only: entries cannot be deleted.';
END$$

DELIMITER ;
