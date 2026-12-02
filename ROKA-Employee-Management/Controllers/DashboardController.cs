using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers
{
    // Add [Authorize] here once cookie authentication is wired up in AccountController.
    public class DashboardController : EmployeeControllerBase
    {
        private readonly IDashboardService _dashboard;

        public DashboardController(IDashboardService dashboard, IConfiguration config, IWebHostEnvironment env)
            : base(config, env)
        {
            _dashboard = dashboard;
        }

        // GET: /Dashboard
        [HttpGet]
        public async Task<IActionResult> Index()
        {
            if (!TryGetEmployeeId(out var employeeId))
                return RedirectToAction("Login", "Account");

            var model = await _dashboard.GetDashboardAsync(employeeId, DateTime.Now.Year);
            if (model == null)
                return NotFound("No employee found for this account.");

            return View("Dashboard", model);
        }

        // POST: /Dashboard/DeleteRequest   (called by dashboard.js)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteRequest(string requestId)
        {
            if (!TryGetEmployeeId(out var employeeId)) return Unauthorized();

            return ToResponse(await _dashboard.DeleteRequestAsync(employeeId, requestId));
        }

        // POST: /Dashboard/UpdateRequest   (called by dashboard.js)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateRequest(string requestId, string reason)
        {
            if (!TryGetEmployeeId(out var employeeId)) return Unauthorized();

            return ToResponse(await _dashboard.UpdateReasonAsync(employeeId, requestId, reason));
        }

        private IActionResult ToResponse(ServiceResult result)
        {
            if (result.Success)
                return Json(new { success = true, reason = result.Value });

            if (result.Outcome == ServiceOutcome.NotFound)
                return NotFound(new { message = result.Message });

            if (result.Outcome == ServiceOutcome.Conflict)
                return Conflict(new { message = result.Message });

            return BadRequest(new { message = result.Message });
        }
    }
}
