using ROKA_Employee_Management.Tests.Infrastructure;

namespace ROKA_Employee_Management.Tests;

/// <summary>
/// Runs once before any test in the assembly: starts the web app on port 5056 if it is not
/// already running, then prepares the Section 4.4 test data.
/// </summary>
[SetUpFixture]
public class GlobalTestSetup
{
    [OneTimeSetUp]
    public async Task PrepareTestDataAsync()
    {
        await AppServer.EnsureRunningAsync();
        await TestDatabase.PrepareAsync();
    }

    [OneTimeTearDown]
    public void StopApp() => AppServer.Stop();
}
