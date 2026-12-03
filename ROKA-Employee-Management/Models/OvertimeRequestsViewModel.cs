namespace ROKA_Employee_Management.Models
{
    /// <summary>One row in "Your Overtime Requests" (already formatted for display).</summary>
    public class OvertimeRequestRow
    {
        public int Id { get; set; }
        public string RequestCode { get; set; } = string.Empty;   // "#OT-006"
        public string StartAt { get; set; } = string.Empty;       // yyyy-MM-ddTHH:mm (for the edit form)
        public string EndAt { get; set; } = string.Empty;
        public string DateText { get; set; } = string.Empty;      // "May 22, 2026"
        public string IntervalText { get; set; } = string.Empty;  // "18:00–20:00"
        public string DurationText { get; set; } = string.Empty;  // "2.0 hrs / 120 mins"
        public string Reason { get; set; } = string.Empty;
        public RequestStatus Status { get; set; }

        public string SubmittedOn { get; set; } = string.Empty;
        public string? ReviewedBy { get; set; }
        public string? ReviewedOn { get; set; }
        public string? ManagerRemarks { get; set; }
    }

    public class OvertimeRequestsPageViewModel
    {
        public string EmployeeName { get; set; } = string.Empty;
        public string EmployeeEmail { get; set; } = string.Empty;
        public bool HasNotifications { get; set; }

        // Summary cards
        public double MonthHours { get; set; }      // approved overtime this month ("current billing period")
        public int PendingCount { get; set; }       // overtime requests still waiting for the manager
        public double YearHours { get; set; }       // approved overtime this year

        public List<OvertimeRequestRow> Requests { get; set; } = new();
    }

    /// <summary>Fields posted by the "New / Edit Overtime Request" form.</summary>
    public class OvertimeRequestForm
    {
        public string? RequestId { get; set; }      // "#OT-006" when editing, empty when new
        public DateTime? StartAt { get; set; }      // from <input type="datetime-local">
        public DateTime? EndAt { get; set; }
        public string? Reason { get; set; }
    }
}
