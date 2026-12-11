namespace ROKA_Employee_Management.Models
{
    public enum RequestStatus
    {
        Pending,
        Approved,
        Rejected
    }

    public static class RequestTypes
    {
        public const string Leave = "Leave";
        public const string Overtime = "Overtime";
        public const string Undertime = "Undertime";
    }

    /// <summary>
    /// One leave type's balance for the year, from v_employee_leave_balances.
    /// Total       = entitlement + carryover + adjustment
    /// Used        = days from APPROVED requests
    /// PendingDays = days from requests still waiting for review. Shown for
    ///               information only: Pending requests do not reserve credits,
    ///               and credits are checked again when a request is approved.
    /// Available   = Total - Used
    /// </summary>
    public class LeaveBalanceItem
    {
        public string Name { get; set; } = string.Empty;
        public int Year { get; set; }                     // balance year
        public double Total { get; set; }
        public double Used { get; set; }
        public double PendingDays { get; set; }

        public double Available => Math.Max(0, Total - Used);
        public int Percent => Total <= 0 ? 0 : (int)Math.Round(Available * 100.0 / Total);

        // Bar turns amber at 25% or less, and "empty" when nothing is left.
        public bool IsEmpty => Available <= 0;
        public bool IsLow => !IsEmpty && Percent <= 25;
    }

    public class RecentRequestItem
    {
        public string RequestId { get; set; } = string.Empty;   // "#LV-005", "#OT-002", "#UT-001"
        public int? AttachmentLeaveId { get; set; }              // leave_request_id when a file is attached
        public string Type { get; set; } = string.Empty;        // see RequestTypes
        public string DateAndDuration { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public RequestStatus Status { get; set; }

        // Leave only: which balance it draws from and how many days.
        public string? LeaveType { get; set; }                  // e.g. "Vacation Leave"
        public double? Days { get; set; }

        // Overtime / Undertime only: how many hours.
        public double? Hours { get; set; }

        // Used by the "Request tracker" in the View popup
        public string SubmittedOn { get; set; } = string.Empty;
        public string? ReviewedBy { get; set; }      // name of the reviewer who approved / rejected
        public string? ReviewRemarks { get; set; }   // reviewer's note (required for a rejection)
        public string? ReviewedOn { get; set; }

        // Used by the Edit popup. Leave: yyyy-MM-dd. Overtime / Undertime: yyyy-MM-ddTHH:mm.
        public int? LeaveTypeId { get; set; }
        public string StartValue { get; set; } = string.Empty;
        public string EndValue { get; set; } = string.Empty;

        /// <summary>Only a Pending request can be edited or deleted by its requester.</summary>
        public bool CanChange => Status == RequestStatus.Pending;
    }

    public class LeaveTypeOption
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    public class DashboardViewModel
    {
        public string EmployeeName { get; set; } = string.Empty;
        public string EmployeeEmail { get; set; } = string.Empty;
        public bool HasNotifications { get; set; }

        /// <summary>
        /// Every request in the period being tracked (this year), NEWEST FIRST.
        /// Pending requests can be edited or deleted; reviewed ones are read-only.
        /// </summary>
        public List<RecentRequestItem> Requests { get; set; } = new();

        /// <summary>Active leave types, for the Edit popup.</summary>
        public List<LeaveTypeOption> LeaveTypes { get; set; } = new();

        /// <summary>Balance per leave type and year: this year, then next year when it exists.</summary>
        public List<LeaveBalanceItem> LeaveBalances { get; set; } = new();

        public int CurrentYear { get; set; } = DateTime.Today.Year;

        // ---------------- Calculated values ----------------

        /// <summary>The table shows only the 5 newest requests.</summary>
        public IEnumerable<RecentRequestItem> RecentRequests => Requests.Take(5);

        /// <summary>Remaining Leave card = credits still available across all leave types.</summary>
        public double RemainingLeaveDays => LeaveBalances.Where(b => b.Year == CurrentYear).Sum(b => b.Available);

        /// <summary>Pending Requests card = every request (any type) still waiting for review.</summary>
        public int PendingRequests => Requests.Count(r => r.Status == RequestStatus.Pending);

        /// <summary>Overtime Hours card = APPROVED overtime hours.</summary>
        public double OvertimeHours => Requests
            .Where(r => r.Type == RequestTypes.Overtime && r.Status == RequestStatus.Approved)
            .Sum(r => r.Hours ?? 0);

        /// <summary>Undertime Requests card = APPROVED undertime requests.</summary>
        public int UndertimeRequests => Requests
            .Count(r => r.Type == RequestTypes.Undertime && r.Status == RequestStatus.Approved);
    }
}
