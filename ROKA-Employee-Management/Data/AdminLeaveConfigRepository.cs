using System.Data;
using System.Globalization;
using Dapper;
using MySqlConnector;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// The SQL for the Leave Configuration page (Dapper).
    ///
    /// Same rules as the other repositories: this class only reads and writes rows.
    /// Whether an Admin is ALLOWED to do something is decided in
    /// Services/AdminLeaveConfigService.cs, which calls these methods afterwards.
    ///
    /// Needs leave_types.max_carryover_days and leave_types.allow_adjustments
    /// (both created by Database/01_create_schema.sql).
    ///
    /// Every write below also appends an audit entry (leave_type.created / updated / activated / deactivated)
    /// in the SAME transaction, with a snapshot of the policy before and after (Data/AuditWriter.cs).
    /// </summary>
    public class AdminLeaveConfigRepository
    {
        private readonly string _connectionString;

        public AdminLeaveConfigRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        /// <summary>One row per leave type (a WHERE is added by each method below).</summary>
        private const string LeaveTypeSelect = @"
            SELECT lt.leave_type_id AS LeaveTypeId,
                   lt.leave_type_name AS Name,
                   lt.description AS Description,
                   lt.is_paid AS IsPaid,
                   lt.default_entitlement_days AS EntitlementDays,
                   lt.max_carryover_days AS MaxCarryoverDays,
                   lt.allow_adjustments AS AllowAdjustments,
                   lt.is_active AS IsActive,
                   CAST((SELECT COUNT(*) FROM leave_requests lr
                          WHERE lr.leave_type_id = lt.leave_type_id
                            AND lr.status = 'Pending') AS SIGNED) AS PendingRequests,
                   CAST((SELECT COUNT(*) FROM leave_requests lr
                          WHERE lr.leave_type_id = lt.leave_type_id) AS SIGNED) AS TotalRequests,
                   CAST((SELECT COUNT(*) FROM employee_leave_balances b
                          WHERE b.leave_type_id = lt.leave_type_id
                            AND b.balance_year = YEAR(CURDATE())) AS SIGNED) AS EmployeesWithBalance
            FROM leave_types lt";

        // =====================================================================
        // Reads
        // =====================================================================

        /// <summary>Active types first, then the biggest entitlement first, then A-Z.</summary>
        public async Task<List<LeaveTypeRow>> GetLeaveTypesAsync()
        {
            using var connection = new MySqlConnection(_connectionString);
            try
            {
                var rows = await connection.QueryAsync<LeaveTypeRow>(
                    LeaveTypeSelect + @"
                    ORDER BY lt.is_active DESC, lt.default_entitlement_days DESC, lt.leave_type_name");
                return rows.ToList();
            }
            catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.BadFieldError)
            {
                // The database is older than the current schema.
                throw new InvalidOperationException(
                    "The leave_types table has no max_carryover_days / allow_adjustments columns yet. " +
                    "Re-create the database with Database/01_create_schema.sql and 02_seed_data.sql " +
                    "in MySQL Workbench (this deletes the existing data), then reload this page.", ex);
            }
        }

        public async Task<LeaveTypeRow?> GetLeaveTypeAsync(int leaveTypeId)
        {
            using var connection = new MySqlConnection(_connectionString);
            return await connection.QuerySingleOrDefaultAsync<LeaveTypeRow>(
                LeaveTypeSelect + " WHERE lt.leave_type_id = @LeaveTypeId",
                new { LeaveTypeId = leaveTypeId });
        }

        /// <summary>
        /// True when another leave type already has this name. The column uses a case-insensitive
        /// collation, so "sick leave" and "Sick Leave" count as the same name (the UNIQUE index agrees).
        /// </summary>
        public async Task<bool> NameInUseAsync(string name, int excludeLeaveTypeId)
        {
            using var connection = new MySqlConnection(_connectionString);
            var count = await connection.ExecuteScalarAsync<long>(
                @"SELECT COUNT(*) FROM leave_types
                   WHERE leave_type_name = @Name AND leave_type_id <> @ExcludeId",
                new { Name = name, ExcludeId = excludeLeaveTypeId });
            return count > 0;
        }

        // =====================================================================
        // Writes
        // =====================================================================

        /// <summary>
        /// Adds an Active leave type and gives every employee a balance for it (this year and next year),
        /// so requests of this type can be filed straight away. 02_seed_data.sql seeds no leave types:
        /// they are all created here.
        /// Returns the new id, or null when the name was taken a moment ago (UNIQUE).
        /// </summary>
        public async Task<int?> CreateLeaveTypeAsync(LeaveTypeValues values, int actorId)
        {
            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            try
            {
                var id = await connection.ExecuteScalarAsync<int>(@"
                    INSERT INTO leave_types
                        (leave_type_name, description, is_paid, default_entitlement_days,
                         max_carryover_days, allow_adjustments, is_active)
                    VALUES (@Name, @Description, @IsPaid, @EntitlementDays,
                            @MaxCarryoverDays, @AllowAdjustments, TRUE);
                    SELECT LAST_INSERT_ID();",
                    values, transaction);

                await AddMissingBalancesAsync(connection, transaction, id);

                await AuditWriter.AddAsync(connection, transaction, new AuditEntry(
                    actorId, AuditEvents.LeaveTypeCreated, "leave_type",
                    id.ToString(CultureInfo.InvariantCulture),
                    null,
                    await AuditWriter.LeaveTypeSnapshotAsync(connection, transaction, id),
                    null));

                await transaction.CommitAsync();
                return id;
            }
            catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
            {
                return null;   // the transaction is rolled back when it is disposed
            }
        }

        /// <summary>
        /// Saves the policy. The entitlement is only the DEFAULT for new balances: balances that already
        /// exist keep their own entitlement_days, so nobody's credits change behind their back.
        /// </summary>
        public async Task<AccountWrite> UpdateLeaveTypeAsync(int leaveTypeId, LeaveTypeValues values, int actorId)
        {
            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            try
            {
                var before = await AuditWriter.LeaveTypeSnapshotAsync(connection, transaction, leaveTypeId);

                await connection.ExecuteAsync(@"
                    UPDATE leave_types
                       SET leave_type_name = @Name,
                           description = @Description,
                           is_paid = @IsPaid,
                           default_entitlement_days = @EntitlementDays,
                           max_carryover_days = @MaxCarryoverDays,
                           allow_adjustments = @AllowAdjustments
                     WHERE leave_type_id = @LeaveTypeId",
                    new
                    {
                        LeaveTypeId = leaveTypeId,
                        values.Name,
                        values.Description,
                        values.IsPaid,
                        values.EntitlementDays,
                        values.MaxCarryoverDays,
                        values.AllowAdjustments
                    }, transaction);

                var after = await AuditWriter.LeaveTypeSnapshotAsync(connection, transaction, leaveTypeId);
                if (before != after)
                    await AuditWriter.AddAsync(connection, transaction, new AuditEntry(
                        actorId, AuditEvents.LeaveTypeUpdated, "leave_type",
                        leaveTypeId.ToString(CultureInfo.InvariantCulture), before, after, null));

                await transaction.CommitAsync();
                return AccountWrite.Saved;
            }
            catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
            {
                return AccountWrite.Duplicate;   // the transaction is rolled back when it is disposed
            }
        }

        /// <summary>
        /// Turns a leave type on or off. Turning it on also creates the balances that are missing
        /// (a type that was added while it was Inactive has none). Nothing is ever deleted.
        /// </summary>
        public async Task SetActiveAsync(int leaveTypeId, bool active, int actorId)
        {
            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            var before = await AuditWriter.LeaveTypeSnapshotAsync(connection, transaction, leaveTypeId);

            await connection.ExecuteAsync(
                "UPDATE leave_types SET is_active = @Active WHERE leave_type_id = @LeaveTypeId",
                new { LeaveTypeId = leaveTypeId, Active = active }, transaction);

            if (active)
                await AddMissingBalancesAsync(connection, transaction, leaveTypeId);

            var after = await AuditWriter.LeaveTypeSnapshotAsync(connection, transaction, leaveTypeId);
            if (before != after)
                await AuditWriter.AddAsync(connection, transaction, new AuditEntry(
                    actorId, active ? AuditEvents.LeaveTypeActivated : AuditEvents.LeaveTypeDeactivated, "leave_type",
                    leaveTypeId.ToString(CultureInfo.InvariantCulture), before, after, null));

            await transaction.CommitAsync();
        }

        /// <summary>Every employee x this year and next year, skipping balances that already exist.</summary>
        private static Task<int> AddMissingBalancesAsync(MySqlConnection connection, IDbTransaction transaction, int leaveTypeId)
        {
            return connection.ExecuteAsync(@"
                INSERT INTO employee_leave_balances (employee_id, leave_type_id, balance_year, entitlement_days)
                SELECT e.employee_id, lt.leave_type_id, y.balance_year, lt.default_entitlement_days
                  FROM employees e
                 CROSS JOIN leave_types lt
                 CROSS JOIN (SELECT YEAR(CURDATE()) AS balance_year
                             UNION ALL
                             SELECT YEAR(CURDATE()) + 1) y
                 WHERE lt.leave_type_id = @LeaveTypeId
                   AND NOT EXISTS (SELECT 1
                                     FROM employee_leave_balances b
                                    WHERE b.employee_id = e.employee_id
                                      AND b.leave_type_id = lt.leave_type_id
                                      AND b.balance_year = y.balance_year)",
                new { LeaveTypeId = leaveTypeId }, transaction);
        }
    }
}
