namespace ROKA_Employee_Management.Tests.Infrastructure;

/// <summary>
/// Run settings for the test suite. Values come from an environment variable first,
/// then from test.runsettings (TestRunParameters), then from the defaults below.
/// </summary>
public static class TestSettings
{
    public static string BaseUrl => Get("ELOMS_BASE_URL", "http://localhost:5056").TrimEnd('/');

    /// <summary>
    /// ELOMS_DB (environment variable or test.runsettings), otherwise the web project's
    /// User Secrets ("ConnectionStrings:DefaultConnection"), so the password lives in one place
    /// and is never committed.
    /// </summary>
    public static string ConnectionString =>
        NullIfEmpty(Get("ELOMS_DB", ""))
        ?? WebProjectUserSecret("ConnectionStrings:DefaultConnection")
        ?? throw new InvalidOperationException(
            "No database connection string. Set it once with (from the web project folder): " +
            "dotnet user-secrets set \"ConnectionStrings:DefaultConnection\" \"Server=localhost;Port=3306;Database=roka_ems;User=root;Password=...\" " +
            "or set the ELOMS_DB environment variable.");

    // Same id as <UserSecretsId> in ROKA-Employee-Management.csproj.
    private const string WebUserSecretsId = "roka-employee-management-7f3c2a91";

    /// <summary>Reads one key from the web project's secrets.json (Windows: %APPDATA%\Microsoft\UserSecrets\{id}).</summary>
    private static string? WebProjectUserSecret(string key)
    {
        var root = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "UserSecrets")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".microsoft", "usersecrets");
        var file = Path.Combine(root, WebUserSecretsId, "secrets.json");
        if (!File.Exists(file)) return null;

        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        return json.RootElement.TryGetProperty(key, out var value) ? NullIfEmpty(value.GetString() ?? "") : null;
    }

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
