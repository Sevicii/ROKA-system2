using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers
{
    // Add [Authorize] here once cookie authentication is wired up in AccountController.
    public class OvertimeRequestsController : EmployeeControllerBase
    {
        private readonly IOvertimeRequestService _overtime;

        public OvertimeRequestsController(IOvertimeRequestService overtime, IConfiguration config, IWebHostEnvironment env)
            : base(config, env)
        {
            _overtime = overtime;
        }

        // GET: /OvertimeRequests
        [HttpGet]
        public async Task<IActionResult> Index()
        {
            if (!TryGetEmployeeId(out var employeeId))
                return RedirectToAction("Login", "Account");

            var model = await _overtime.GetPageAsync(employeeId, DateTime.Now);
            if (model == null)
                return NotFound("No employee found for this account.");

            return View("Overtime", model);
        }

        // POST: /OvertimeRequests/Create   (called by overtime-requests.js)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create([FromForm] OvertimeRequestForm form)
        {
            if (!TryGetEmployeeId(out var employeeId)) return Unauthorized();

            return ToResponse(await _overtime.CreateAsync(employeeId, form));
        }

        // POST: /OvertimeRequests/Update   (called by overtime-requests.js)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Update([FromForm] OvertimeRequestForm form)
        {
            if (!TryGetEmployeeId(out var employeeId)) return Unauthorized();

            return ToResponse(await _overtime.UpdateAsync(employeeId, form));
        }

        // POST: /OvertimeRequests/Delete   (called by overtime-requests.js)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(string requestId)
        {
            if (!TryGetEmployeeId(out var employeeId)) return Unauthorized();

            return ToResponse(await _overtime.DeleteAsync(employeeId, requestId));
        }

        // ------------------------------------------------------------------

        // On success the message is kept in TempData, so the page shows it after it reloads.
        private IActionResult ToResponse(OvertimeResult result)
        {
            if (result.Success)
            {
                TempData["Toast"] = result.Message;
                return Json(new { success = true });
            }

            var body = new { message = result.Message, errors = result.Errors };

            if (result.Outcome == OvertimeOutcome.NotFound) return NotFound(body);
            if (result.Outcome == OvertimeOutcome.Conflict) return Conflict(body);
            return BadRequest(body);
        }
    }
}
