using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers;

// Only a logged-in Admin (HR Admin) can open these pages. Anyone else is sent
// to their own dashboard by AccountController.AccessDenied.
// The dashboard rules (R10-R13) are in Services/AdminService.cs,
// the account rules (R14-R20) in Services/AdminAccountService.cs,
// the leave type rules (R21-R26) in Services/AdminLeaveConfigService.cs,
// the team coverage rules (R28-R34) in Services/AdminCoverageService.cs,
// the My Requests rules (R35-R39) in Services/AdminMyRequestsService.cs,
// the Audit Log rules (R40-R44) in Services/AdminAuditLogService.cs,
// the leave balance and carryover rules (R45-R51, R58) in Services/AdminLeaveBalanceService.cs,
// the report rules (R52-R55) in Services/ReportsService.cs,
// the department and Manager availability rules (R60, R61) in Services/AdminCoverageService.cs.
// Every request is also checked against the database by Services/AccountSessionValidator.cs (R59):
// a deactivated or changed account is signed out before it reaches any action here.
// The Admin Review Queue page (R27) reads through AdminService and uses the same Claim and Decide actions.
[Authorize(Roles = Roles.AdminRoles)]
public class AdminController : Controller
{
    private readonly AdminService _admin;
    private readonly AdminAccountService _accounts;
    private readonly AdminLeaveConfigService _leave;
    private readonly AdminCoverageService _coverage;
    private readonly AdminMyRequestsService _myRequests;
    private readonly AdminAuditLogService _auditLog;
    private readonly AdminLeaveBalanceService _balances;
    private readonly ReportsService _reports;

    public AdminController(AdminService admin, AdminAccountService accounts, AdminLeaveConfigService leave,
        AdminCoverageService coverage, AdminMyRequestsService myRequests, AdminAuditLogService auditLog,
        AdminLeaveBalanceService balances, ReportsService reports)
    {
        _admin = admin;
        _accounts = accounts;
        _leave = leave;
        _coverage = coverage;
        _myRequests = myRequests;
        _auditLog = auditLog;
        _balances = balances;
        _reports = reports;
    }

