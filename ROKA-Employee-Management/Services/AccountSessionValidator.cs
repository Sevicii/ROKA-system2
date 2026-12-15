using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using ROKA_Employee_Management.Data;

namespace ROKA_Employee_Management.Services;

/// <summary>
/// R59 Live session check. The login cookie is only a copy of who the user was at login. On EVERY request
/// this compares it with the database and signs the user out when
///   - the employee record or the login account is no longer Active (deactivated while logged in),
///   - the access role changed (for example an HR Admin was made a Manager), or
///   - an administrator reset the password (must_change_password is TRUE but the cookie does not know it yet).
/// After the sign-out the [Authorize] pages send them to the login page, which applies the normal rules again.
/// Registered in Program.cs as the cookie's OnValidatePrincipal event (the ASP.NET Core way to react to
/// back-end changes). This is what keeps a deactivated Admin out of every Admin page, not only out of the
/// actions that already check R10 / R14 / R28 / R40 / R45 themselves.
/// </summary>
public static class AccountSessionValidator
{
    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        // Files (css, js, images) carry no user data, so they do not need a database round trip.
        if (Path.HasExtension(context.HttpContext.Request.Path.Value)) return;

        var principal = context.Principal;
        if (principal == null || !int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var employeeId))
        {
            await RejectAsync(context);
            return;
        }

        var users = context.HttpContext.RequestServices.GetRequiredService<UserRepository>();
        var user = await users.FindByIdAsync(employeeId);

        var stillValid = user != null
                         && user.EmploymentStatus == "Active"
                         && user.AccountStatus == "Active"
                         && user.AccessRole == principal.FindFirstValue(ClaimTypes.Role)
                         && (!user.MustChangePassword || MustChangePasswordFilter.IsRequired(principal));

        if (!stillValid) await RejectAsync(context);
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }
}
