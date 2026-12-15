using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers;

// A signed-in person's OWN requests.
//   /Requests/MyRequests   Employees file, edit and delete requests here (the same page Managers and Admins use).
//   /Requests/History      Every role's full request history, inside that role's own layout.
// This controller only passes data along; the rules are in Services/RequestService.cs and AdminMyRequestsService.cs.
[Authorize(Roles = Roles.Employee + "," + Roles.Manager + "," + Roles.AdminRoles)]
public class RequestsController : Controller
{
    private readonly RequestService _requests;
    private readonly AdminMyRequestsService _myRequests;
    private readonly AdminRepository _admin;

    public RequestsController(RequestService requests, AdminMyRequestsService myRequests, AdminRepository admin)
    {
        _requests = requests;
        _myRequests = myRequests;
        _admin = admin;
    }

    /// <summary>The logged-in person's id, saved in the login cookie by AccountController.</summary>
    private int CurrentEmployeeId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    // GET: /Requests/History (all roles; the view picks the Employee, Manager or Admin layout)
    [HttpGet]
    public async Task<IActionResult> History()
    {
        if (User.IsInRole(Roles.HrAdmin) || User.IsInRole(Roles.SuperAdmin))
        {
            // The Admin layout's bell, as on every other Admin page.
            var pending = (int)(await _admin.GetStatsAsync(CurrentEmployeeId)).PendingAdminReview;
            ViewData["PendingCount"] = pending;
            ViewData["HasNotifications"] = pending > 0;
        }

        return View("History", await _requests.BuildHistoryPageAsync(CurrentEmployeeId));
    }

    // POST /Requests/Update   (Edit popup on the Dashboard and Request History, sent by wwwroot/js/Dashboard.js)
    // Leave sends startDate / endDate; Overtime and Undertime send startAt / endAt.
    // RequestService.EditAsync checks own request + Pending + active account, whatever the role.
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(string requestId, string? reason, int? leaveTypeId,
                                            DateTime? startDate, DateTime? endDate,
                                            DateTime? startAt, DateTime? endAt)
    {
        var input = new NewRequestInput
        {
            LeaveTypeId = leaveTypeId,
            Start = startDate ?? startAt,
            End = endDate ?? endAt,
            Reason = reason
        };
        return Reply(await _requests.EditAsync(CurrentEmployeeId, requestId, input));
    }

    // POST /Requests/Delete   (Delete popup on the Dashboard and Request History, sent by wwwroot/js/Dashboard.js)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string requestId)
    {
        return Reply(await _requests.DeleteAsync(CurrentEmployeeId, requestId));
    }

    // ------------------------------------------------------------------
    // Employee "My Requests" (Managers and Admins have their own: /Manager/MyRequests, /Admin/MyRequests)
    // ------------------------------------------------------------------

    // GET: /Requests/MyRequests
    [HttpGet, Authorize(Roles = Roles.Employee)]
    public async Task<IActionResult> MyRequests()
    {
        return View("MyRequests", await _myRequests.BuildEmployeePageAsync(CurrentEmployeeId));
    }

    // POST /Requests/CreateMyRequest ("Submit Request" in the New Request popup, sent by wwwroot/js/myrequests.js)
    // Leave may carry one attachment; the 6 MB limit leaves room for the 5 MB file plus the other fields.
    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = Roles.Employee)]
    [RequestSizeLimit(AttachmentRules.RequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentRules.RequestLimitBytes)]
    public async Task<IActionResult> CreateMyRequest(string? type, int? leaveTypeId, DateTime? start, DateTime? end, string? reason,
                                                     IFormFile? attachment)
    {
        var input = new NewRequestInput { LeaveTypeId = leaveTypeId, Start = start, End = end, Reason = reason, Attachment = attachment };
        return Reply(await _myRequests.SubmitForEmployeeAsync(CurrentEmployeeId, type, input));
    }

    // POST /Requests/UpdateMyRequest ("Save Changes" in the Edit popup; Pending requests only)
    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = Roles.Employee)]
    public async Task<IActionResult> UpdateMyRequest(string? requestId, int? leaveTypeId, DateTime? start, DateTime? end, string? reason)
    {
        var input = new NewRequestInput { LeaveTypeId = leaveTypeId, Start = start, End = end, Reason = reason };
        return Reply(await _myRequests.EditAsync(CurrentEmployeeId, MyRequestsAudience.Employee, requestId, input));
    }

    // POST /Requests/DeleteMyRequest ("Delete" in the Delete popup; Pending requests only)
    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = Roles.Employee)]
    public async Task<IActionResult> DeleteMyRequest(string? requestId)
    {
        return Reply(await _myRequests.DeleteAsync(CurrentEmployeeId, MyRequestsAudience.Employee, requestId));
    }

    // ------------------------------------------------------------------

    /// <summary>Sends { message } with the result's status code (200, 400, 404, 409...).</summary>
    private IActionResult Reply(RequestResult result) =>
        StatusCode(result.StatusCode, new { message = result.Message });
}
