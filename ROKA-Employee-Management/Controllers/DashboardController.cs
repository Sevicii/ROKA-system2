using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Controllers
{
    // Add [Authorize] here once cookie authentication is wired up in AccountController.
    public class DashboardController : Controller
    {
        // GET: /Dashboard
        [HttpGet]
        public IActionResult Index()
        {
            // TODO: replace this sample data with a call to your service / DbContext
            // (filtered by the signed-in employee).
            var model = new DashboardViewModel
            {
                EmployeeName = "Employee",
                RemainingLeaveDays = 14,
                PendingRequests = 5,
                OvertimeHours = 18.5,
                UndertimeRequests = 2,
                HasNotifications = true,
                LeaveBalances = new List<LeaveBalanceItem>
                {
                    new() { Name = "Vacation Leave",  Used = 10, Total = 15 },
                    new() { Name = "Sick Leave",      Used = 4,  Total = 5  },
                    new() { Name = "Emergency Leave", Used = 2,  Total = 3  }
                },
                RecentRequests = new List<RecentRequestItem>
                {
                    new() { RequestId = "#REQ-005", Type = "Leave",     DateAndDuration = "May 20–21 · 2 days", Reason = "Planned vacation",          Status = RequestStatus.Approved },
                    new() { RequestId = "#REQ-004", Type = "Overtime",  DateAndDuration = "May 19 · 2.5 hrs",   Reason = "Client deployment support", Status = RequestStatus.Pending  },
                    new() { RequestId = "#REQ-003", Type = "Undertime", DateAndDuration = "May 16 · 2 hrs",     Reason = "Medical checkup",           Status = RequestStatus.Rejected },
                    new() { RequestId = "#REQ-002", Type = "Undertime", DateAndDuration = "May 13 · 2 hrs",     Reason = "Family appointment",        Status = RequestStatus.Approved },
                    new() { RequestId = "#REQ-001", Type = "Undertime", DateAndDuration = "May 9 · 1 hr",       Reason = "Personal errand",           Status = RequestStatus.Approved }
                }
            };

            return View("Dashboard", model);
        }
    }
}
