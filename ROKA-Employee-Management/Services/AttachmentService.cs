using System.Text.RegularExpressions;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// Leave request attachments: checking, storing, deleting and serving the file.
    ///
    /// R10 Attachment   Leave requests only, at most one file, PDF / JPG / PNG, at most 5 MB. The
    ///                  extension, the declared content type AND the first bytes of the file (the
    ///                  "magic number") must all agree, so a renamed .exe is refused. The file is
    ///                  stored outside wwwroot under a random name, so it can only be read through
    ///                  AttachmentsController, which checks R11.
    /// R11 Who may open The requester; the Manager / Admin the request is assigned to or who decided
    ///                  it; and an HR Admin / Super Admin for requests in their review scope
    ///                  (AdminService.IsInAdminScope, except that being the requester is enough).
    ///                  The viewer's record and login must be Active.
    /// </summary>
    public class AttachmentService
    {
        private static readonly Dictionary<string, (string ContentType, byte[][] Magic)> Allowed = new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = ("application/pdf", new[] { "%PDF"u8.ToArray() }),
            [".png"] = ("image/png", new[] { new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A } }),
            [".jpg"] = ("image/jpeg", new[] { new byte[] { 0xFF, 0xD8, 0xFF } }),
            [".jpeg"] = ("image/jpeg", new[] { new byte[] { 0xFF, 0xD8, 0xFF } })
        };

        // Stored names are always "<32 hex>.<ext>", so a stored name can never point outside the folder.
        private static readonly Regex StoredNamePattern = new("^[a-f0-9]{32}\\.(pdf|png|jpg|jpeg)$", RegexOptions.Compiled);

        private readonly AttachmentRepository _attachments;
        private readonly RequestRepository _requests;
        private readonly ILogger<AttachmentService> _logger;
        private readonly string _folder;

        public AttachmentService(AttachmentRepository attachments, RequestRepository requests,
                                 IConfiguration configuration, IWebHostEnvironment environment, ILogger<AttachmentService> logger)
        {
            _attachments = attachments;
            _requests = requests;
            _logger = logger;

            var configured = configuration["Attachments:Path"];
            _folder = string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(environment.ContentRootPath, "App_Data", "attachments")
                : Path.GetFullPath(configured, environment.ContentRootPath);
        }

        // =====================================================================
        // R10: check and store
        // =====================================================================

        /// <summary>Null when the file is acceptable, otherwise the message for the user.</summary>
        public static async Task<string?> ValidateAsync(IFormFile file)
        {
            if (file.Length == 0)
                return "The attached file is empty. Choose another file or remove it.";
            if (file.Length > AttachmentRules.MaxBytes)
                return "The attachment can be at most 5 MB.";

            var extension = Path.GetExtension(file.FileName ?? string.Empty);
            if (!Allowed.TryGetValue(extension, out var rule))
                return "Attach a PDF, JPG or PNG file.";

            var declared = (file.ContentType ?? string.Empty).Split(';')[0].Trim();
            if (!declared.Equals(rule.ContentType, StringComparison.OrdinalIgnoreCase)
                && !(rule.ContentType == "image/jpeg" && declared.Equals("image/pjpeg", StringComparison.OrdinalIgnoreCase)))
                return "Attach a PDF, JPG or PNG file.";

            var head = new byte[8];
            await using (var stream = file.OpenReadStream())
            {
                var read = 0;
                while (read < head.Length)
                {
                    var n = await stream.ReadAsync(head.AsMemory(read, head.Length - read));
                    if (n == 0) break;
                    read += n;
                }
                if (!rule.Magic.Any(m => read >= m.Length && head.AsSpan(0, m.Length).SequenceEqual(m)))
                    return "The file does not look like a real PDF, JPG or PNG. Choose another file.";
            }

            return null;
        }

        /// <summary>Writes a checked file to the attachment folder under a new random name.</summary>
        public async Task<StoredAttachment> SaveAsync(IFormFile file)
        {
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            var storedName = Guid.NewGuid().ToString("N") + extension;

            Directory.CreateDirectory(_folder);
            var path = Path.Combine(_folder, storedName);
            await using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await file.CopyToAsync(target);
            }

            return new StoredAttachment(CleanName(file.FileName, extension), storedName, Allowed[extension].ContentType, file.Length);
        }

        /// <summary>Removes a stored file; a missing file is not an error (the row is what counts).</summary>
        public void Delete(string? storedName)
        {
            if (storedName == null || !StoredNamePattern.IsMatch(storedName)) return;
            try
            {
                File.Delete(Path.Combine(_folder, storedName));
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Could not delete attachment file {StoredName}", storedName);
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger.LogWarning(ex, "Could not delete attachment file {StoredName}", storedName);
            }
        }

        /// <summary>The file held directly by this leave request (null = none), read before the request is deleted.</summary>
        public Task<string?> GetStoredNameAsync(int leaveRequestId) => _attachments.GetStoredNameAsync(leaveRequestId);

        // =====================================================================
        // R11: open
        // =====================================================================

        public record OpenResult(int StatusCode, string? Path, string? ContentType, string? DownloadName);

        public async Task<OpenResult> OpenAsync(int viewerId, int leaveRequestId)
        {
            var access = await _attachments.GetAccessAsync(leaveRequestId);
            if (access == null || access.StoredName == null) return new OpenResult(404, null, null, null);

            var viewer = await _requests.GetRequesterAsync(viewerId);
            if (viewer == null || viewer.EmploymentStatus != "Active" || viewer.AccountStatus != "Active")
                return new OpenResult(403, null, null, null);

            if (!CanOpen(access, viewerId, viewer.AccessRole)) return new OpenResult(403, null, null, null);

            if (!StoredNamePattern.IsMatch(access.StoredName)) return new OpenResult(404, null, null, null);
            var path = Path.Combine(_folder, access.StoredName);
            if (!File.Exists(path))
            {
                _logger.LogWarning("Attachment file {StoredName} of leave request {Id} is missing", access.StoredName, leaveRequestId);
                return new OpenResult(404, null, null, null);
            }

            return new OpenResult(200, path, access.ContentType, access.OriginalName);
        }

        /// <summary>R11 as a plain rule.</summary>
        public static bool CanOpen(AttachmentAccess a, int viewerId, string viewerRole)
        {
            if (a.RequesterId == viewerId) return true;
            if (a.AssignedReviewerId == viewerId || a.ReviewedBy == viewerId
                || a.FirstAssignedReviewerId == viewerId || a.FirstReviewedBy == viewerId) return true;
            return AdminService.IsInAdminScope(a.RequesterRole, a.RequesterId, viewerRole, viewerId);
        }

        /// <summary>The name shown to people: no folders, no control characters, at most 255 characters.</summary>
        private static string CleanName(string? fileName, string extension)
        {
            var name = Path.GetFileName(fileName ?? string.Empty);
            name = new string(name.Where(ch => !char.IsControl(ch) && ch != '"' && ch != '\\' && ch != '/').ToArray()).Trim();
            if (name.Length == 0) name = "attachment" + extension;
            if (name.Length > AttachmentRules.MaxNameLength)
                name = name.Substring(0, AttachmentRules.MaxNameLength - extension.Length) + extension;
            return name;
        }
    }
}
