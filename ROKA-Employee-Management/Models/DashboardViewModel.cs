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

    /// <summary>Yearly allowance for one leave type (e.g. Vacation Leave = 15 days).</summary>
    public class LeaveAllowance
    {
        public string Name { get; set; } = string.Empty;
        public double Total { get; set; }
    }

    /// <summary>
    /// One leave type, already calculated from the requests.
    /// Total       = yearly allowance
    /// Used        = days from requests the manager APPROVED
    /// PendingDays = days from requests still waiting for the manager (held, not yet used)
    /// Available   = what the employee can still file for
    /// </summary>
    public class LeaveBalanceItem
    {
        public string Name { get; set; } = string.Empty;
        public double Total { get; set; }
        public double Used { get; set; }
        public double PendingDays { get; set; }

        public double Available => Math.Max(0, Total - Used - PendingDays);
        public int Percent => Total <= 0 ? 0 : (int)Math.Round(Available * 100.0 / Total);

        // Bar turns amber at 25% or less, and "empty" when nothing is left.
        public bool IsEmpty => Available <= 0;
        public bool IsLow => !IsEmpty && Percent <= 25;
    }

    public class RecentRequestItem
    {
        public string RequestId { get; set; } = string.Empty;   // "#REQ-005"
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
        public string? ReviewedBy { get; set; }      // the manager who approved / rejected
        public string? ManagerRemarks { get; set; }  // optional note from the manager
        public string? ReviewedOn { get; set; }
    }

    public class DashboardViewModel
    {
        public string EmployeeName { get; set; } = string.Empty;
        public string EmployeeEmail { get; set; } = string.Empty;
        public bool HasNotifications { get; set; }

        /// <summary>
        /// Every request in the period being tracked (e.g. this year / current cut-off),
        /// NEWEST FIRST. All the numbers below are calculated from this one list.
        /// </summary>
        public List<RecentRequestItem> Requests { get; set; } = new();

        /// <summary>Yearly allowance per leave type.</summary>
        public List<LeaveAllowance> LeaveAllowances { get; set; } = new();

        // ---------------- Calculated values ----------------

        /// <summary>The table shows only the 5 newest requests.</summary>
        public IEnumerable<RecentRequestItem> RecentRequests => Requests.Take(5);

        /// <summary>Leave bars: Used / Pending are summed from the Leave requests of each type.</summary>
        public List<LeaveBalanceItem> LeaveBalances => LeaveAllowances
            .Select(a => new LeaveBalanceItem
            {
                Name = a.Name,
                Total = a.Total,
                Used = Requests
                    .Where(r => r.Type == RequestTypes.Leave && r.LeaveType == a.Name && r.Status == RequestStatus.Approved)
                    .Sum(r => r.Days ?? 0),
                PendingDays = Requests
                    .Where(r => r.Type == RequestTypes.Leave && r.LeaveType == a.Name && r.Status == RequestStatus.Pending)
                    .Sum(r => r.Days ?? 0)
            })
            .ToList();

        /// <summary>Remaining Leave card = everything still available across all leave types.</summary>
        public double RemainingLeaveDays => LeaveBalances.Sum(b => b.Available);

        /// <summary>Pending Requests card = every request (any type) still waiting for the manager.</summary>
        public int PendingRequests => Requests.Count(r => r.Status == RequestStatus.Pending);

        /// <summary>Overtime Hours card = hours of overtime the manager APPROVED.</summary>
        public double OvertimeHours => Requests
            .Where(r => r.Type == RequestTypes.Overtime && r.Status == RequestStatus.Approved)
            .Sum(r => r.Hours ?? 0);

        /// <summary>Undertime Requests card = undertime requests the manager APPROVED.</summary>
        public int UndertimeRequests => Requests
            .Count(r => r.Type == RequestTypes.Undertime && r.Status == RequestStatus.Approved);
    }
}
