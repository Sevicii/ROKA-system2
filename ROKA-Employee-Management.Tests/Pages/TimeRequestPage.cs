using System.Globalization;

namespace ROKA_Employee_Management.Tests.Pages;

/// <summary>
/// The Overtime Requests (/Requests/Overtime) or Undertime Requests (/Requests/Undertime) page.
/// Both use a start and an end date-and-time. For undertime the start is the absence start
/// and the end is the scheduled shift end.
/// </summary>
public class TimeRequestPage(IPage page, string requestType) : RequestFormPage(page, requestType)
{
    public async Task EnterIntervalAsync(DateTime start, DateTime end)
    {
        await StartInput.FillAsync(Iso(start));
        await EndInput.FillAsync(Iso(end));
    }

    /// <summary>Fills start, end and reason (pass "" to leave the reason blank).</summary>
    public async Task FillAsync(DateTime start, DateTime end, string reason)
    {
        await EnterIntervalAsync(start, end);
        await EnterReasonAsync(reason);
    }

    public ILocator RowsFor(DateTime start, DateTime end) => RowsFor(Iso(start), Iso(end));

    private static string Iso(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
}
