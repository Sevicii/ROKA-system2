namespace ROKA_Employee_Management.Tests.Pages;

/// <summary>The employee's left navigation menu: Dashboard, My Requests and (at the bottom) Request History.</summary>
public class SideNavigation(IPage page)
{
    public async Task<DashboardPage> OpenDashboardAsync()
    {
        await ClickAsync("#dash-nav-dashboard");
        return new DashboardPage(page);
    }

    /// <summary>My Requests: where leave, overtime and undertime requests are filed, edited and deleted.</summary>
    public async Task<MyRequestsPage> OpenMyRequestsAsync()
    {
        await ClickAsync("#dash-nav-myrequests");
        var myRequests = new MyRequestsPage(page);
        await myRequests.WaitUntilShownAsync();
        return myRequests;
    }

    public async Task<RequestHistoryPage> OpenRequestHistoryAsync()
    {
        await ClickAsync("#dash-nav-history");
        var history = new RequestHistoryPage(page);
        await history.WaitUntilShownAsync();
        return history;
    }

    /// <summary>
    /// Clicks a menu link. A popup that is still open (e.g. after a refused request) covers the page,
    /// so it is closed first with Escape, as a user would.
    /// </summary>
    private async Task ClickAsync(string selector)
    {
        var openDialogs = page.Locator("dialog[open]");
        if (await openDialogs.CountAsync() > 0)
        {
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(openDialogs).ToHaveCountAsync(0);
        }
        await page.Locator(selector).ClickAsync();
    }
}
