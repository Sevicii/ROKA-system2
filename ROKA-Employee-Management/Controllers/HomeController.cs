using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Controllers
{
    public class HomeController : Controller
    {
        // GET: /   There is no landing page: go straight to Login.
        // Login sends anyone who is already signed in on to their own dashboard.
        public IActionResult Index()
        {
            return RedirectToAction("Login", "Account");
        }

        public IActionResult Privacy()
        {
            return View();
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}
