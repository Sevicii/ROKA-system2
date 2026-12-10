using System.Text.RegularExpressions;

namespace ROKA_Employee_Management.Tests.Pages;

/// <summary>The employee dashboard (/Dashboard): leave balances by type and year.</summary>
public class DashboardPage(IPage page)
{
    public SideNavigation Navigation { get; } = new(page);

    public async Task WaitUntilShownAsync() =>
        await Assertions.Expect(page.Locator("#dash-balances")).ToBeVisibleAsync();

    /// <summary>The balance tile for a leave type and balance year.</summary>
    public ILocator BalanceTile(string leaveType, int year) =>
        page.Locator($".dash-balance[data-type='{leaveType}'][data-year='{year}']");

    /// <summary>Remaining (available) days shown on the tile, e.g. "10/10 days" returns 10.</summary>
    public async Task<int> GetRemainingDaysAsync(string leaveType, int year)
    {
        var tile = BalanceTile(leaveType, year);
        await Assertions.Expect(tile).ToBeVisibleAsync();
        var amount = await tile.Locator(".dash-balance-amount").InnerTextAsync();
        var match = Regex.Match(amount, @"(\d+(?:\.\d+)?)\s*/\s*(\d+(?:\.\d+)?)");
        if (!match.Success) throw new AssertionException($"Unexpected balance text: '{amount}'");
        return (int)decimal.Parse(match.Groups[1].Value);
    }
}
