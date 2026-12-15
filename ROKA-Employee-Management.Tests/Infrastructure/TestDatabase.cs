using Dapper;
using MySqlConnector;

namespace ROKA_Employee_Management.Tests.Infrastructure;

/// <summary>
/// Prepares the test data from Section 4.4 of the test plan and reads stored records
/// so tests can compare what the UI shows with what was actually saved.
///
/// It never changes application rules: it only creates the test account E-001 (if missing),
/// resets its wage and Vacation Leave balances, and removes E-001's earlier requests so
/// every run starts from "E-001 has no leave, overtime, or undertime requests".
/// </summary>
public static class TestDatabase
{
    public static readonly int[] BalanceYears = TestDates.BalanceYears;

    // BCrypt hash of "Password123!" (same hash format as Database/02_seed_data.sql).
    private const string PasswordHash = "$2a$11$8WrAjJKr5h5Z8Xq5qtw0ZeiIk8UBuMwRJ.Wv5U3.cbRfuzqBxcLsq";

    private static MySqlConnection Open() => new(TestSettings.ConnectionString);

    /// <summary>Creates / resets employee E-001 and its data. Safe to run many times.</summary>
    public static async Task PrepareAsync()
    {
        await using var db = Open();
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();

        // Department + manager (E-001 must have a department and a manager assigned).
        var departmentId = await db.ExecuteScalarAsync<int?>(
            "SELECT department_id FROM departments WHERE department_name = 'ELOMS QA'", transaction: tx)
            ?? await db.ExecuteScalarAsync<int>(
                "INSERT INTO departments (department_name, description) VALUES ('ELOMS QA', 'Automated test department'); SELECT LAST_INSERT_ID();",
                transaction: tx);

        var managerId = await EnsureEmployeeAsync(db, tx, "E-000", "QA", "Manager", "e000.manager@roka.local",
            "QA Manager", 1000m, "Manager", departmentId, managerId: null);
        await db.ExecuteAsync("UPDATE departments SET fallback_manager_id = @managerId WHERE department_id = @departmentId",
            new { managerId, departmentId }, tx);

        var employeeId = await EnsureEmployeeAsync(db, tx, TestSettings.EmployeeNo, "Test", "Employee", TestSettings.EmployeeEmail,
            "QA Associate", TestSettings.DailyWage, "Employee", departmentId, managerId);

        // Active login account for E-001.
        await db.ExecuteAsync(@"
            INSERT INTO user_accounts (employee_id, login_email, password_hash, account_status)
            VALUES (@employeeId, @email, @hash, 'Active')
            ON DUPLICATE KEY UPDATE login_email = VALUES(login_email), password_hash = VALUES(password_hash), account_status = 'Active'",
            new { employeeId, email = TestSettings.EmployeeEmail, hash = PasswordHash }, tx);

        // The forced "change your password" screen (user_accounts.must_change_password) must not interrupt the tests.
        var hasMustChange = await db.ExecuteScalarAsync<long>(@"
            SELECT COUNT(*) FROM information_schema.columns
             WHERE table_schema = DATABASE() AND table_name = 'user_accounts' AND column_name = 'must_change_password'",
            transaction: tx) > 0;
        if (hasMustChange)
            await db.ExecuteAsync("UPDATE user_accounts SET must_change_password = FALSE WHERE employee_id = @employeeId",
                new { employeeId }, tx);

        // Vacation Leave type and 10-day balances for this year and the next two (see TestDates).
        var leaveTypeId = await db.ExecuteScalarAsync<int?>(
            "SELECT leave_type_id FROM leave_types WHERE leave_type_name = @name", new { name = TestSettings.LeaveType }, tx)
            ?? await db.ExecuteScalarAsync<int>(
                "INSERT INTO leave_types (leave_type_name, description, is_paid, default_entitlement_days) VALUES (@name, 'Planned time off', TRUE, 15); SELECT LAST_INSERT_ID();",
                new { name = TestSettings.LeaveType }, tx);
        await db.ExecuteAsync("UPDATE leave_types SET is_active = TRUE WHERE leave_type_id = @leaveTypeId", new { leaveTypeId }, tx);

        // No earlier requests for E-001 (children of a split leave are deleted before their first segment).
        await db.ExecuteAsync("DELETE FROM leave_requests WHERE employee_id = @employeeId ORDER BY leave_request_id DESC", new { employeeId }, tx);
        await db.ExecuteAsync("DELETE FROM overtime_requests WHERE employee_id = @employeeId", new { employeeId }, tx);
        await db.ExecuteAsync("DELETE FROM undertime_requests WHERE employee_id = @employeeId", new { employeeId }, tx);

        foreach (var year in BalanceYears)
        {
            await db.ExecuteAsync(@"
                INSERT INTO employee_leave_balances (employee_id, leave_type_id, balance_year, entitlement_days, carryover_days, adjustment_days)
                VALUES (@employeeId, @leaveTypeId, @year, @days, 0, 0)
                ON DUPLICATE KEY UPDATE entitlement_days = @days, carryover_days = 0, adjustment_days = 0",
                new { employeeId, leaveTypeId, year, days = TestSettings.StartingLeaveBalance }, tx);
        }

        await tx.CommitAsync();
    }

