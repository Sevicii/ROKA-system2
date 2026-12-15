namespace ROKA_Employee_Management.Models;

/// <summary>
/// What the "New request" form (and the Edit popup) sends. Leave uses dates only;
/// Overtime / Undertime use date and time. The rules for these values are checked
/// in Services/RequestService.cs, not here.
/// </summary>
public class NewRequestInput
{
    public int? LeaveTypeId { get; set; }
    public DateTime? Start { get; set; }
    public DateTime? End { get; set; }
    public string? Reason { get; set; }
    public IFormFile? Attachment { get; set; }   // Leave only, optional (RequestService R10)
}

/// <summary>Request History (/Requests/History): every request of the signed-in person, all types, any role.</summary>
public class RequestsPageModel
{
    /// <summary>Leave types and balances for the Edit popup (_RequestDialogs).</summary>
    public DashboardViewModel Dashboard { get; set; } = new();
    public List<RequestOverview> Records { get; set; } = [];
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
