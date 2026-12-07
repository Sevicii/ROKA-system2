using System.ComponentModel.DataAnnotations;
using ROKA_Employee_Management.Models.Entities;

namespace ROKA_Employee_Management.Models;

public class NewRequestInput
{
    public int? LeaveTypeId { get; set; }
    public DateTime? Start { get; set; }
    public DateTime? End { get; set; }
    [Required, StringLength(1000)]
    public string Reason { get; set; } = "";
}

public class RequestsPageModel
{
    public string Type { get; set; } = RequestTypes.Leave;
    public bool IsHistory { get; set; }
    public DashboardViewModel Dashboard { get; set; } = new();
    public List<RequestOverview> Records { get; set; } = [];
    public Dictionary<int, decimal> Allowances { get; set; } = [];
    public decimal WagePerDay { get; set; }
    public NewRequestInput Input { get; set; } = new();
}

public class ManagerPageModel
{
    public string? Type { get; set; }
    public List<RequestOverview> Records { get; set; } = [];
    public int TeamSize { get; set; }
    public int OnLeaveToday { get; set; }
    public int UndertimeToday { get; set; }
    public int ActiveToday => Math.Max(0, TeamSize - OnLeaveToday - UndertimeToday);
    public decimal OvertimeThisMonth { get; set; }
    public bool CanReview { get; set; }
}