    private static async Task<int> EnsureEmployeeAsync(MySqlConnection db, MySqlTransaction tx, string employeeNo, string first, string last,
        string email, string title, decimal wage, string role, int departmentId, int? managerId)
    {
        var id = await db.ExecuteScalarAsync<int?>("SELECT employee_id FROM employees WHERE employee_no = @employeeNo", new { employeeNo }, tx);
        if (id == null)
        {
            return await db.ExecuteScalarAsync<int>(@"
                INSERT INTO employees (employee_no, department_id, manager_id, first_name, last_name, email, job_title,
                                       wage_per_day, employment_type, hire_date, employment_status, access_role)
                VALUES (@employeeNo, @departmentId, @managerId, @first, @last, @email, @title, @wage, 'Regular', '2024-01-02', 'Active', @role);
                SELECT LAST_INSERT_ID();",
                new { employeeNo, departmentId, managerId, first, last, email, title, wage, role }, tx);
        }

        await db.ExecuteAsync(@"
            UPDATE employees SET department_id = @departmentId, manager_id = @managerId, wage_per_day = @wage,
                   employment_status = 'Active', access_role = @role, review_available = TRUE
             WHERE employee_id = @id",
            new { id, departmentId, managerId, wage, role }, tx);
        return id.Value;
    }

    // =====================================================================
    // Reading stored records (verification only)
    // =====================================================================

    public static async Task<int> GetTestEmployeeIdAsync()
    {
        await using var db = Open();
        return await db.ExecuteScalarAsync<int>("SELECT employee_id FROM employees WHERE employee_no = @no", new { no = TestSettings.EmployeeNo });
    }

