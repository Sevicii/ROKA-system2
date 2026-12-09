using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers
{
    // Only a logged-in Employee can open this page. Anyone else is redirected
    // (not logged in -> Login page, other role -> their own dashboard).
    // Edit / Delete buttons on this page post to RequestsController (Update / Delete).
    [Authorize(Roles = "Employee")]
    public class DashboardController : Controller
    {
        private readonly RequestService _requests;

        public DashboardController(RequestService requests)
        {
            _requests = requests;
        }

        // GET: /Dashboard
        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var employeeId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            return View("Dashboard", await _requests.BuildDashboardAsync(employeeId));
        }
    }
}
