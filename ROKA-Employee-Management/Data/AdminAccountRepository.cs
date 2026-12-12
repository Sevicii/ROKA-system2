using System.Globalization;
using Dapper;
using MySqlConnector;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Data
{
    /// <summary>Result of an INSERT / UPDATE that can hit a UNIQUE value (email, employee number).</summary>
    public enum AccountWrite
    {
        Saved,
        Duplicate
    }

    public record NewAccountResult(int EmployeeId, string EmployeeNo);

    /// <summary>
    /// The SQL for the Accounts &amp; Profiles page (Dapper).
    ///
    /// Same rules as the other repositories: this class only reads and writes rows.
    /// Whether an Admin is ALLOWED to do something is decided in
    /// Services/AdminAccountService.cs, which calls these methods afterwards.
    ///
    /// Every write below also appends an audit entry (account.created / account.updated / role.changed /
    /// account.activated / account.deactivated / account.password_reset) in the SAME transaction (workflow section 8). The entry holds
    /// a snapshot of the profile before and after, and never a password or a password hash.
    /// </summary>
    public class AdminAccountRepository
    {
        private readonly string _connectionString;

        public AdminAccountRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        /// <summary>One directory row per employee (a WHERE is added by each method below).</summary>
        private const string DirectorySelect = @"
            SELECT e.employee_id AS EmployeeId,
                   e.employee_no AS EmployeeNo,
                   e.first_name AS FirstName,
                   e.last_name AS LastName,
                   e.email AS Email,
                   e.access_role AS AccessRole,
                   e.job_title AS JobTitle,
                   e.department_id AS DepartmentId,
                   d.department_name AS DepartmentName,
                   e.manager_id AS ManagerId,
                   CONCAT(m.first_name, ' ', m.last_name) AS ManagerName,
                   (SELECT GROUP_CONCAT(fd.department_name ORDER BY fd.department_name SEPARATOR ', ')
                      FROM departments fd
                     WHERE fd.fallback_manager_id = e.employee_id) AS FallbackForNames,
                   e.wage_per_day AS WagePerDay,
                   e.employment_type AS EmploymentType,
                   e.hire_date AS HireDate,
                   e.employment_status AS EmploymentStatus,
                   ua.account_status AS AccountStatus,
                   ua.created_at AS CreatedAt
            FROM employees e
            JOIN departments d ON d.department_id = e.department_id
            LEFT JOIN employees m ON m.employee_id = e.manager_id
            LEFT JOIN user_accounts ua ON ua.employee_id = e.employee_id";

        // =====================================================================
        // Reading
        // =====================================================================

        // Which roles the directory shows. HR Admin rows only for a Super Admin; Super Admin rows only in the
        // Super Admin's directory (for password resets), never in the stat cards.
        private const string DirectoryRoles = @"
                (e.access_role IN ('Employee', 'Manager')
                 OR (@IncludeHrAdmins AND e.access_role = 'Admin')
                 OR (@IncludeSuperAdmins AND e.access_role = 'Super Admin'))";

        /// <summary>The numbers behind the stat cards (Employees and Managers; HR Admins too when includeHrAdmins). Super Admins never count.</summary>
        public async Task<AccountStats> GetStatsAsync(bool includeHrAdmins)
        {
            const string sql = @"
                SELECT CAST(COALESCE(SUM(CASE WHEN e.access_role = 'Manager'
                                               AND e.employment_status = 'Active'
                                               AND ua.account_status = 'Active' THEN 1 ELSE 0 END), 0) AS SIGNED) AS ActiveManagers,
                       CAST(COALESCE(SUM(CASE WHEN e.access_role = 'Employee'
                                               AND e.employment_status = 'Active'
                                               AND ua.account_status = 'Active' THEN 1 ELSE 0 END), 0) AS SIGNED) AS ActiveEmployees,
                       CAST(COALESCE(SUM(CASE WHEN e.access_role = 'Admin'
                                               AND e.employment_status = 'Active'
                                               AND ua.account_status = 'Active' THEN 1 ELSE 0 END), 0) AS SIGNED) AS ActiveHrAdmins,
                       CAST(COALESCE(SUM(CASE WHEN e.employment_status = 'Active'
                                               AND ua.account_status = 'Active' THEN 0 ELSE 1 END), 0) AS SIGNED) AS InactiveAccounts
                FROM employees e
                LEFT JOIN user_accounts ua ON ua.employee_id = e.employee_id
                WHERE " + DirectoryRoles;

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleAsync<AccountStats>(sql, new { IncludeHrAdmins = includeHrAdmins, IncludeSuperAdmins = false });
        }

        /// <summary>
        /// Every Employee and Manager, plus HR Admins when includeHrAdmins and Super Admins when
        /// includeSuperAdmins (both only for Super Admin viewers).
        /// Super Admins first, then HR Admins, then Managers, then A-Z.
        /// </summary>
        public async Task<List<AccountRow>> GetDirectoryAsync(bool includeHrAdmins, bool includeSuperAdmins)
        {
            const string filter = @"
                WHERE " + DirectoryRoles + @"
                ORDER BY (e.access_role = 'Super Admin') DESC, (e.access_role = 'Admin') DESC, (e.access_role = 'Manager') DESC,
                         e.first_name, e.last_name";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<AccountRow>(DirectorySelect + filter,
                new { IncludeHrAdmins = includeHrAdmins, IncludeSuperAdmins = includeSuperAdmins })).ToList();
        }

        /// <summary>One person with any role (the service decides whether the role is in scope).</summary>
        public async Task<AccountRow?> GetAccountAsync(int employeeId)
        {
            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleOrDefaultAsync<AccountRow>(
                DirectorySelect + " WHERE e.employee_id = @EmployeeId", new { EmployeeId = employeeId });
        }

        public async Task<List<AccountDepartmentOption>> GetDepartmentsAsync()
        {
            const string sql = @"
                SELECT department_id AS DepartmentId, department_name AS DepartmentName
                FROM departments
                WHERE is_active = TRUE
                ORDER BY department_name";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<AccountDepartmentOption>(sql)).ToList();
        }

        public async Task<AccountDepartmentOption?> GetActiveDepartmentAsync(int departmentId)
        {
            const string sql = @"
                SELECT department_id AS DepartmentId, department_name AS DepartmentName
                FROM departments
                WHERE department_id = @DepartmentId AND is_active = TRUE";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleOrDefaultAsync<AccountDepartmentOption>(sql, new { DepartmentId = departmentId });
        }

        /// <summary>Managers whose record and login are Active: the people an Employee can report to.</summary>
        public async Task<List<AccountManagerOption>> GetManagersAsync()
        {
            const string sql = @"
                SELECT e.employee_id AS EmployeeId,
                       CONCAT(e.first_name, ' ', e.last_name) AS FullName,
                       e.department_id AS DepartmentId
                FROM employees e
                JOIN user_accounts ua ON ua.employee_id = e.employee_id
                WHERE e.access_role = 'Manager'
                  AND e.employment_status = 'Active'
                  AND ua.account_status = 'Active'
                ORDER BY e.first_name, e.last_name";

            using var connection = new MySqlConnection(_connectionString);
            return (await connection.QueryAsync<AccountManagerOption>(sql)).ToList();
        }

        public async Task<AccountManagerOption?> GetActiveManagerAsync(int employeeId)
        {
            const string sql = @"
                SELECT e.employee_id AS EmployeeId,
                       CONCAT(e.first_name, ' ', e.last_name) AS FullName,
                       e.department_id AS DepartmentId
                FROM employees e
                JOIN user_accounts ua ON ua.employee_id = e.employee_id
                WHERE e.employee_id = @EmployeeId
                  AND e.access_role = 'Manager'
                  AND e.employment_status = 'Active'
                  AND ua.account_status = 'Active'";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleOrDefaultAsync<AccountManagerOption>(sql, new { EmployeeId = employeeId });
        }

        /// <summary>
        /// True when another person already uses this email, either as employee email or as login email.
        /// excludeEmployeeId is the person being edited (0 when creating).
        /// </summary>
        public async Task<bool> EmailInUseAsync(string email, int excludeEmployeeId)
        {
            const string sql = @"
                SELECT COUNT(*) FROM (
                    SELECT employee_id FROM employees WHERE email = @Email AND employee_id <> @ExcludeId
                    UNION ALL
                    SELECT employee_id FROM user_accounts WHERE login_email = @Email AND employee_id <> @ExcludeId
                ) AS used";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.ExecuteScalarAsync<int>(sql, new { Email = email, ExcludeId = excludeEmployeeId }) > 0;
        }

        /// <summary>What still depends on this Manager: reports, fallback role, requests waiting for them.</summary>
        public async Task<AccountManagerLoad> GetManagerLoadAsync(int managerId)
        {
            const string sql = @"
                SELECT (SELECT COUNT(*)
                          FROM employees e
                         WHERE e.manager_id = @ManagerId
                           AND e.employment_status = 'Active') AS ActiveReports,
                       (SELECT GROUP_CONCAT(d.department_name ORDER BY d.department_name SEPARATOR ', ')
                          FROM departments d
                         WHERE d.fallback_manager_id = @ManagerId) AS FallbackFor,
                       (SELECT COUNT(*)
                          FROM v_request_overview v
                         WHERE v.assigned_reviewer_id = @ManagerId
                           AND v.status = 'Pending') AS PendingAssigned";

            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleAsync<AccountManagerLoad>(sql, new { ManagerId = managerId });
        }

        // =====================================================================
        // Writing
        // =====================================================================

        /// <summary>
        /// Creates the employee record, the login account and this year's and next year's leave
        /// balances in ONE transaction (the same data 02_seed_login_accounts.sql creates).
        /// Returns null when the email or employee number is already taken.
        /// </summary>
        public async Task<NewAccountResult?> CreateAccountAsync(AccountValues values, string passwordHash, int createdByAdminId)
        {
            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            try
            {
                // EMP-0001, EMP-0002 ... the next free number.
                var employeeNo = await connection.ExecuteScalarAsync<string>(@"
                    SELECT CONCAT('EMP-', LPAD(COALESCE(MAX(CAST(SUBSTRING(employee_no, 5) AS UNSIGNED)), 0) + 1, 4, '0'))
                    FROM employees
                    WHERE employee_no REGEXP '^EMP-[0-9]+$'", transaction: transaction);

                var employeeId = await connection.ExecuteScalarAsync<int>(@"
                    INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email,
                                           job_title, wage_per_day, employment_type, hire_date, employment_status, access_role)
                    VALUES (@EmployeeNo, @DepartmentId, @ManagerId, @FirstName, @LastName, @Email,
                            @JobTitle, @WagePerDay, @EmploymentType, @HireDate, 'Active', @AccessRole);
                    SELECT LAST_INSERT_ID();",
                    new
                    {
                        EmployeeNo = employeeNo,
                        values.DepartmentId,
                        values.ManagerId,
                        values.FirstName,
                        values.LastName,
                        values.Email,
                        values.JobTitle,
                        values.WagePerDay,
                        values.EmploymentType,
                        values.HireDate,
                        values.AccessRole
                    }, transaction);

                await connection.ExecuteAsync(@"
                    INSERT INTO user_accounts (employee_id, login_email, password_hash, account_status, created_by_employee_id,
                                               must_change_password)
                    VALUES (@EmployeeId, @Email, @PasswordHash, 'Active', @CreatedBy, TRUE)",
                    new { EmployeeId = employeeId, values.Email, PasswordHash = passwordHash, CreatedBy = createdByAdminId },
                    transaction);

                await connection.ExecuteAsync(@"
                    INSERT INTO employee_leave_balances (employee_id, leave_type_id, balance_year, entitlement_days)
                    SELECT @EmployeeId, lt.leave_type_id, y.balance_year, lt.default_entitlement_days
                    FROM leave_types lt
                    CROSS JOIN (SELECT YEAR(CURDATE()) AS balance_year
                                UNION ALL
                                SELECT YEAR(CURDATE()) + 1) y
                    WHERE lt.is_active = TRUE",
                    new { EmployeeId = employeeId }, transaction);

                await AuditWriter.AddAsync(connection, transaction, new AuditEntry(
                    createdByAdminId, AuditEvents.AccountCreated, "employee",
                    employeeId.ToString(CultureInfo.InvariantCulture),
                    null,
                    await AuditWriter.EmployeeSnapshotAsync(connection, transaction, employeeId),
                    null));

                await transaction.CommitAsync();
                return new NewAccountResult(employeeId, employeeNo ?? string.Empty);
            }
            catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
            {
                return null;   // the transaction is rolled back when it is disposed
            }
        }

        /// <summary>Saves the profile. The login email follows the employee email (one value, two tables).</summary>
        public async Task<AccountWrite> UpdateAccountAsync(int employeeId, AccountValues values, int actorId)
        {
            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            try
            {
                // Lock the row, then take the "before" snapshot for the audit entry.
                var oldRole = await connection.ExecuteScalarAsync<string>(
                    "SELECT access_role FROM employees WHERE employee_id = @EmployeeId FOR UPDATE",
                    new { EmployeeId = employeeId }, transaction);
                var before = await AuditWriter.EmployeeSnapshotAsync(connection, transaction, employeeId);

                await connection.ExecuteAsync(@"
                    UPDATE employees
                    SET first_name = @FirstName,
                        last_name = @LastName,
                        email = @Email,
                        job_title = @JobTitle,
                        access_role = @AccessRole,
                        department_id = @DepartmentId,
                        manager_id = @ManagerId,
                        wage_per_day = @WagePerDay,
                        employment_type = @EmploymentType,
                        hire_date = @HireDate
                    WHERE employee_id = @EmployeeId",
                    new
                    {
                        EmployeeId = employeeId,
                        values.FirstName,
                        values.LastName,
                        values.Email,
                        values.JobTitle,
                        values.AccessRole,
                        values.DepartmentId,
                        values.ManagerId,
                        values.WagePerDay,
                        values.EmploymentType,
                        values.HireDate
                    }, transaction);

                await connection.ExecuteAsync(
                    "UPDATE user_accounts SET login_email = @Email WHERE employee_id = @EmployeeId",
                    new { EmployeeId = employeeId, values.Email }, transaction);

                // Audit: one entry, and none at all when nothing really changed. A role change is its own event type.
                var after = await AuditWriter.EmployeeSnapshotAsync(connection, transaction, employeeId);
                if (before != after)
                    await AuditWriter.AddAsync(connection, transaction, new AuditEntry(
                        actorId,
                        oldRole != values.AccessRole ? AuditEvents.RoleChanged : AuditEvents.AccountUpdated,
                        "employee", employeeId.ToString(CultureInfo.InvariantCulture), before, after, null));

                await transaction.CommitAsync();
                return AccountWrite.Saved;
            }
            catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
            {
                return AccountWrite.Duplicate;
            }
        }

        /// <summary>
        /// Activates or deactivates: login (account_status) and employee record (employment_status)
        /// are switched together, because login needs both to be Active.
        /// </summary>
        public async Task SetActiveAsync(int employeeId, bool active, int actorId)
        {
            var status = active ? "Active" : "Inactive";

            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            var before = await AuditWriter.EmployeeSnapshotAsync(connection, transaction, employeeId);

            await connection.ExecuteAsync(
                "UPDATE user_accounts SET account_status = @Status WHERE employee_id = @EmployeeId",
                new { Status = status, EmployeeId = employeeId }, transaction);
            await connection.ExecuteAsync(
                "UPDATE employees SET employment_status = @Status WHERE employee_id = @EmployeeId",
                new { Status = status, EmployeeId = employeeId }, transaction);

            var after = await AuditWriter.EmployeeSnapshotAsync(connection, transaction, employeeId);
            if (before != after)
                await AuditWriter.AddAsync(connection, transaction, new AuditEntry(
                    actorId, active ? AuditEvents.AccountActivated : AuditEvents.AccountDeactivated,
                    "employee", employeeId.ToString(CultureInfo.InvariantCulture), before, after, null));

            await transaction.CommitAsync();
        }

        /// <summary>
        /// An administrator's password reset (AdminAccountService R57): new hash, the account must change it at
        /// the next login, and the audit entry, in ONE transaction. The audit entry holds only the person's name,
        /// never the password or the hash.
        /// </summary>
        public async Task ResetPasswordAsync(int employeeId, string fullName, string passwordHash, int actorId)
        {
            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            await connection.ExecuteAsync(@"
                UPDATE user_accounts
                   SET password_hash = @PasswordHash,
                       must_change_password = TRUE,
                       password_changed_at = NOW()
                 WHERE employee_id = @EmployeeId",
                new { PasswordHash = passwordHash, EmployeeId = employeeId }, transaction);

            await AuditWriter.AddAsync(connection, transaction, new AuditEntry(
                actorId, AuditEvents.AccountPasswordReset, "employee",
                employeeId.ToString(CultureInfo.InvariantCulture),
                null, AuditWriter.Json(new { name = fullName }), null));

            await transaction.CommitAsync();
        }
    }
}
