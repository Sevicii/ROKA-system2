using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ROKA_Employee_Management.Services;

/// <summary>
/// R56 forced change: while the login cookie carries the must-change-password claim (set at login when
/// user_accounts.must_change_password is TRUE: a new account, or an administrator reset the password),
/// every page except Change Password, Log out, Login and Access Denied sends the user to Change Password.
/// Registered for all controllers in Program.cs.
/// </summary>
public class MustChangePasswordFilter : IActionFilter
{
    /// <summary>Claim type written by AccountController.Login.</summary>
    public const string ClaimType = "roka:must_change_password";

    private static readonly HashSet<string> AllowedAccountActions =
        new(StringComparer.OrdinalIgnoreCase) { "ChangePassword", "Logout", "Login", "AccessDenied" };

    public static bool IsRequired(System.Security.Claims.ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && user.HasClaim(ClaimType, "true");

    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (!IsRequired(context.HttpContext.User)) return;

        var values = context.RouteData.Values;
        var controller = values["controller"]?.ToString();
        var action = values["action"]?.ToString();
        if (string.Equals(controller, "Account", StringComparison.OrdinalIgnoreCase)
            && action != null && AllowedAccountActions.Contains(action))
            return;

        var request = context.HttpContext.Request;
        var wantsJson = request.Headers.XRequestedWith == "XMLHttpRequest"
                        || request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase)
                        || !HttpMethods.IsGet(request.Method);

        context.Result = wantsJson
            ? new ObjectResult(new { message = "You must change your password before continuing." }) { StatusCode = StatusCodes.Status403Forbidden }
            : new RedirectToActionResult("ChangePassword", "Account", null);
    }

    public void OnActionExecuted(ActionExecutedContext context) { }
}
