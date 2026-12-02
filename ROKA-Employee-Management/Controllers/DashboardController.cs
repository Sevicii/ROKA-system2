using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers
{
    // Add [Authorize] here once cookie authentication is wired up in AccountController.
    public class DashboardController : Controller
    {
        private readonly IDashboardService _dashboard;
        private readonly IConfiguration _config;
        private readonly IWebHostEnvironment _env;

        public DashboardController(IDashboardService dashboard, IConfiguration config, IWebHostEnvironment env)
        {
            _dashboard = dashboard;
            _config = config;
            _env = env;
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

        // Saved requests are read-only (workflow pages 2 and 9): there are no
        // edit or delete endpoints. A correction is a new request.

        // ------------------------------------------------------------------

        /// <summary>
        /// Who is signed in? Once AccountController signs users in with cookie authentication,
        /// put the employee's Id in a ClaimTypes.NameIdentifier claim and this just works.
        /// While developing (no login yet) it falls back to "Dev:EmployeeId" from appsettings.json.
        /// In production an unauthenticated visitor is sent to the login page.
        /// </summary>
        private bool TryGetEmployeeId(out int employeeId)
        {
            if (int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out employeeId))
                return true;

            if (_env.IsDevelopment())
            {
                employeeId = _config.GetValue("Dev:EmployeeId", 1);
                return true;
            }

            employeeId = 0;
            return false;
        }
    }
}
