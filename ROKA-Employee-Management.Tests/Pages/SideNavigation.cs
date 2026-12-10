namespace ROKA_Employee_Management.Tests.Pages;

/// <summary>The left navigation menu shown on every page after login ("My Requests" area).</summary>
public class SideNavigation(IPage page)
{
    public async Task<DashboardPage> OpenDashboardAsync()
    {
        await page.Locator("#dash-nav-dashboard").ClickAsync();
        return new DashboardPage(page);
    }

    public async Task<LeaveRequestPage> OpenLeaveRequestsAsync()
    {
        await page.Locator("#dash-nav-leave").ClickAsync();
        var leavePage = new LeaveRequestPage(page);
        await leavePage.WaitUntilShownAsync();
        return leavePage;
    }

    public async Task<TimeRequestPage> OpenOvertimeRequestsAsync()
    {
        await page.Locator("#dash-nav-overtime").ClickAsync();
        var overtimePage = new TimeRequestPage(page, "Overtime");
        await overtimePage.WaitUntilShownAsync();
        return overtimePage;
    }

    public async Task<TimeRequestPage> OpenUndertimeRequestsAsync()
    {
        await page.Locator("#dash-nav-undertime").ClickAsync();
        var undertimePage = new TimeRequestPage(page, "Undertime");
        await undertimePage.WaitUntilShownAsync();
        return undertimePage;
    }

    public async Task<RequestHistoryPage> OpenRequestHistoryAsync()
    {
        await page.Locator("#dash-nav-history").ClickAsync();
        var history = new RequestHistoryPage(page);
        await history.WaitUntilShownAsync();
        return history;
    }
}
