
USE roka_ems;

SET @sql = IF(
    (SELECT COUNT(*) FROM information_schema.COLUMNS
      WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'leave_requests' AND COLUMN_NAME = 'linked_leave_request_id') = 0,
    'ALTER TABLE leave_requests
         ADD COLUMN linked_leave_request_id INT NULL AFTER review_remarks,
         ADD CONSTRAINT fk_leave_requests_linked FOREIGN KEY (linked_leave_request_id)
             REFERENCES leave_requests (leave_request_id) ON DELETE SET NULL',
    'SELECT ''linked_leave_request_id already exists'' AS info');
PREPARE stmt FROM @sql;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;
