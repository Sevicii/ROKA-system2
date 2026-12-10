-- =============================================================================
-- Upgrade for an EXISTING roka_ems database (keeps your data).
-- Adds the link between the segments of a leave request split at 31 December.
-- Not needed if you (re)create the database with 01_create_schema.sql.
-- =============================================================================
USE roka_ems;

ALTER TABLE leave_requests
    ADD COLUMN linked_leave_request_id INT NULL AFTER review_remarks,
    ADD CONSTRAINT fk_leave_requests_linked FOREIGN KEY (linked_leave_request_id)
        REFERENCES leave_requests (leave_request_id) ON DELETE SET NULL;
