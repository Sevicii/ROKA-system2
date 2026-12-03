using System.ComponentModel.DataAnnotations;

namespace ROKA_Employee_Management.Models.Entities
{
    public enum RequestType
    {
        Leave,
        Overtime,
        Undertime
    }

    public class Employee
    {
        public int Id { get; set; }

        [Required, MaxLength(100)]
        public string FullName { get; set; } = string.Empty;

        [Required, MaxLength(150)]
        public string Email { get; set; } = string.Empty;

        /// <summary>Pay per day, used for the "Estimated Leave Allowance" (days x daily rate).</summary>
        public decimal DailyRate { get; set; } = 800;

        // TODO (login step): PasswordHash, Role (Employee / Manager), ManagerId ...

        public List<EmployeeRequest> Requests { get; set; } = new();
    }

    /// <summary>Reference data: Vacation Leave = 15 days a year, Sick Leave = 5 ...</summary>
    public class LeaveType
    {
        public int Id { get; set; }

        [Required, MaxLength(50)]
        public string Name { get; set; } = string.Empty;

        public decimal AnnualDays { get; set; }

        /// <summary>Small note on the balance card. "{year}" is replaced with the current year.</summary>
        [MaxLength(100)]
        public string? PolicyNote { get; set; }
    }

    /// <summary>One table for all three kinds of request (Leave, Overtime, Undertime).</summary>
    public class EmployeeRequest
    {
        public int Id { get; set; }                       // shown as "#REQ-014"

        public int EmployeeId { get; set; }
        public Employee Employee { get; set; } = null!;

        public RequestType Type { get; set; }

        // Leave only
        public int? LeaveTypeId { get; set; }
        public LeaveType? LeaveType { get; set; }
        public decimal? Days { get; set; }
        public decimal? Allowance { get; set; }           // Days x the employee's daily rate, saved when filed

        [MaxLength(150)] public string? AttachmentFileName { get; set; }    // name shown to the user
        [MaxLength(80)] public string? AttachmentStoredName { get; set; }  // name on disk (App_Data/leave-attachments)

        // Overtime / Undertime only
        public decimal? Hours { get; set; }
        public TimeOnly? StartTime { get; set; }          // time of day the work started (date is StartDate)
        public TimeOnly? EndTime { get; set; }            // time of day it ended (date is EndDate)

        public DateOnly StartDate { get; set; }
        public DateOnly EndDate { get; set; }             // same as StartDate for a single day

        [Required, MaxLength(250)]
        public string Reason { get; set; } = string.Empty;

        // Set by the MANAGER (the employee side only ever reads this)
        public RequestStatus Status { get; set; } = RequestStatus.Pending;
        [MaxLength(100)] public string? ReviewedBy { get; set; }
        public DateTime? ReviewedAt { get; set; }
        [MaxLength(250)] public string? ManagerRemarks { get; set; }

        public DateTime SubmittedAt { get; set; } = DateTime.Now;
    }
}
