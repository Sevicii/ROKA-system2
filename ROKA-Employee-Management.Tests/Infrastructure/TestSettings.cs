namespace ROKA_Employee_Management.Tests.Infrastructure;

/// <summary>
/// Run settings for the test suite. Values come from an environment variable first,
/// then from test.runsettings (TestRunParameters), then from the defaults below.
/// </summary>
public static class TestSettings
{
    public static string BaseUrl => Get("ELOMS_BASE_URL", "http://localhost:5056").TrimEnd('/');

    public static string ConnectionString =>
        Get("ELOMS_DB", "Server=localhost;Port=3306;Database=roka_ems;User=root;Password=ROKA123!");

    public static bool Headless => !string.Equals(Get("ELOMS_HEADLESS", "true"), "false", StringComparison.OrdinalIgnoreCase);

    public static float SlowMo => float.TryParse(Get("ELOMS_SLOWMO_MS", "0"), out var ms) ? ms : 0;

    /// <summary>Optional path to a Chromium/Chrome executable (when Playwright's own browser is not installed).</summary>
    public static string? BrowserExecutable => NullIfEmpty(Get("ELOMS_BROWSER_PATH", ""));

    // Test account E-001 (Section 4.4 of the test plan), created by TestDatabase.PrepareAsync.
    public const string EmployeeNo = "E-001";
    public const string EmployeeEmail = "e001.employee@roka.local";
    public const string EmployeePassword = "Password123!";
    public const decimal DailyWage = 800.00m;
    public const string LeaveType = "Vacation Leave";
    public const int StartingLeaveBalance = 10;

    private static string Get(string name, string fallback)
    {
        var fromEnvironment = Environment.GetEnvironmentVariable(name);
        if (!string.IsNullOrWhiteSpace(fromEnvironment)) return fromEnvironment;
        var fromRunSettings = TestContext.Parameters.Get(name);
        return string.IsNullOrWhiteSpace(fromRunSettings) ? fallback : fromRunSettings;
    }

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
