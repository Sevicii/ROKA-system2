namespace ROKA_Employee_Management.Models;

/// <summary>Limits for a leave request attachment (checked in Services/AttachmentService.cs, R10).</summary>
public static class AttachmentRules
{
    public const long MaxBytes = 5 * 1024 * 1024;          // 5 MB
    public const long RequestLimitBytes = 6 * 1024 * 1024; // the whole form, file included
    public const int MaxNameLength = 255;
    public const string Accept = ".pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png";
}

/// <summary>A file that was checked and written to disk, ready to be linked to a leave request.</summary>
public record StoredAttachment(string OriginalName, string StoredName, string ContentType, long SizeBytes);

/// <summary>
/// Who may open a leave request's attachment, and where the file is. Read for the request that was
/// asked for; the file itself belongs to the first segment when the leave was split at Dec 31.
/// </summary>
public class AttachmentAccess
{
    public int LeaveRequestId { get; set; }
    public int RequesterId { get; set; }
    public string RequesterRole { get; set; } = string.Empty;
    public int? AssignedReviewerId { get; set; }
    public int? ReviewedBy { get; set; }
    public int? FirstAssignedReviewerId { get; set; }      // the first segment's reviewer (split leave)
    public int? FirstReviewedBy { get; set; }
    public string? OriginalName { get; set; }               // null = this request has no attachment
    public string? StoredName { get; set; }
    public string? ContentType { get; set; }
    public long SizeBytes { get; set; }
}
