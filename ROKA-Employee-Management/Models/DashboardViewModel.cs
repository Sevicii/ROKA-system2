namespace ROKA_Employee_Management.Models
{
    public enum RequestStatus
    {
        Pending,
        Approved,
        Rejected
    }

    public class LeaveBalanceItem
    {
        public string Name { get; set; } = string.Empty;
        public int Used { get; set; }      // shown as "Used/Total days" (e.g. 10/15)
        public int Total { get; set; }

        public int Percent => Total <= 0 ? 0 : (int)Math.Round(Used * 100.0 / Total);
    }

    public class RecentRequestItem
    {
        public string RequestId { get; set; } = string.Empty;   // "#REQ-005"
        public string Type { get; set; } = string.Empty;        // Leave / Overtime / Undertime
        public string DateAndDuration { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public RequestStatus Status { get; set; }
    }

    public class DashboardViewModel
    {
        public string EmployeeName { get; set; } = string.Empty;

        // Stat cards
        public int RemainingLeaveDays { get; set; }
        public int PendingRequests { get; set; }
        public double OvertimeHours { get; set; }
        public int UndertimeRequests { get; set; }
        public bool HasNotifications { get; set; }

        public List<LeaveBalanceItem> LeaveBalances { get; set; } = new();
        public List<RecentRequestItem> RecentRequests { get; set; } = new();
    }
}
