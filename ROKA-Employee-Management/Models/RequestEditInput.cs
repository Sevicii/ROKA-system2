namespace ROKA_Employee_Management.Models
{
    /// <summary>
    /// Posted by the Edit popup for one of the user's own Pending requests.
    /// Leave uses LeaveTypeId, StartDate and EndDate (yyyy-MM-dd);
    /// overtime and undertime use StartAt and EndAt (yyyy-MM-ddTHH:mm).
    /// </summary>
    public class RequestEditInput
    {
        /// <summary>"#LV-005", "#OT-002" or "#UT-001".</summary>
        public string RequestId { get; set; } = string.Empty;

        public int? LeaveTypeId { get; set; }
        public string? StartDate { get; set; }
        public string? EndDate { get; set; }

        public string? StartAt { get; set; }
        public string? EndAt { get; set; }

        public string? Reason { get; set; }
    }
}
