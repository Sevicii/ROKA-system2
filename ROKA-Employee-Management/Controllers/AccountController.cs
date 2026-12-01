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
            // cookie authentication, honour model.RememberMe, then redirect:
            //     return RedirectToAction("Index", "Home");
            //
            // Until that exists, show a form-level error so the flow is testable.
            ModelState.AddModelError(string.Empty, "Sign-in is not connected to the database yet.");
            model.Password = string.Empty;
            return View(model);
        }

        // GET: /Account/ForgotPassword  (placeholder so the link doesn't 404)
        [HttpGet]
        public IActionResult ForgotPassword()
        {
            return Content("Forgot password page coming soon.");
        }
    }
}
