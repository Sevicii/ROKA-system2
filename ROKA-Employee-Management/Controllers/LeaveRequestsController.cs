using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers
{
    // Add [Authorize] here once cookie authentication is wired up in AccountController.
    public class LeaveRequestsController : EmployeeControllerBase
    {
        private const long MaxRequestBytes = 6 * 1024 * 1024;   // 5 MB file + the form fields

        private readonly ILeaveRequestService _leave;

        public LeaveRequestsController(ILeaveRequestService leave, IConfiguration config, IWebHostEnvironment env)
            : base(config, env)
        {
            _leave = leave;
        }

        // GET: /LeaveRequests
        [HttpGet]
        public async Task<IActionResult> Index()
        {
            if (!TryGetEmployeeId(out var employeeId))
                return RedirectToAction("Login", "Account");

            var model = await _leave.GetPageAsync(employeeId, DateTime.Now.Year);
            if (model == null)
                return NotFound("No employee found for this account.");

            return View("Leave", model);
        }

        // POST: /LeaveRequests/Create   (called by leave-requests.js)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(MaxRequestBytes)]
        public async Task<IActionResult> Create([FromForm] LeaveRequestForm form)
        {
            if (!TryGetEmployeeId(out var employeeId)) return Unauthorized();

            return ToResponse(await _leave.CreateAsync(employeeId, form));
        }

        // POST: /LeaveRequests/Update   (called by leave-requests.js)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(MaxRequestBytes)]
        public async Task<IActionResult> Update([FromForm] LeaveRequestForm form)
        {
            if (!TryGetEmployeeId(out var employeeId)) return Unauthorized();

            return ToResponse(await _leave.UpdateAsync(employeeId, form));
        }

        // POST: /LeaveRequests/Delete   (called by leave-requests.js)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(string requestId)
        {
            if (!TryGetEmployeeId(out var employeeId)) return Unauthorized();

            return ToResponse(await _leave.DeleteAsync(employeeId, requestId));
        }

        // GET: /LeaveRequests/Attachment/6   (owner only)
        [HttpGet]
        public async Task<IActionResult> Attachment(int id)
        {
            if (!TryGetEmployeeId(out var employeeId)) return Unauthorized();

            var file = await _leave.GetAttachmentAsync(employeeId, id);
            if (file == null) return NotFound();

            return PhysicalFile(file.FullPath, file.ContentType, file.DownloadName);
        }

        // ------------------------------------------------------------------

        // On success the message is kept in TempData, so the page shows it after it reloads.
        private IActionResult ToResponse(LeaveResult result)
        {
            if (result.Success)
            {
                TempData["Toast"] = result.Message;
                return Json(new { success = true });
            }

            var body = new { message = result.Message, errors = result.Errors };

            if (result.Outcome == LeaveOutcome.NotFound) return NotFound(body);
            if (result.Outcome == LeaveOutcome.Conflict) return Conflict(body);
            return BadRequest(body);
        }
    }
}
