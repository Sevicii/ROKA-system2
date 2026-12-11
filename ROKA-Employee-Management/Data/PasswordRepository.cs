using Dapper;
using MySqlConnector;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// The SQL behind the "Change password" popup in the profile menu. No rules here: PasswordService decides,
    /// this class only reads the login and saves the new hash together with its audit entry.
    /// </summary>
    public class PasswordRepository
    {
        private readonly string _connectionString;

        public PasswordRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        /// <summary>The login of this person (employee record status, login status and current hash), or null when there is none.</summary>
        public async Task<PasswordCredential?> GetCredentialAsync(int employeeId)
        {
            const string sql = @"
                SELECT e.employee_id        AS EmployeeId,
                       e.employment_status  AS EmploymentStatus,
                       ua.account_status    AS AccountStatus,
                       ua.password_hash     AS PasswordHash
                  FROM user_accounts ua
                  JOIN employees e ON e.employee_id = ua.employee_id
                 WHERE ua.employee_id = @EmployeeId";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleOrDefaultAsync<PasswordCredential>(sql, new { EmployeeId = employeeId });
        }

        /// <summary>
        /// Saves the new hash, but only while the stored hash is still <paramref name="expectedHash"/> (the one that was
        /// just checked). Returns false when it changed in the meantime, for example an HR Admin set a new password.
        /// The audit entry is written in the same transaction and only says THAT the password was changed.
        /// </summary>
        public async Task<bool> ChangePasswordAsync(int employeeId, string expectedHash, string newHash)
        {
            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            try
            {
                var changed = await connection.ExecuteAsync(@"
                    UPDATE user_accounts
                       SET password_hash = @NewHash
                     WHERE employee_id = @EmployeeId
                       AND password_hash = @ExpectedHash",
                    new { EmployeeId = employeeId, NewHash = newHash, ExpectedHash = expectedHash }, transaction);

                if (changed != 1)
                {
                    await transaction.RollbackAsync();
                    return false;
                }

                // The snapshot lists its columns one by one (no credentials), so the entry only names the person.
                var snapshot = await AuditWriter.EmployeeSnapshotAsync(connection, transaction, employeeId);
                await AuditWriter.AddAsync(connection, transaction, new AuditEntry(
                    employeeId, AuditEvents.PasswordChanged, "employee",
                    employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture), null, snapshot, null));

                await transaction.CommitAsync();
                return true;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }
    }
}
