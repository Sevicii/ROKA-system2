using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers;

// Downloads of leave request attachments. The files are stored outside wwwroot, so this is the only way
// to read one; who may open which file (R11) is decided in Services/AttachmentService.cs.
[Authorize]
public class AttachmentsController : Controller
{
    private readonly AttachmentService _attachments;

    public AttachmentsController(AttachmentService attachments)
    {
        _attachments = attachments;
    }

    private int CurrentEmployeeId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    // GET /Attachments/Leave/12   (12 = leave_request_id; a split leave's second segment shows the first one's file)
    [HttpGet("Attachments/Leave/{id:int}")]
    public async Task<IActionResult> Leave(int id)
    {
        var result = await _attachments.OpenAsync(CurrentEmployeeId, id);
        if (result.StatusCode == 403) return Forbid();
        if (result.StatusCode != 200 || result.Path == null) return NotFound();

        // Always a download, never shown inline, and the browser must not guess another type.
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, no-store";
        return PhysicalFile(result.Path, result.ContentType ?? "application/octet-stream", result.DownloadName ?? "attachment");
    }
}
