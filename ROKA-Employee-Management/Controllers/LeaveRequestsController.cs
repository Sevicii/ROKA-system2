using Microsoft.AspNetCore.Mvc;

namespace ROKA_Employee_Management.Controllers;

// Preserve bookmarks to the previous leave page after consolidating request workflows.
public class LeaveRequestsController : Controller
{
    [HttpGet]
    public IActionResult Index() => RedirectToAction("Leave", "Requests");
}
