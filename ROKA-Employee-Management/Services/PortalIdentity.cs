using System.Security.Claims;

namespace ROKA_Employee_Management.Services;

public static class PortalIdentity
{
    public static int? EmployeeId(HttpContext context, IWebHostEnvironment environment, IConfiguration configuration)
    {
        if (context.User.Identity?.IsAuthenticated == true &&
            int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return id;
        if (!environment.IsDevelopment()) return null;
        // This is only a local development preview, never an authentication mechanism.
        return context.Request.Cookies["roka-preview"] == "manager"
            ? configuration.GetValue("Dev:ManagerId", 3)
            : configuration.GetValue("Dev:EmployeeId", 4);
    }
}
