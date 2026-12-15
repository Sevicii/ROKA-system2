namespace ROKA_Employee_Management.Models
{
    /// <summary>
    /// One row of the database view v_request_overview: a Leave, Overtime or
    /// Undertime request. Filled by Data/RequestRepository.cs.
    /// </summary>
    public class RequestOverview
    {
        public string RequestType { get; set; } = string.Empty;   // Leave / Overtime / Undertime
        public int RequestId { get; set; }
        public int RequesterId { get; set; }
        public string RequesterName { get; set; } = string.Empty;
        public string RequesterRole { get; set; } = string.Empty;  // Employee / Manager / Admin / Super Admin
        public int? LeaveTypeId { get; set; }                     // Leave only
        public string? LeaveTypeName { get; set; }                // Leave only
        public DateTime StartAt { get; set; }
        public DateTime EndAt { get; set; }
        public int? RequestedDays { get; set; }                   // Leave only
        public long? RequestedMinutes { get; set; }               // Overtime / Undertime only
        public string Reason { get; set; } = string.Empty;
        public RequestStatus Status { get; set; }
        public DateTime SubmittedAt { get; set; }
        public int? AssignedReviewerId { get; set; }              // null = waits for an Admin
        public string? AssignedReviewerName { get; set; }
        public int? ReviewedBy { get; set; }
        public string? ReviewerName { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public string? ReviewRemarks { get; set; }
        public bool HasAttachment { get; set; }                   // Leave only: a file was attached (R10)

        public bool IsLeave => RequestType == RequestTypes.Leave;
        public decimal RequestedHours => (RequestedMinutes ?? 0) / 60m;
    }

    /// <summary>The facts about an employee that the request rules need.</summary>
    public class RequesterInfo
    {
        public int EmployeeId { get; set; }
        public string AccessRole { get; set; } = string.Empty;
        public string EmploymentStatus { get; set; } = string.Empty;
        public string? AccountStatus { get; set; }
        public int? ManagerId { get; set; }
        public int? FallbackManagerId { get; set; }
        public decimal WagePerDay { get; set; }
        public bool ReviewAvailable { get; set; }

        /// <summary>The direct manager can review right now (active Manager, not marked away).</summary>
        public bool ManagerEligible { get; set; }

        /// <summary>The department's fallback manager can review right now.</summary>
        public bool FallbackEligible { get; set; }
    }

    /// <summary>One leave balance row from v_employee_leave_balances.</summary>
    public class LeaveBalanceRow
    {
        public int LeaveTypeId { get; set; }
        public string LeaveTypeName { get; set; } = string.Empty;
        public long TotalDays { get; set; }
        public long UsedDays { get; set; }
        public long PendingDays { get; set; }

        public long AvailableDays => Math.Max(0, TotalDays - UsedDays);
    }

    /// <summary>Numbers for the Manager dashboard cards.</summary>
    public class TeamStats
    {
        public long TeamSize { get; set; }
        public long OnLeaveToday { get; set; }
        public long UndertimeToday { get; set; }
        public decimal OvertimeHoursThisMonth { get; set; }
    }
}
