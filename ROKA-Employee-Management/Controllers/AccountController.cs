using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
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
            if (user == null || !PasswordPolicy.Verify(model.Password, user.PasswordHash))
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
            // A new account, or one an administrator just reset, must choose its own password first (R56).
            if (user.MustChangePassword)
                claims.Add(new Claim(MustChangePasswordFilter.ClaimType, "true"));
            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity),
                // "Remember me" keeps the cookie after the browser is closed.
                new AuthenticationProperties { IsPersistent = model.RememberMe });

            // 6. Send them to their own dashboard (or to Change Password when they must change it first).
            if (user.MustChangePassword)
                return RedirectToAction(nameof(ChangePassword));
            return RedirectToDashboard(user.AccessRole);
        }

        // =====================================================================
        // Change Password (every role: Employee, Manager, HR Admin, Super Admin)
        //
        // R56 Own password  The signed-in user changes their own password. Their employee record and
        //                   login must be Active, the current password must match, the new one must
        //                   follow PasswordPolicy, match the confirmation and differ from the current one.
        //                   Saving clears must_change_password and records password_changed_at and the
        //                   audit event account.password_changed in one transaction.
        //                   While must_change_password is set (new account or administrator reset), this
        //                   is the only page the user can open (MustChangePasswordFilter).
        // =====================================================================

        // GET: /Account/ChangePassword   (profile menu "Change password", or forced after login)
        [Authorize]
        [HttpGet]
        public IActionResult ChangePassword()
        {
            return View(new ChangePasswordViewModel { IsForced = MustChangePasswordFilter.IsRequired(User) });
        }

        // POST: /Account/ChangePassword
        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
        {
            model.IsForced = MustChangePasswordFilter.IsRequired(User);

            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var employeeId))
                return RedirectToAction(nameof(Login));

            var user = await _users.FindByIdAsync(employeeId);
            if (user == null)
                return ChangePasswordFailed(model, "Your login account could not be found. Contact your HR administrator.");
            if (user.EmploymentStatus != "Active" || user.AccountStatus != "Active")
                return ChangePasswordFailed(model, "Your account is inactive. Contact your HR administrator.");

            if (string.IsNullOrEmpty(model.CurrentPassword) || !PasswordPolicy.Verify(model.CurrentPassword, user.PasswordHash))
                return ChangePasswordFailed(model, "Your current password is incorrect.", nameof(model.CurrentPassword));

            var policyError = PasswordPolicy.Validate(model.NewPassword);
            if (policyError != null)
                return ChangePasswordFailed(model, policyError, nameof(model.NewPassword));

            if (model.NewPassword != model.ConfirmPassword)
                return ChangePasswordFailed(model, "The new password and its confirmation don't match.", nameof(model.ConfirmPassword));

            if (model.NewPassword == model.CurrentPassword)
                return ChangePasswordFailed(model, "Choose a new password that is different from your current one.", nameof(model.NewPassword));

            await _users.ChangeOwnPasswordAsync(user.EmployeeId, user.FullName, PasswordPolicy.Hash(model.NewPassword));

            // Issue the login cookie again WITHOUT the must-change claim, keeping "Remember me" as it was.
            var current = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            var claims = User.Claims.Where(c => c.Type != MustChangePasswordFilter.ClaimType).ToList();
            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
                new AuthenticationProperties { IsPersistent = current.Properties?.IsPersistent ?? false });

            TempData[NoticeKey] = "Your password was changed.";
            return RedirectToDashboard(user.AccessRole);
        }

        /// <summary>TempData key for the one-time success message shown by _DashboardLayout and _AdminLayout.</summary>
        public const string NoticeKey = "AccountNotice";

        /// <summary>Shows the Change Password form again with an error. Never sends any password back.</summary>
        private IActionResult ChangePasswordFailed(ChangePasswordViewModel model, string error, string? field = null)
        {
            ModelState.AddModelError(field ?? string.Empty, error);
            model.CurrentPassword = model.NewPassword = model.ConfirmPassword = string.Empty;
            return View(nameof(ChangePassword), model);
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