    /// <summary>E-001's leave requests that overlap the given dates, oldest first.</summary>
    public static async Task<List<StoredLeaveRequest>> GetLeaveRequestsAsync(DateOnly from, DateOnly to)
    {
        await using var db = Open();
        var hasLink = await db.ExecuteScalarAsync<long>(@"
            SELECT COUNT(*) FROM information_schema.columns
             WHERE table_schema = DATABASE() AND table_name = 'leave_requests' AND column_name = 'linked_leave_request_id'") > 0;

        var sql = $@"
            SELECT lr.leave_request_id AS Id, lr.balance_year AS BalanceYear, lr.start_date AS StartDate, lr.end_date AS EndDate,
                   lr.requested_days AS RequestedDays, lr.wage_per_day_applied AS WageApplied, lr.leave_allowance AS Allowance,
                   lr.status AS Status, {(hasLink ? "lr.linked_leave_request_id" : "NULL")} AS LinkedLeaveRequestId
              FROM leave_requests lr
              JOIN employees e ON e.employee_id = lr.employee_id
             WHERE e.employee_no = @no AND lr.start_date <= @to AND lr.end_date >= @from
             ORDER BY lr.start_date, lr.leave_request_id";

        return (await db.QueryAsync<StoredLeaveRequest>(sql,
            new { no = TestSettings.EmployeeNo, from = from.ToDateTime(TimeOnly.MinValue), to = to.ToDateTime(TimeOnly.MinValue) })).ToList();
    }

    /// <summary>E-001's overtime or undertime requests that start on the given day.</summary>
    public static async Task<List<StoredTimeRequest>> GetTimeRequestsAsync(RequestKind kind, DateOnly day)
    {
        var table = TimeTable(kind);

        await using var db = Open();
        var sql = $@"
            SELECT t.start_at AS StartAt, t.end_at AS EndAt, TIMESTAMPDIFF(MINUTE, t.start_at, t.end_at) AS Minutes, t.status AS Status,
                   t.reason AS Reason
              FROM {table} t
              JOIN employees e ON e.employee_id = t.employee_id
             WHERE e.employee_no = @no AND DATE(t.start_at) = @day";
        return (await db.QueryAsync<StoredTimeRequest>(sql,
            new { no = TestSettings.EmployeeNo, day = day.ToDateTime(TimeOnly.MinValue) })).ToList();
    }

    /// <summary>
    /// Precondition for TC-25: marks E-001's time request on <paramref name="day"/> as Approved by the
    /// test manager E-000, exactly as the manager's Approve button would store it (status, reviewer, time, remarks).
    /// Returns the number of requests changed.
    /// </summary>
    public static async Task<int> ApproveTimeRequestAsync(RequestKind kind, DateOnly day)
    {
        var table = TimeTable(kind);
        await using var db = Open();
        return await db.ExecuteAsync($@"
            UPDATE {table} t
              JOIN employees e ON e.employee_id = t.employee_id
              JOIN employees m ON m.employee_no = 'E-000'
               SET t.status = 'Approved', t.reviewed_by = m.employee_id, t.reviewed_at = NOW(),
                   t.review_remarks = 'Approved (automated test precondition)'
             WHERE e.employee_no = @no AND DATE(t.start_at) = @day AND t.status = 'Pending'",
            new { no = TestSettings.EmployeeNo, day = day.ToDateTime(TimeOnly.MinValue) });
    }

    private static string TimeTable(RequestKind kind) => kind switch
    {
        RequestKind.Overtime => "overtime_requests",
        RequestKind.Undertime => "undertime_requests",
        _ => throw new ArgumentException("Only Overtime or Undertime have start/end times.", nameof(kind))
    };

    /// <summary>Total - Used for E-001's Vacation Leave in one year (what "remaining credits" means).</summary>
    public static async Task<long> GetRemainingVacationLeaveAsync(int year)
    {
        await using var db = Open();
        return await db.ExecuteScalarAsync<long>(@"
            SELECT v.total_days - v.used_days
              FROM v_employee_leave_balances v
              JOIN employees e ON e.employee_id = v.employee_id
             WHERE e.employee_no = @no AND v.leave_type_name = @type AND v.balance_year = @year",
            new { no = TestSettings.EmployeeNo, type = TestSettings.LeaveType, year });
    }
}

public enum RequestKind { Leave, Overtime, Undertime }

public class StoredLeaveRequest
{
    public int Id { get; set; }
    public int BalanceYear { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int RequestedDays { get; set; }
    public decimal WageApplied { get; set; }
    public decimal Allowance { get; set; }
    public string Status { get; set; } = string.Empty;
    public int? LinkedLeaveRequestId { get; set; }
}

public class StoredTimeRequest
{
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public long Minutes { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}
