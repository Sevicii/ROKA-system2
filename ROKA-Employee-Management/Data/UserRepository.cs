using Dapper;
using MySqlConnector;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// All the SQL the login page needs, written with Dapper.
    ///
    /// How Dapper works, in three steps:
    ///   1. Open a normal MySQL connection (MySqlConnection).
    ///   2. Call a Dapper method on it, such as QuerySingleOrDefaultAsync, with
    ///      your SQL text and an object holding the parameter values.
    ///   3. Dapper runs the SQL and copies each column into the property with
    ///      the same name on your C# class (here: LoginUser).
    /// </summary>
    public class UserRepository
    {
        private readonly string _connectionString;

        // ASP.NET Core passes in the app configuration. The connection string is
        // "ConnectionStrings:DefaultConnection" (appsettings.json or User Secrets).
        public UserRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        /// <summary>
        /// Finds the login account with this email, together with the employee it
        /// belongs to. Returns null when no account uses this email.
        /// </summary>
        public async Task<LoginUser?> FindByEmailAsync(string email)
        {
            const string sql = @"
                SELECT e.employee_id                            AS EmployeeId,
                       CONCAT(e.first_name, ' ', e.last_name)   AS FullName,
                       ua.login_email                           AS Email,
                       e.access_role                            AS AccessRole,
                       e.employment_status                      AS EmploymentStatus,
                       ua.account_status                        AS AccountStatus,
                       ua.password_hash                         AS PasswordHash,
                       ua.must_change_password                  AS MustChangePassword
                  FROM user_accounts ua
                  JOIN employees e ON e.employee_id = ua.employee_id
                 WHERE ua.login_email = @Email";

            // "using" closes the connection automatically when the method ends.
            using var connection = new MySqlConnection(_connectionString);

            // login_email is UNIQUE in the database, so there is at most one row.
            return await connection.QuerySingleOrDefaultAsync<LoginUser>(sql, new { Email = email.Trim() });
        }

        /// <summary>The login account of one employee (for the Change Password page). Null when they have no login.</summary>
        public async Task<LoginUser?> FindByIdAsync(int employeeId)
        {
            const string sql = @"
                SELECT e.employee_id                            AS EmployeeId,
                       CONCAT(e.first_name, ' ', e.last_name)   AS FullName,
                       ua.login_email                           AS Email,
                       e.access_role                            AS AccessRole,
                       e.employment_status                      AS EmploymentStatus,
                       ua.account_status                        AS AccountStatus,
                       ua.password_hash                         AS PasswordHash,
                       ua.must_change_password                  AS MustChangePassword
                  FROM user_accounts ua
                  JOIN employees e ON e.employee_id = ua.employee_id
                 WHERE ua.employee_id = @EmployeeId";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleOrDefaultAsync<LoginUser>(sql, new { EmployeeId = employeeId });
        }

        /// <summary>
        /// Saves the user's own new password: new hash, the forced-change flag cleared and the change time,
        /// together with its audit event in one transaction. The audit entry never holds the password or hash.
        /// </summary>
        public async Task ChangeOwnPasswordAsync(int employeeId, string fullName, string passwordHash)
        {
            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            await connection.ExecuteAsync(@"
                UPDATE user_accounts
                   SET password_hash = @PasswordHash,
                       must_change_password = FALSE,
                       password_changed_at = NOW()
                 WHERE employee_id = @EmployeeId",
                new { PasswordHash = passwordHash, EmployeeId = employeeId }, transaction);

            await AuditWriter.AddAsync(connection, transaction, new AuditEntry(
                employeeId, AuditEvents.AccountPasswordChanged, "employee",
                employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                null, AuditWriter.Json(new { name = fullName }), null));

            await transaction.CommitAsync();
        }
    }
}
