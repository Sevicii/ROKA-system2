
USE roka_ems;

ALTER TABLE leave_requests
    ADD COLUMN linked_leave_request_id INT NULL AFTER review_remarks,
    ADD CONSTRAINT fk_leave_requests_linked FOREIGN KEY (linked_leave_request_id)
        REFERENCES leave_requests (leave_request_id) ON DELETE SET NULL;
