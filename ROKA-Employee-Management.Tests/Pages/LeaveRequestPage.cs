using System.Globalization;

namespace ROKA_Employee_Management.Tests.Pages;

/// <summary>The Leave Requests page (/Requests/Leave): balance cards, "New Leave Application" form and table.</summary>
public class LeaveRequestPage(IPage page) : RequestFormPage(page, "Leave")
{
    public ILocator LeaveTypeSelect => Page.Locator("#Input_LeaveTypeId");
    public ILocator EstimatedAllowance => Page.Locator("#calculated-allowance");

    /// <summary>The "Your Leave Balance" card for one leave type and year.</summary>
    public ILocator BalanceCard(string leaveType, int year) =>
        Page.Locator(".summary-panel .portal-card").Filter(new() { HasText = leaveType }).Filter(new() { HasText = $"{year} balance" });

    public async Task SelectLeaveTypeAsync(string leaveType) =>
        await LeaveTypeSelect.SelectOptionAsync(new SelectOptionValue { Label = leaveType });

    public async Task EnterDatesAsync(DateOnly start, DateOnly end)
    {
        await StartInput.FillAsync(Iso(start));
        await EndInput.FillAsync(Iso(end));
    }

    /// <summary>Fills the whole form: leave type, dates and reason.</summary>
    public async Task FillAsync(string leaveType, DateOnly start, DateOnly end, string reason)
    {
        await SelectLeaveTypeAsync(leaveType);
        await EnterDatesAsync(start, end);
        await EnterReasonAsync(reason);
    }

    public ILocator RowsFor(DateOnly start, DateOnly end) => RowsFor(Iso(start), Iso(end));

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
