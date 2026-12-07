using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers;

public class ManagerController(ApplicationDbContext db, IWebHostEnvironment environment,
    IConfiguration configuration, ManagerReviewService review) : PortalControllerBase(db, environment, configuration)
{
    [HttpGet] public Task<IActionResult> Index() => Page(null);
    [HttpGet] public Task<IActionResult> Leave() => Page(RequestTypes.Leave);
    [HttpGet] public Task<IActionResult> Overtime() => Page(RequestTypes.Overtime);
    [HttpGet] public Task<IActionResult> Undertime() => Page(RequestTypes.Undertime);

    private async Task<IActionResult> Page(string? type)
    {
        var model = await review.PageAsync(Actor.EmployeeId, type);
        if (model == null) return StatusCode(403);
        ViewData["ManagerNav"] = true;
        ViewData["Title"] = type == null ? "Manager Dashboard" : type + " Requests";
        ViewData["ActiveNav"] = type?.ToLowerInvariant() ?? "dashboard";
        return View("Index", model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Decide(string requestId, string decision, string? remarks)
    {
        var result = await review.DecideAsync(Actor.EmployeeId, requestId, decision, remarks);
        var body = new { message = result.Message };
        return result.Outcome switch
        {
            ChangeOutcome.Success => Json(body), ChangeOutcome.NotFound => NotFound(body),
            ChangeOutcome.Conflict => Conflict(body), _ => BadRequest(body)
        };
    }
}
