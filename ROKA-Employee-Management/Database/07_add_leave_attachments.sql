-- =============================================================================
-- Upgrade for an EXISTING roka_ems database (keeps your data).
-- Adds the leave_request_attachments table used by the "File Attachment" field
-- of a leave request. Not needed if you (re)create the database with
-- 01_create_schema.sql (it already has this table).
--
-- REQUIRED for an older database: without this table the request pages show an
-- error, because they check which leave requests have a file.
--
-- It is safe to run again: CREATE TABLE IF NOT EXISTS skips an existing table.
-- It does NOT delete or rebuild anything and adds no demo data.
--
-- The files themselves live on disk outside wwwroot (appsettings "Attachments:Path",
-- default App_Data/attachments), never in the database.
-- =============================================================================
USE roka_ems;

CREATE TABLE IF NOT EXISTS leave_request_attachments (
    attachment_id     INT           NOT NULL AUTO_INCREMENT,
    leave_request_id  INT           NOT NULL,
    original_name     VARCHAR(255)  NOT NULL,
    stored_name       VARCHAR(64)   NOT NULL,
    content_type      VARCHAR(100)  NOT NULL,
    size_bytes        INT           NOT NULL,
    uploaded_at       DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT pk_leave_request_attachments PRIMARY KEY (attachment_id),
    CONSTRAINT uq_leave_request_attachments_request UNIQUE (leave_request_id),
    CONSTRAINT uq_leave_request_attachments_stored UNIQUE (stored_name),
    CONSTRAINT fk_leave_request_attachments_request FOREIGN KEY (leave_request_id)
        REFERENCES leave_requests (leave_request_id) ON DELETE CASCADE
) ENGINE = InnoDB;

-- Check the result
SELECT TABLE_NAME, CREATE_TIME
  FROM information_schema.TABLES
 WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'leave_request_attachments';
