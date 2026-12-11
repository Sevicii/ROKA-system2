using System.Data;
using Dapper;
using MySqlConnector;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// SQL for leave request attachments (table leave_request_attachments). The rules (file type, size,
    /// who may download) are in Services/AttachmentService.cs; the files are on disk, not here.
    ///
    /// A leave that crosses Dec 31 is saved as linked segments; its file is stored once, on the FIRST
    /// segment, and every segment shows it: a segment's file is the one of
    /// COALESCE(linked_leave_request_id, leave_request_id).
    /// </summary>
    public class AttachmentRepository
    {
        private readonly string _connectionString;

        public AttachmentRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is missing.");
        }

        // A true / false SQL expression: the request in this row is a leave request with a file.
        // Two fixed spellings (constants, so the repositories can use them in their own constant SQL):
        // one for queries on v_request_overview without an alias, one for the alias "v".
        private const string HasAttachmentMiddle =
            " = 'Leave' AND EXISTS (SELECT 1 FROM leave_requests ax " +
            "JOIN leave_request_attachments att ON att.leave_request_id = COALESCE(ax.linked_leave_request_id, ax.leave_request_id) " +
            "WHERE ax.leave_request_id = ";

        public const string HasAttachmentOverviewSql =
            "(v_request_overview.request_type" + HasAttachmentMiddle + "v_request_overview.request_id))";

        public const string HasAttachmentAliasVSql =
            "(v.request_type" + HasAttachmentMiddle + "v.request_id))";

        /// <summary>Links a saved file to a leave request, inside the caller's transaction.</summary>
        public static Task InsertAsync(IDbConnection connection, IDbTransaction transaction, int leaveRequestId, StoredAttachment file) =>
            connection.ExecuteAsync(@"
                INSERT INTO leave_request_attachments
                       (leave_request_id, original_name, stored_name, content_type, size_bytes)
                VALUES (@LeaveRequestId, @OriginalName, @StoredName, @ContentType, @SizeBytes)",
                new
                {
                    LeaveRequestId = leaveRequestId,
                    file.OriginalName,
                    file.StoredName,
                    file.ContentType,
                    SizeBytes = (int)file.SizeBytes
                }, transaction);

        /// <summary>The access facts and the file of one leave request (null if the request does not exist).</summary>
        public async Task<AttachmentAccess?> GetAccessAsync(int leaveRequestId)
        {
            const string sql = @"
                SELECT lr.leave_request_id      AS LeaveRequestId,
                       lr.employee_id           AS RequesterId,
                       e.access_role            AS RequesterRole,
                       lr.assigned_reviewer_id  AS AssignedReviewerId,
                       lr.reviewed_by           AS ReviewedBy,
                       f.assigned_reviewer_id   AS FirstAssignedReviewerId,
                       f.reviewed_by            AS FirstReviewedBy,
                       att.original_name        AS OriginalName,
                       att.stored_name          AS StoredName,
                       att.content_type         AS ContentType,
                       COALESCE(att.size_bytes, 0) AS SizeBytes
                  FROM leave_requests lr
                  JOIN employees e ON e.employee_id = lr.employee_id
                  LEFT JOIN leave_requests f ON f.leave_request_id = COALESCE(lr.linked_leave_request_id, lr.leave_request_id)
                  LEFT JOIN leave_request_attachments att ON att.leave_request_id = f.leave_request_id
                 WHERE lr.leave_request_id = @LeaveRequestId";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleOrDefaultAsync<AttachmentAccess>(sql, new { LeaveRequestId = leaveRequestId });
        }

        /// <summary>The stored file name of the attachment held directly by this leave request (null = none).</summary>
        public async Task<string?> GetStoredNameAsync(int leaveRequestId)
        {
            using var connection = new MySqlConnection(_connectionString);
            return await connection.ExecuteScalarAsync<string?>(
                "SELECT stored_name FROM leave_request_attachments WHERE leave_request_id = @LeaveRequestId",
                new { LeaveRequestId = leaveRequestId });
        }
    }
}
