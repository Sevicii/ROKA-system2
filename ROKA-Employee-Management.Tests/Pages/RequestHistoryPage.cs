using System.Globalization;

namespace ROKA_Employee_Management.Tests.Pages;

/// <summary>Request History (/Requests/History): every request of the employee, all types.</summary>
public class RequestHistoryPage(IPage page)
{
    public SideNavigation Navigation { get; } = new(page);

    public async Task WaitUntilShownAsync() =>
        await Assertions.Expect(page.Locator("#dash-table")).ToBeVisibleAsync();

    /// <summary>Rows of one request type that start on the given date.</summary>
    public ILocator RowsOfTypeStartingOn(string requestType, DateOnly day) =>
        page.Locator($"#dash-table-body tr[data-type='{requestType}'][data-start^='{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}']");
}
