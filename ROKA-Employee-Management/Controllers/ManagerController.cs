using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers;

// Only a logged-in Manager can open these pages.
// The review rules (R7) are in Services/RequestService.cs, the team report rules (R52-R55) in Services/ReportsService.cs.
[Authorize(Roles = "Manager")]
public class ManagerController : Controller
{
    private readonly RequestService _requests;
    private readonly ReportsService _reports;

    public ManagerController(RequestService requests, ReportsService reports)
    {
        _requests = requests;
        _reports = reports;
    }

    private int CurrentEmployeeId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet] public Task<IActionResult> Index() => Page(null);
    [HttpGet] public Task<IActionResult> Leave() => Page(RequestTypes.Leave);
    [HttpGet] public Task<IActionResult> Overtime() => Page(RequestTypes.Overtime);
    [HttpGet] public Task<IActionResult> Undertime() => Page(RequestTypes.Undertime);

    // POST /Manager/Decide   (Approve / Reject popup, sent by wwwroot/js/portal.js)
    // decision is "Approved" or "Rejected"; remarks are required for a rejection.
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Decide(string requestId, string decision, string? remarks)
    {
        var result = await _requests.ReviewAsync(CurrentEmployeeId, requestId, decision, remarks);
        return StatusCode(result.StatusCode, new { message = result.Message });
    }

    // GET: /Manager/Reports?from=2026-12-01&to=2026-12-31&type=&status=   (days and hours only, never money)
    [HttpGet]
    public async Task<IActionResult> Reports([FromQuery] ReportFilterInput filter)
    {
        var model = await _reports.BuildManagerPageAsync(CurrentEmployeeId, filter);
        if (model == null) return RedirectToAction("AccessDenied", "Account", new { returnUrl = "/Manager/Reports" });

        ViewData["ManagerNav"] = true;
        ViewData["Title"] = "Team Report";
        ViewData["ActiveNav"] = "reports";
        return View("Reports", model);
    }

    // GET: /Manager/ReportsExport (same filters as Reports)
    [HttpGet]
    public async Task<IActionResult> ReportsExport([FromQuery] ReportFilterInput filter)
    {
        var result = await _reports.ExportManagerAsync(CurrentEmployeeId, filter);
        if (!result.Ok) return StatusCode(result.StatusCode, result.Message);

        Response.Headers["Cache-Control"] = "no-store";
        return File(result.Content, "text/csv; charset=utf-8", result.FileName);
    }

    private async Task<IActionResult> Page(string? type)
    {
        ViewData["ManagerNav"] = true;
        ViewData["Title"] = type == null ? "Manager Dashboard" : type + " Requests";
        ViewData["ActiveNav"] = type?.ToLowerInvariant() ?? "dashboard";

        return View("Index", await _requests.BuildManagerPageAsync(CurrentEmployeeId, type));
    }
}
