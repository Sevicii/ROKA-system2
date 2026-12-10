-- =============================================================================
-- Demo data for the Admin Review Queue page (DEVELOPMENT ONLY, optional).
-- Run after 01, 02 and 03 (04 is not needed for this page).
--
-- 03_seed_admin_demo.sql already gives the page five Pending requests. This script adds
-- three requests that the HR Admin has already DECIDED, so the Approved / Rejected tabs and
-- the "Decided This Month" card have something to show:
--
--   Elena Rostova  (Marketing Manager)   Leave      Feb 9-10 this year       Approved
--   Mark Ernes     (Logistics, no mgr)   Undertime  yesterday 15:00-17:00     Approved
--   Lia Gomez      (Logistics, no mgr)   Overtime   yesterday 18:00-21:00     Rejected
--
-- It is safe to run twice: a request that is already there is not added again.
-- =============================================================================

USE roka_ems;

SET @admin_id   = (SELECT employee_id FROM employees WHERE email = 'hr.admin@roka.local');
SET @elena_id   = (SELECT employee_id FROM employees WHERE email = 'elena.rostova@roka.local');
SET @mark_id    = (SELECT employee_id FROM employees WHERE email = 'mark.ernes@roka.local');
SET @lia_id     = (SELECT employee_id FROM employees WHERE email = 'lia.gomez@roka.local');
SET @vacation   = (SELECT leave_type_id FROM leave_types WHERE leave_type_name = 'Vacation Leave');

-- Decisions are dated today (at 00:0x), so they always count for "Decided This Month".

-- 1 Elena's leave: Approved ----------------------------------------------------
INSERT INTO leave_requests (employee_id, leave_type_id, balance_year, start_date, end_date,
                            wage_per_day_applied, reason, status, submitted_at,
                            assigned_reviewer_id, reviewed_by, reviewed_at, review_remarks)
SELECT @elena_id, @vacation, YEAR(CURDATE()),
       STR_TO_DATE(CONCAT(YEAR(CURDATE()), '-02-09'), '%Y-%m-%d'),
       STR_TO_DATE(CONCAT(YEAR(CURDATE()), '-02-10'), '%Y-%m-%d'),
       1400.00, 'Medical check-up (demo)', 'Approved', NOW() - INTERVAL 3 DAY,
       @admin_id, @admin_id, TIMESTAMP(CURDATE(), '00:05:00'), 'Approved. Take care.'
WHERE @elena_id IS NOT NULL AND @admin_id IS NOT NULL AND @vacation IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM leave_requests
                   WHERE employee_id = @elena_id AND reason = 'Medical check-up (demo)');

-- 2 Mark's undertime: Approved ---------------------------------------------------
INSERT INTO undertime_requests (employee_id, start_at, end_at, reason, status, submitted_at,
                                assigned_reviewer_id, reviewed_by, reviewed_at, review_remarks)
SELECT @mark_id, TIMESTAMP(CURDATE() - INTERVAL 1 DAY, '15:00:00'), TIMESTAMP(CURDATE() - INTERVAL 1 DAY, '17:00:00'),
       'Bank errand (demo)', 'Approved', NOW() - INTERVAL 2 DAY,
       @admin_id, @admin_id, TIMESTAMP(CURDATE(), '00:04:00'), NULL
WHERE @mark_id IS NOT NULL AND @admin_id IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM undertime_requests
                   WHERE employee_id = @mark_id AND reason = 'Bank errand (demo)');

-- 3 Lia's overtime: Rejected -----------------------------------------------------
INSERT INTO overtime_requests (employee_id, start_at, end_at, reason, status, submitted_at,
                               assigned_reviewer_id, reviewed_by, reviewed_at, review_remarks)
SELECT @lia_id, TIMESTAMP(CURDATE() - INTERVAL 1 DAY, '18:00:00'), TIMESTAMP(CURDATE() - INTERVAL 1 DAY, '21:00:00'),
       'Inventory count (demo)', 'Rejected', NOW() - INTERVAL 2 DAY,
       @admin_id, @admin_id, TIMESTAMP(CURDATE(), '00:03:00'), 'Overtime was not approved in advance.'
WHERE @lia_id IS NOT NULL AND @admin_id IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM overtime_requests
                   WHERE employee_id = @lia_id AND reason = 'Inventory count (demo)');

-- Check the result: every request in the Admin queue, with its status
SELECT v.request_type, CONCAT(v.requester_name, ' (', v.requester_role, ')') AS requester,
       v.status, v.reviewer_name, v.reviewed_at
  FROM v_request_overview v
 WHERE v.requester_role IN ('Employee', 'Manager')
   AND (v.status = 'Pending' AND (v.assigned_reviewer_id IS NULL OR v.assigned_reviewer_id = @admin_id)
        OR v.reviewed_by = @admin_id)
 ORDER BY v.status, v.submitted_at DESC;