    private int CurrentEmployeeId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    // GET: /Admin
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        return View("Index", await _admin.BuildDashboardAsync(CurrentEmployeeId));
    }

    // POST /Admin/Claim ("Claim & Review" button, sent by wwwroot/js/admin.js)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Claim(string requestId)
    {
        var result = await _admin.ClaimAsync(CurrentEmployeeId, requestId);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/Decide (Approve / Reject in the review popup, sent by wwwroot/js/admin.js)
    // decision is "Approved" or "Rejected"; remarks are required for a rejection.
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Decide(string requestId, string decision, string? remarks)
    {
        var result = await _admin.ReviewAsync(CurrentEmployeeId, requestId, decision, remarks);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // ------------------------------------------------------------------
    // Admin Review Queue (wired up by wwwroot/js/reviewqueue.js, which calls Claim and Decide above)
    // ------------------------------------------------------------------

    // GET: /Admin/ReviewQueue
    [HttpGet]
    public async Task<IActionResult> ReviewQueue()
    {
        return View("ReviewQueue", await _admin.BuildReviewQueueAsync(CurrentEmployeeId));
    }

    // ------------------------------------------------------------------
    // Accounts & Profiles (the buttons are wired up by wwwroot/js/accounts.js)
    // ------------------------------------------------------------------

    // GET: /Admin/Accounts
    [HttpGet]
    public async Task<IActionResult> Accounts()
    {
        return View("Accounts", await _accounts.BuildPageAsync(CurrentEmployeeId));
    }

    // POST /Admin/CreateAccount ("Create Account" popup)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateAccount([FromForm] AccountInput input)
    {
        var result = await _accounts.CreateAsync(CurrentEmployeeId, input);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/UpdateAccount ("Edit" popup)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateAccount([FromForm] AccountInput input)
    {
        var result = await _accounts.UpdateAsync(CurrentEmployeeId, input);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/SetAccountStatus (the Active / Inactive switch in the directory)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetAccountStatus(int employeeId, bool active)
    {
        var result = await _accounts.SetActiveAsync(CurrentEmployeeId, employeeId, active);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/ResetPassword ("Reset password" popup in the directory)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword([FromForm] int employeeId, [FromForm] string? newPassword)
    {
        var result = await _accounts.ResetPasswordAsync(CurrentEmployeeId, employeeId, newPassword);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // ------------------------------------------------------------------
    // Leave Configuration (the buttons are wired up by wwwroot/js/leaveconfig.js)
    // ------------------------------------------------------------------

    // GET: /Admin/LeaveConfig
    [HttpGet]
    public async Task<IActionResult> LeaveConfig()
    {
        return View("LeaveConfig", await _leave.BuildPageAsync(CurrentEmployeeId));
    }

    // POST /Admin/CreateLeaveType ("Add Leave Type" popup)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateLeaveType([FromForm] LeaveTypeInput input)
    {
        var result = await _leave.CreateAsync(CurrentEmployeeId, input);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/UpdateLeaveType ("Edit" popup)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateLeaveType([FromForm] LeaveTypeInput input)
    {
        var result = await _leave.UpdateAsync(CurrentEmployeeId, input);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/SetLeaveTypeStatus (the Active / Inactive switch in the table)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetLeaveTypeStatus(int leaveTypeId, bool active)
    {
        var result = await _leave.SetActiveAsync(CurrentEmployeeId, leaveTypeId, active);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // ------------------------------------------------------------------
    // Leave Balances (the buttons are wired up by wwwroot/js/leavebalances.js)
    // ------------------------------------------------------------------

    // GET: /Admin/LeaveBalances?year=2027
    [HttpGet]
    public async Task<IActionResult> LeaveBalances(int? year)
    {
        return View("LeaveBalances", await _balances.BuildPageAsync(CurrentEmployeeId, year));
    }

    // POST /Admin/UpdateLeaveBalance ("Edit balance" popup)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateLeaveBalance([FromForm] LeaveBalanceInput input)
    {
        var result = await _balances.UpdateAsync(CurrentEmployeeId, input);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/CreateMissingBalances ("Create missing balances" button)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateMissingBalances(int year)
    {
        var result = await _balances.CreateMissingAsync(CurrentEmployeeId, year);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/ApplyCarryover ("Apply Carryover" button, rule R58)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ApplyCarryover(int year)
    {
        var result = await _balances.ApplyCarryoverAsync(CurrentEmployeeId, year);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // ------------------------------------------------------------------
    // Team Coverage (the buttons are wired up by wwwroot/js/coverage.js;
    // departments and Manager availability by wwwroot/js/departments.js)
    // ------------------------------------------------------------------

    // GET: /Admin/Coverage
    [HttpGet]
    public async Task<IActionResult> Coverage()
    {
        return View("Coverage", await _coverage.BuildPageAsync(CurrentEmployeeId));
    }

    // POST /Admin/PreviewCoverage (the "Review change" step of the popup: nothing is saved)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> PreviewCoverage([FromForm] CoverageInput input)
    {
        var (result, preview) = await _coverage.PreviewAsync(CurrentEmployeeId, input);
        if (preview == null) return StatusCode(result.StatusCode, new { message = result.Message });

        return Ok(new
        {
            message = preview.Title,
            lines = preview.Lines,
            noChange = preview.NoChange,
            total = preview.Impact.Total,
            toFallback = preview.Impact.ToFallback,
            toDirectManager = preview.Impact.ToDirectManager,
            toAdminQueue = preview.Impact.ToAdminQueue,
            adminClaimsReleased = preview.Impact.AdminClaimsReleased
        });
    }

    // POST /Admin/SaveCoverage ("Confirm change" in the popup)
    // An empty fallbackManagerId removes the fallback (the team then routes to the Admin queue).
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveCoverage([FromForm] CoverageInput input)
    {
        var result = await _coverage.SaveAsync(CurrentEmployeeId, input);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/CreateDepartment ("New Department" popup, rule R60)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateDepartment([FromForm] DepartmentInput input)
    {
        var result = await _coverage.CreateDepartmentAsync(CurrentEmployeeId, input);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/UpdateDepartment ("Edit department" popup, rule R60)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateDepartment([FromForm] DepartmentInput input)
    {
        var result = await _coverage.UpdateDepartmentAsync(CurrentEmployeeId, input);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/SetDepartmentStatus (Deactivate / Reactivate, rule R60)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetDepartmentStatus(int departmentId, bool active)
    {
        var result = await _coverage.SetDepartmentActiveAsync(CurrentEmployeeId, departmentId, active);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/PreviewAvailability (the confirm step of "Mark away / available": nothing is saved, rule R61)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> PreviewAvailability(int employeeId, bool available)
    {
        var (result, preview) = await _coverage.PreviewAvailabilityAsync(CurrentEmployeeId, employeeId, available);
        if (preview == null) return StatusCode(result.StatusCode, new { message = result.Message });
        return Ok(new { message = preview.Title, lines = preview.Lines, total = preview.Impact.Total });
    }

    // POST /Admin/SetAvailability ("Confirm" in the availability popup, rule R61)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetAvailability(int employeeId, bool available, string? reason)
    {
        var result = await _coverage.SetAvailabilityAsync(CurrentEmployeeId, employeeId, available, reason);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // ------------------------------------------------------------------
    // My Requests (the Admin's own leave, overtime and undertime; wired up by wwwroot/js/myrequests.js)
    // ------------------------------------------------------------------

    // GET: /Admin/MyRequests
    [HttpGet]
    public async Task<IActionResult> MyRequests()
    {
        return View("MyRequests", await _myRequests.BuildPageAsync(CurrentEmployeeId));
    }

    // POST /Admin/CreateMyRequest ("Submit Request" in the New Request popup)
    // Leave sends start / end as dates ("2026-12-22"); Overtime and Undertime send "2026-12-22T18:00".
    // Leave may carry one attachment (multipart, field "attachment"; rules in Services/AttachmentService.cs).
    [HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(AttachmentRules.RequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentRules.RequestLimitBytes)]
    public async Task<IActionResult> CreateMyRequest(string? type, int? leaveTypeId, DateTime? start, DateTime? end, string? reason,
                                                     IFormFile? attachment)
    {
        var input = new NewRequestInput { LeaveTypeId = leaveTypeId, Start = start, End = end, Reason = reason, Attachment = attachment };
        var result = await _myRequests.SubmitAsync(CurrentEmployeeId, type, input);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/UpdateMyRequest ("Save Changes" in the Edit popup; Pending requests only)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateMyRequest(string? requestId, int? leaveTypeId, DateTime? start, DateTime? end, string? reason)
    {
        var input = new NewRequestInput { LeaveTypeId = leaveTypeId, Start = start, End = end, Reason = reason };
        var result = await _myRequests.EditAsync(CurrentEmployeeId, MyRequestsAudience.Admin, requestId, input);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // POST /Admin/DeleteMyRequest ("Delete" in the Delete popup; Pending requests only)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteMyRequest(string? requestId)
    {
        var result = await _myRequests.DeleteAsync(CurrentEmployeeId, MyRequestsAudience.Admin, requestId);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // ------------------------------------------------------------------
    // Audit Log (read only: the log is append-only, there is nothing to save here)
    // ------------------------------------------------------------------

    // GET: /Admin/AuditLog
    [HttpGet]
    public async Task<IActionResult> AuditLog()
    {
        return View("AuditLog", await _auditLog.BuildPageAsync(CurrentEmployeeId));
    }

    // GET /Admin/AuditLogExport?category=decisions&q=hana ("Export CSV"; category and q are optional)
    [HttpGet]
    public async Task<IActionResult> AuditLogExport(string? category, string? q)
    {
        var result = await _auditLog.ExportAsync(CurrentEmployeeId, category, q);
        if (!result.Ok) return StatusCode(result.StatusCode, result.Message);

        Response.Headers["Cache-Control"] = "no-store";
        return File(result.Content, "text/csv; charset=utf-8", result.FileName);
    }

    // ------------------------------------------------------------------
    // Reports (filters are a plain GET form; wwwroot/js/reports.js only adds the CSV link and the search)
    // ------------------------------------------------------------------

    // GET: /Admin/Reports?from=2026-12-01&to=2026-12-31&department=&type=&status=
    [HttpGet]
    public async Task<IActionResult> Reports([FromQuery] ReportFilterInput filter)
    {
        var model = await _reports.BuildAdminPageAsync(CurrentEmployeeId, filter);
        if (model == null) return RedirectToAction("AccessDenied", "Account", new { returnUrl = "/Admin/Reports" });
        return View("Reports", model);
    }

    // GET: /Admin/ReportsExport (same filters as Reports)
    [HttpGet]
    public async Task<IActionResult> ReportsExport([FromQuery] ReportFilterInput filter)
    {
        var result = await _reports.ExportAdminAsync(CurrentEmployeeId, filter);
        if (!result.Ok) return StatusCode(result.StatusCode, result.Message);

        Response.Headers["Cache-Control"] = "no-store";
        return File(result.Content, "text/csv; charset=utf-8", result.FileName);
    }
}
