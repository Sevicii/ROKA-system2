using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers;

// Only a logged-in Manager can open these pages.
// The review rules (R7) are in Services/RequestService.cs.
[Authorize(Roles = "Manager")]
public class ManagerController : Controller
{
    private readonly RequestService _requests;

    public ManagerController(RequestService requests)
    {
        _requests = requests;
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

    private async Task<IActionResult> Page(string? type)
    {
        ViewData["ManagerNav"] = true;
        ViewData["Title"] = type == null ? "Manager Dashboard" : type + " Requests";
        ViewData["ActiveNav"] = type?.ToLowerInvariant() ?? "dashboard";

        return View("Index", await _requests.BuildManagerPageAsync(CurrentEmployeeId, type));
    }
}
