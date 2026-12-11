using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers;

// "Change password" in the profile menu. Any logged-in person (Employee, Manager or HR Admin) can change
// their OWN password here; the rules R45-R50 are in Services/PasswordService.cs.
[Authorize]
public class PasswordController : Controller
{
    private readonly PasswordService _passwords;

    public PasswordController(PasswordService passwords)
    {
        _passwords = passwords;
    }

    // POST /Password/Change  (sent by wwwroot/js/changepassword.js)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Change([FromForm] PasswordInput input)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var employeeId))
            return StatusCode(StatusCodes.Status401Unauthorized, new { message = "Your session has ended. Log in again." });

        var (result, field) = await _passwords.ChangeAsync(employeeId, input);

        // Never echo anything the person typed. Only the message and the name of the box to highlight go back.
        return StatusCode(result.StatusCode, new { message = result.Message, field });
    }
}
