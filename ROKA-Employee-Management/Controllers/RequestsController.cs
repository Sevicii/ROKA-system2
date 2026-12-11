using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers;

// Employees and Managers both file their own requests here.
// This controller only passes data along; the rules are in Services/RequestService.cs.
[Authorize(Roles = "Employee,Manager")]
public class RequestsController : Controller
{
    private readonly RequestService _requests;

    public RequestsController(RequestService requests)
    {
        _requests = requests;
    }

    /// <summary>The logged-in employee's id, saved in the login cookie by AccountController.</summary>
    private int CurrentEmployeeId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet] public Task<IActionResult> Leave() => Page(RequestTypes.Leave);
    [HttpGet] public Task<IActionResult> Overtime() => Page(RequestTypes.Overtime);
    [HttpGet] public Task<IActionResult> Undertime() => Page(RequestTypes.Undertime);
    [HttpGet] public Task<IActionResult> History() => Page(null);

    // POST /Requests/Create   (the "New request" form on the Leave / Overtime / Undertime pages)
    // Leave may carry one attachment (multipart form, Input.Attachment); the 6 MB limit leaves room
    // for the 5 MB file plus the other fields. The file rules are in Services/AttachmentService.cs.
    [HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(AttachmentRules.RequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentRules.RequestLimitBytes)]
    public async Task<IActionResult> Create(string type, [Bind(Prefix = "Input")] NewRequestInput input)
    {
        if (type != RequestTypes.Leave && type != RequestTypes.Overtime && type != RequestTypes.Undertime)
            return BadRequest();

        var result = await _requests.SubmitAsync(CurrentEmployeeId, type, input);

        if (!result.Ok)
        {
            // Show the form again with what was typed and the reason it was refused.
            ModelState.Clear();
            ModelState.AddModelError(string.Empty, result.Message);
            return await Page(type, input);
        }

        TempData["Notice"] = result.Message;
        return RedirectToAction(type);   // Post/Redirect/Get: refreshing the page does not submit twice
    }

    // POST /Requests/Update   (Edit popup, sent by wwwroot/js/Dashboard.js)
    // Leave sends startDate / endDate; Overtime and Undertime send startAt / endAt.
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

    // POST /Requests/Delete   (Delete popup, sent by wwwroot/js/Dashboard.js)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string requestId)
    {
        return Reply(await _requests.DeleteAsync(CurrentEmployeeId, requestId));
    }

    // ------------------------------------------------------------------

    private async Task<IActionResult> Page(string? type, NewRequestInput? input = null)
    {
        ViewData["Title"] = type == null ? "Request History" : type + " Requests";
        ViewData["ActiveNav"] = type?.ToLowerInvariant() ?? "history";

        var model = await _requests.BuildRequestsPageAsync(CurrentEmployeeId, type);
        if (input != null) model.Input = input;
        return View("Index", model);
    }

    /// <summary>Sends { message } with the result's status code (200, 400, 404, 409...).</summary>
    private IActionResult Reply(RequestResult result) =>
        StatusCode(result.StatusCode, new { message = result.Message });
}
