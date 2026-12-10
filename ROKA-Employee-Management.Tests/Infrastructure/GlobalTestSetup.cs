using ROKA_Employee_Management.Tests.Infrastructure;

namespace ROKA_Employee_Management.Tests;

/// <summary>Runs once before any test in the assembly: prepares the Section 4.4 test data.</summary>
[SetUpFixture]
public class GlobalTestSetup
{
    [OneTimeSetUp]
    public async Task PrepareTestDataAsync()
    {
        await TestDatabase.PrepareAsync();
    }
}
