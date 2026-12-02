using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    public enum LeaveOutcome { Ok, Invalid, NotFound, Conflict }

    /// <summary>Errors is field name -> message (leaveTypeId, startDate, endDate, reason, attachment).</summary>
    public record LeaveResult(
        LeaveOutcome Outcome,
        string? Message = null,
        Dictionary<string, string>? Errors = null)
    {
        public bool Success => Outcome == LeaveOutcome.Ok;
    }

    public record AttachmentFile(string FullPath, string DownloadName, string ContentType);

    public interface ILeaveRequestService
    {
        Task<LeaveRequestsPageViewModel?> GetPageAsync(int employeeId, int year);
        Task<LeaveResult> CreateAsync(int employeeId, LeaveRequestForm form);
        Task<LeaveResult> UpdateAsync(int employeeId, LeaveRequestForm form);
        Task<LeaveResult> DeleteAsync(int employeeId, string requestCode);
        Task<AttachmentFile?> GetAttachmentAsync(int employeeId, int id);
    }
}
