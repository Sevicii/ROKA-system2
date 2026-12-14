using System.Globalization;

namespace ROKA_Employee_Management.Tests.Pages;

/// <summary>
/// Shared parts of the Leave / Overtime / Undertime request pages: the "New request" form,
/// the success notice, the validation messages, and the "Your ... Requests" table.
/// </summary>
public abstract class RequestFormPage(IPage page, string requestType)
{
    protected IPage Page { get; } = page;

    public string RequestType { get; } = requestType;
    public SideNavigation Navigation { get; } = new(page);

    public ILocator Form => Page.Locator("#new-request-form");
    public ILocator StartInput => Page.Locator("#Input_Start");
    public ILocator EndInput => Page.Locator("#Input_End");
    public ILocator ReasonInput => Page.Locator("#Input_Reason");
    public ILocator SubmitButton => Form.Locator("button[type='submit']");

    /// <summary>Green confirmation shown after a request is saved.</summary>
    public ILocator SuccessNotice => Page.Locator(".portal-notice[role='status']");

    /// <summary>Server-side validation messages shown above the form.</summary>
    public ILocator ValidationSummary => Page.Locator("#new-request-form .portal-errors");

    public ILocator CalculatedDuration => Page.Locator("#calculated-duration");

    public async Task WaitUntilShownAsync()
    {
        await Assertions.Expect(Form).ToBeVisibleAsync();
        await Assertions.Expect(Form).ToHaveAttributeAsync("data-kind", RequestType);
    }

    public async Task EnterReasonAsync(string reason) => await ReasonInput.FillAsync(reason);

    /// <summary>Clicks Submit and waits for the page to come back (saved, or refused by the server).</summary>
    public async Task SubmitAsync()
    {
        await SubmitButton.ClickAsync();
        await Page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
    }

    /// <summary>Clicks Submit when the browser is expected to block it (required field empty).</summary>
    public async Task TrySubmitBlockedByBrowserAsync() => await SubmitButton.ClickAsync();

    /// <summary>True when the browser refuses the start value because it is before the earliest allowed date / time (the input's min).</summary>
    public async Task<bool> IsStartBeforeAllowedMinimumAsync() =>
        await StartInput.EvaluateAsync<bool>("el => el.validity.rangeUnderflow");

    /// <summary>The browser's own message on the start box ("" when valid).</summary>
    public async Task<string> GetStartValidationMessageAsync() =>
        await StartInput.EvaluateAsync<string>("el => el.validationMessage");

    /// <summary>
    /// Removes the browser-side earliest-date limit (the min attribute) from the start and end boxes,
    /// so the form can be sent anyway. Used to prove that the server enforces the rule too
    /// (as it would for an old page left open overnight, or a hand-made request).
    /// </summary>
    public async Task RemoveBrowserDateLimitsAsync()
    {
        await StartInput.EvaluateAsync("el => el.removeAttribute('min')");
        await EndInput.EvaluateAsync("el => el.removeAttribute('min')");
    }

    /// <summary>The browser's own required-field message on the reason box ("" when valid).</summary>
    public async Task<string> GetReasonValidationMessageAsync() =>
        await ReasonInput.EvaluateAsync<string>("el => el.validationMessage");

    /// <summary>All rows of the "Your ... Requests" table (filter with the helpers below).</summary>
    public ILocator RequestRows => Page.Locator("#dash-table-body tr[data-request-id]");

    /// <summary>Rows whose stored start / end match (yyyy-MM-dd for leave, yyyy-MM-ddTHH:mm otherwise).</summary>
    public ILocator RowsFor(string start, string end) =>
        Page.Locator($"#dash-table-body tr[data-request-id][data-start='{start}'][data-end='{end}']");

    /// <summary>Rows that start on a given date (any end).</summary>
    public ILocator RowsStartingOn(DateOnly day) =>
        Page.Locator($"#dash-table-body tr[data-request-id][data-start^='{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}']");

    public RequestRow Row(ILocator row) => new(row, RequestType);
}

/// <summary>One row of a request table, read cell by cell.</summary>
public class RequestRow(ILocator row, string pageType)
{
    public ILocator Locator => row;
    public ILocator Status => row.Locator(".dash-status");
    public ILocator Cells => row.Locator("td");

    /// <summary>Column 3: "Dates &amp; Duration" (leave) or "Time Interval" (overtime / undertime).</summary>
    public ILocator DatesOrInterval => Cells.Nth(2);

    /// <summary>Column 4: "Allowance" on the Leave page, "Duration" on the Overtime / Undertime pages.</summary>
    public ILocator AllowanceOrDuration => Cells.Nth(3);

    /// <summary>Column 2: leave type (Leave page), date (Overtime / Undertime page) or type (history).</summary>
    public ILocator SecondColumn => Cells.Nth(1);

    /// <summary>Column 5 on the Leave / Overtime / Undertime pages: the reason.</summary>
    public ILocator Reason => row.Locator(".dash-cell-reason");

    public ILocator ViewButton => row.Locator("[data-action='view']");
    public ILocator EditButton => row.Locator("[data-action='edit']");
    public ILocator DeleteButton => row.Locator("[data-action='delete']");

    /// <summary>The request ID shown in column 1, e.g. "OT-0007".</summary>
    public async Task<string> GetRequestIdAsync() => await row.GetAttributeAsync("data-request-id") ?? string.Empty;

    public string PageType => pageType;
}
