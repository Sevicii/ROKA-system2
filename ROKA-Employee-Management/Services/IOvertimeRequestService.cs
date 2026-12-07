using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    public enum OvertimeOutcome { Ok, Invalid, NotFound, Conflict }

    /// <summary>Errors is field name -> message (startAt, endAt, reason).</summary>
    public record OvertimeResult(
        OvertimeOutcome Outcome,
        string? Message = null,
        Dictionary<string, string>? Errors = null)
    {
        public bool Success => Outcome == OvertimeOutcome.Ok;
    }

    public interface IOvertimeRequestService
    {
        Task<OvertimeRequestsPageViewModel?> GetPageAsync(int employeeId, DateTime now);
        Task<OvertimeResult> CreateAsync(int employeeId, OvertimeRequestForm form);
        Task<OvertimeResult> UpdateAsync(int employeeId, OvertimeRequestForm form);
        Task<OvertimeResult> DeleteAsync(int employeeId, string requestCode);
    }
}
