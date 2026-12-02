namespace ROKA_Employee_Management.Models
{
    /// <summary>One card in "Your Leave Balance".</summary>
    public class LeaveBalanceCard
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public double Total { get; set; }
        public double Available { get; set; }     // Total - approved - pending
        public string Note { get; set; } = string.Empty;
    }

    /// <summary>One row in "Your Leave Requests" (already formatted for display).</summary>
    public class LeaveRequestRow
    {
        public int Id { get; set; }
        public string RequestCode { get; set; } = string.Empty;   // "#REQ-006"
        public int LeaveTypeId { get; set; }
        public string LeaveType { get; set; } = string.Empty;
        public string StartDate { get; set; } = string.Empty;     // yyyy-MM-dd (for the edit form)
        public string EndDate { get; set; } = string.Empty;
        public string DatesText { get; set; } = string.Empty;     // "Jun 12–13"
        public double Days { get; set; }
        public string DurationText { get; set; } = string.Empty;  // "(2 days)"
        public string AllowanceText { get; set; } = string.Empty; // "₱1,600.00"
        public string Reason { get; set; } = string.Empty;
        public RequestStatus Status { get; set; }

        public string SubmittedOn { get; set; } = string.Empty;
        public string? ReviewedBy { get; set; }
        public string? ReviewedOn { get; set; }
        public string? ManagerRemarks { get; set; }
        public string? AttachmentName { get; set; }
    }

    public class LeaveRequestsPageViewModel
    {
        public string EmployeeName { get; set; } = string.Empty;
        public string EmployeeEmail { get; set; } = string.Empty;
        public bool HasNotifications { get; set; }

        public decimal DailyRate { get; set; }
        public string DailyRateText { get; set; } = string.Empty;  // "₱800.00"

        public List<LeaveBalanceCard> Balances { get; set; } = new();
        public List<LeaveRequestRow> Requests { get; set; } = new();
    }

    /// <summary>Fields posted by the "New / Edit Leave Application" form.</summary>
    public class LeaveRequestForm
    {
        public string? RequestId { get; set; }        // "#REQ-006" when editing, empty when new
        public int LeaveTypeId { get; set; }
        public DateOnly? StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        public string? Reason { get; set; }
        public IFormFile? Attachment { get; set; }
    }
}
