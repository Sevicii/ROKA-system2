using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Controllers
{
    public class AccountController : Controller
    {
        // GET: /Account/Login
        [HttpGet]
        public IActionResult Login()
        {
            return View(new LoginViewModel());
        }

        // POST: /Account/Login
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Login(LoginViewModel model)
        {
            if (!ModelState.IsValid)
            {
                // Never send the password back to the browser.
                model.Password = string.Empty;
                return View(model);
            }

            // TODO (next step): verify credentials against the database
            // (e.g. IAuthService / ASP.NET Core Identity), sign the user in with
            // cookie authentication and honour model.RememberMe.
            // If the credentials are wrong, add an error and return the view:
            //     ModelState.AddModelError(string.Empty, "Invalid email or password.");
            //     model.Password = string.Empty;
            //     return View(model);

            // TEMPORARY: any valid email + password goes straight to the dashboard
            // so you can test the flow. Remove this once real sign-in exists.
            return RedirectToAction("Index", "Dashboard");
        }

        // POST: /Account/Logout
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Logout()
        {
            // TODO (with cookie authentication): await HttpContext.SignOutAsync();
            // (make this method async Task<IActionResult>).
            return RedirectToAction("Login", "Account");
        }

        // GET: /Account/ForgotPassword  (placeholder so the link doesn't 404)
        [HttpGet]
        public IActionResult ForgotPassword()
        {
            return Content("Forgot password page coming soon.");
        }
    }
}
