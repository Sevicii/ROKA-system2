using ROKA_Employee_Management.Tests.Pages;

namespace ROKA_Employee_Management.Tests.Infrastructure;

/// <summary>
/// Base class for every ELOMS UI test: one browser per test class, a fresh browser
/// context per test, and employee E-001 already logged in (the common precondition).
/// On failure a screenshot and a Playwright trace are attached to the test result.
/// </summary>
public abstract class EmployeeTestBase
{
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;
    private IBrowserContext _context = null!;

    protected IPage Page { get; private set; } = null!;

    [OneTimeSetUp]
    public async Task LaunchBrowserAsync()
    {
        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = TestSettings.Headless,
            SlowMo = TestSettings.SlowMo,
            ExecutablePath = TestSettings.BrowserExecutable
        });
    }

    [SetUp]
    public async Task OpenBrowserAndLogInAsync()
    {
        _context = await _browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = TestSettings.BaseUrl,
            ViewportSize = new ViewportSize { Width = 1440, Height = 960 },
            Locale = "en-US"
        });
        _context.SetDefaultTimeout(15_000);
        await _context.Tracing.StartAsync(new TracingStartOptions { Screenshots = true, Snapshots = true });

        Page = await _context.NewPageAsync();

        var login = new LoginPage(Page);
        await login.GotoAsync();
        await login.LogInAsync(TestSettings.EmployeeEmail, TestSettings.EmployeePassword);
    }

    [TearDown]
    public async Task CloseBrowserContextAsync()
    {
        var failed = TestContext.CurrentContext.Result.Outcome.Status == NUnit.Framework.Interfaces.TestStatus.Failed;
        var folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "playwright-artifacts");
        Directory.CreateDirectory(folder);
        var name = TestContext.CurrentContext.Test.MethodName ?? "test";

        if (failed)
        {
            var screenshot = Path.Combine(folder, name + ".png");
            await Page.ScreenshotAsync(new PageScreenshotOptions { Path = screenshot, FullPage = true });
            TestContext.AddTestAttachment(screenshot, "Screenshot at failure");

            var trace = Path.Combine(folder, name + ".trace.zip");
            await _context.Tracing.StopAsync(new TracingStopOptions { Path = trace });
            TestContext.AddTestAttachment(trace, "Playwright trace (open with: pwsh bin/Debug/net10.0/playwright.ps1 show-trace)");
        }
        else
        {
            await _context.Tracing.StopAsync();
        }

        await _context.CloseAsync();
    }

    [OneTimeTearDown]
    public async Task CloseBrowserAsync()
    {
        await _browser.CloseAsync();
        _playwright.Dispose();
    }

    protected static ILocatorAssertions Expect(ILocator locator) => Assertions.Expect(locator);
    protected static IPageAssertions Expect(IPage page) => Assertions.Expect(page);
}
