using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers
{
    public class AccountController : Controller
    {
        private readonly UserRepository _users;

        public AccountController(UserRepository users)
        {
            _users = users;
        }

        // GET: /Account/Login
        [HttpGet]
        public IActionResult Login()
        {
            // Already logged in? Skip the form and go to the right dashboard.
            if (Roles.IsKnown(User.FindFirstValue(ClaimTypes.Role)))
                return RedirectToDashboard();

            return View(new LoginViewModel());
        }

        // POST: /Account/Login
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (!ModelState.IsValid)
                return LoginFailed(model, null);

            // 1. Look the account up in the database (Dapper, see Data/UserRepository.cs).
            var user = await _users.FindByEmailAsync(model.Email);

            // 2. Check the password against the stored BCrypt hash.
            //    Same message for "no such email" and "wrong password", so nobody
            //    can use the form to find out which emails have accounts.
            if (user == null || !PasswordMatches(model.Password, user.PasswordHash))
                return LoginFailed(model, "Invalid email or password.");

            // 3. Both the employee record and the login account must be Active.
            if (user.EmploymentStatus != "Active" || user.AccountStatus != "Active")
                return LoginFailed(model, "Your account is inactive. Contact your HR administrator.");

            // 4. Employee, Manager, HR Admin ("Admin") and Super Admin each have a dashboard.
            if (!Roles.IsKnown(user.AccessRole))
                return LoginFailed(model, "There is no dashboard for your role yet.");

            // 5. Log in: save who they are in the login cookie. Pages read these
            //    "claims" back through User (for example User.Identity.Name).
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.EmployeeId.ToString()),
                new(ClaimTypes.Name, user.FullName),
                new(ClaimTypes.Email, user.Email),
                new(ClaimTypes.Role, user.AccessRole)
            };
            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity),
                // "Remember me" keeps the cookie after the browser is closed.
                new AuthenticationProperties { IsPersistent = model.RememberMe });

            // 6. Send them to their own dashboard.
            return RedirectToDashboard(user.AccessRole);
        }

        // POST: /Account/Logout   (the "Log out" button in the profile menu)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            // Deletes the login cookie.
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login", "Account");
        }

        // GET: /Account/AccessDenied?ReturnUrl=/Admin/Accounts
        // Used when someone opens a page for another role (e.g. an Employee opens /Manager).
        // Sends them back to their own dashboard; the layout shows the message as a toast.
        [HttpGet]
        public IActionResult AccessDenied(string? returnUrl)
        {
            TempData[AccessDeniedKey] = AccessDeniedMessage(returnUrl);
            return RedirectToDashboard();
        }

        /// <summary>TempData key read by _DashboardLayout and _AdminLayout.</summary>
        public const string AccessDeniedKey = "AccessDenied";

        /// <summary>Explains who the page is for, based on the part of the app they tried to open.</summary>
        private static string AccessDeniedMessage(string? returnUrl)
        {
            var path = (returnUrl ?? string.Empty).Split('?')[0].Trim('/').ToLowerInvariant();
            var area = path.Split('/')[0];

            var forWhom = area switch
            {
                "admin" => "HR Admin and Super Admin accounts",
                "manager" => "Manager accounts",
                "requests" => "Employee and Manager accounts",
                "dashboard" => "Employee accounts",
                _ => null
            };

            if (area == "attachments")
                return "That attachment belongs to a request you are not involved in, so you've been returned to your dashboard.";

            return forWhom == null
                ? "You don't have access to that page, so you've been returned to your dashboard."
                : $"That page is only for {forWhom}, so you've been returned to your dashboard.";
        }

        // ------------------------------------------------------------------

        /// <summary>Shows the login form again with an error. Never sends the password back.</summary>
        private IActionResult LoginFailed(LoginViewModel model, string? error)
        {
            if (error != null)
                ModelState.AddModelError(string.Empty, error);

            model.Password = string.Empty;
            return View(model);
        }

        private static bool PasswordMatches(string password, string passwordHash)
        {
            try
            {
                return BCrypt.Net.BCrypt.Verify(password, passwordHash);
            }
            catch (BCrypt.Net.SaltParseException)
            {
                return false;
            }
        }

        /// <summary>Managers go to /Manager, Employees to /Dashboard, HR Admins and Super Admins to /Admin. Anyone else back to Login.</summary>
        private IActionResult RedirectToDashboard(string? role = null)
        {
            role ??= User.FindFirstValue(ClaimTypes.Role);

            return role switch
            {
                Roles.Manager => RedirectToAction("Index", "Manager"),
                Roles.Employee => RedirectToAction("Index", "Dashboard"),
                Roles.HrAdmin or Roles.SuperAdmin => RedirectToAction("Index", "Admin"),
                _ => RedirectToAction("Login", "Account")
            };
        }
    }
}
