using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers;

public class RequestsController(ApplicationDbContext db, IWebHostEnvironment environment,
    IConfiguration configuration, IDashboardService dashboard, RequestSubmissionService submission)
    : PortalControllerBase(db, environment, configuration)
{
    [HttpGet] public Task<IActionResult> Leave() => Page(RequestTypes.Leave);
    [HttpGet] public Task<IActionResult> Overtime() => Page(RequestTypes.Overtime);
    [HttpGet] public Task<IActionResult> Undertime() => Page(RequestTypes.Undertime);
    [HttpGet] public Task<IActionResult> History() => Page(null);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string type, [Bind(Prefix = "Input")] NewRequestInput input)
    {
        if (!new[] { RequestTypes.Leave, RequestTypes.Overtime, RequestTypes.Undertime }.Contains(type)) return BadRequest();
        if (ModelState.IsValid)
        {
            var result = await submission.SubmitAsync(Actor.EmployeeId, type, input);
            if (result.Outcome == ChangeOutcome.Success)
            {
                TempData["Notice"] = result.Message;
                return RedirectToAction(type);
            }
            ModelState.AddModelError("", result.Message);
        }
        return await Page(type, input);
    }

    private async Task<IActionResult> Page(string? type, NewRequestInput? input = null)
    {
        ViewData["Title"] = type == null ? "Request History" : type + " Requests";
        ViewData["ActiveNav"] = type?.ToLowerInvariant() ?? "history";
        var records = await Db.RequestOverviews.AsNoTracking().Where(r => r.RequesterId == Actor.EmployeeId)
            .OrderByDescending(r => r.SubmittedAt).ThenByDescending(r => r.RequestId).ToListAsync();
        var model = new RequestsPageModel
        {
            Type = type ?? "", IsHistory = type == null,
            Dashboard = (await dashboard.GetDashboardAsync(Actor.EmployeeId, DateTime.Now.Year))!,
            Records = type == null ? records : records.Where(r => r.RequestType == type).ToList(),
            Allowances = await Db.LeaveRequests.Where(r => r.EmployeeId == Actor.EmployeeId)
                .ToDictionaryAsync(r => r.LeaveRequestId, r => r.LeaveAllowance),
            WagePerDay = Actor.WagePerDay, Input = input ?? new()
        };
        return View("Index", model);
    }
}
