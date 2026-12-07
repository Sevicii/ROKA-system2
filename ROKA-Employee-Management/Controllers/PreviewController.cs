using Microsoft.AspNetCore.Mvc;

namespace ROKA_Employee_Management.Controllers;

public class PreviewController(IWebHostEnvironment environment) : Controller
{
    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult Select(string role)
    {
        if (!environment.IsDevelopment()) return NotFound();
        if (role != "employee" && role != "manager") return BadRequest();
        Response.Cookies.Append("roka-preview", role, new CookieOptions
        { HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = Request.IsHttps, IsEssential = true });
        return RedirectToAction("Index", role == "manager" ? "Manager" : "Dashboard");
    }
}
