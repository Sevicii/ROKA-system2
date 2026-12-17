using System.Globalization;

namespace ROKA_Employee_Management.Tests.Pages;

/// <summary>
/// "My Requests" (/Requests/MyRequests): the employee's own requests, the same page Managers and Admins use
/// (Views/Shared/_MyRequestsPage.cshtml, wwwroot/js/myrequests.js). Requests are filed, edited and deleted in popups.
/// </summary>
public class MyRequestsPage(IPage page)
{
    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    public SideNavigation Navigation { get; } = new(page);

    public ILocator Directory => page.Locator("#mr-directory");

    public async Task WaitUntilShownAsync() => await Assertions.Expect(Directory).ToBeVisibleAsync();

    // ---------------- New Request / Edit popup ----------------

    public ILocator NewButton => page.Locator("#mr-new-button");
    public ILocator Dialog => page.Locator("#mr-new-dialog");
    public ILocator DialogTitle => page.Locator("#mr-new-title");
    public ILocator TypeSelect => page.Locator("#mr-type");
    public ILocator LeaveTypeSelect => page.Locator("#mr-leave-type");
    public ILocator StartInput => page.Locator("#mr-start");
    public ILocator EndInput => page.Locator("#mr-end");
    public ILocator ReasonInput => page.Locator("#mr-reason");
    public ILocator SubmitButton => page.Locator("#mr-submit");

    /// <summary>The (hidden) file box behind "Browse…" (leave requests only).</summary>
    public ILocator AttachmentInput => page.Locator("#mr-attachment");

    /// <summary>"Duration: 2 days" / "Duration: 1.8 hrs (105 mins)", worked out while typing.</summary>
    public ILocator Estimate => page.Locator("#mr-estimate");

    /// <summary>Why the popup refused the request: the page's own check, or the server's message.</summary>
    public ILocator FormError => page.Locator("#mr-form-error");

    /// <summary>Message shown after the page reloads (submitted / updated / deleted).</summary>
    public ILocator Toast => page.Locator("#admin-toast");

    /// <summary>Clicks New Request and chooses the request type (Leave, Overtime or Undertime).</summary>
    public async Task OpenNewAsync(string requestType)
    {
        await NewButton.ClickAsync();
        await Assertions.Expect(Dialog).ToBeVisibleAsync();
        await TypeSelect.SelectOptionAsync(requestType);   // also clears the dates (the input kind changes)
    }

    public async Task SelectLeaveTypeAsync(string leaveType) =>
        await LeaveTypeSelect.SelectOptionAsync(new SelectOptionValue { Label = leaveType });

    public async Task EnterDatesAsync(DateOnly start, DateOnly end)
    {
        await StartInput.FillAsync(Iso(start));
        await EndInput.FillAsync(Iso(end));
    }

    public async Task EnterIntervalAsync(DateTime start, DateTime end)
    {
        await StartInput.FillAsync(Iso(start));
        await EndInput.FillAsync(Iso(end));
    }

    public async Task EnterReasonAsync(string reason) => await ReasonInput.FillAsync(reason);

    /// <summary>Opens New Request > Leave and fills leave type, dates and reason.</summary>
    public async Task FillLeaveAsync(string leaveType, DateOnly start, DateOnly end, string reason)
    {
        await OpenNewAsync("Leave");
        await SelectLeaveTypeAsync(leaveType);
        await EnterDatesAsync(start, end);
        await EnterReasonAsync(reason);
    }

    /// <summary>Opens New Request > Overtime / Undertime and fills start, end and reason ("" leaves it blank).</summary>
    public async Task FillTimeAsync(string requestType, DateTime start, DateTime end, string reason)
    {
        await OpenNewAsync(requestType);
        await EnterIntervalAsync(start, end);
        await EnterReasonAsync(reason);
    }

    /// <summary>
    /// Clicks Submit (or Save Changes) and waits for the outcome: the page reloads and shows the toast,
    /// or the popup stays open with a message in <see cref="FormError"/>.
    /// </summary>
    public async Task SubmitAsync()
    {
        await SubmitButton.ClickAsync();
        // Both elements are always in the page (hidden); wait for whichever one is shown.
        await Assertions.Expect(Toast.Or(FormError).Filter(new() { Visible = true }).First).ToBeVisibleAsync();
    }

    /// <summary>True when the start box refuses its value because it is before the earliest allowed date / time (its min).</summary>
    public async Task<bool> IsStartBeforeAllowedMinimumAsync() =>
        await StartInput.EvaluateAsync<bool>("el => el.validity.rangeUnderflow");

    /// <summary>The value of the leave-type option with this name (what the popup would send as leaveTypeId).</summary>
    public async Task<string> LeaveTypeIdAsync(string leaveType) =>
        await LeaveTypeSelect.Locator("option").Filter(new() { HasText = leaveType }).First.GetAttributeAsync("value") ?? string.Empty;

    // ---------------- Table ----------------

    /// <summary>Status tabs above the table: pending (the default), approved, rejected, all.</summary>
    public async Task ShowStatusAsync(string status) =>
        await page.Locator($"[data-testid='mr-filter-{status}']").ClickAsync();

    /// <summary>Rows whose stored start / end match (yyyy-MM-dd for leave, yyyy-MM-ddTHH:mm otherwise).</summary>
    public ILocator RowsFor(string start, string end) =>
        page.Locator($"#mr-body tr[data-id][data-start='{start}'][data-end='{end}']");

    public ILocator RowsFor(DateOnly start, DateOnly end) => RowsFor(Iso(start), Iso(end));
    public ILocator RowsFor(DateTime start, DateTime end) => RowsFor(Iso(start), Iso(end));

    /// <summary>Rows that start on a given date (any end, any type).</summary>
    public ILocator RowsStartingOn(DateOnly day) =>
        page.Locator($"#mr-body tr[data-id][data-start^='{Iso(day)}']");

    public MyRequestRow Row(ILocator row) => new(row);

    // ---------------- Delete popup ----------------

    public ILocator DeleteDialog => page.Locator("#mr-delete-dialog");
    public ILocator DeleteId => page.Locator("#mr-delete-id");
    public ILocator DeleteConfirm => page.Locator("#mr-delete-confirm");

    public async Task OpenEditAsync(MyRequestRow row)
    {
        await row.EditButton.ClickAsync();
        await Assertions.Expect(Dialog).ToBeVisibleAsync();
    }

    public async Task OpenDeleteAsync(MyRequestRow row)
    {
        await row.DeleteButton.ClickAsync();
        await Assertions.Expect(DeleteDialog).ToBeVisibleAsync();
    }

    public async Task ConfirmDeleteAsync()
    {
        await DeleteConfirm.ClickAsync();
        await Assertions.Expect(Toast).ToBeVisibleAsync();
    }

    // ---------------- Straight to the server ----------------

    /// <summary>
    /// Sends a New Request exactly as the popup would (POST to the page's data-create-url with its anti-forgery
    /// token), without the page's own checks. Used to prove the server enforces a rule too.
    /// </summary>
    public Task<(int Status, string Message)> PostNewRequestAsync(IDictionary<string, string> values) =>
        PostAsync("data-create-url", values);

    /// <summary>Sends the Delete call the popup would send, for a request whose Delete button is not shown.</summary>
    public Task<(int Status, string Message)> PostDeleteAsync(string requestId) =>
        PostAsync("data-delete-url", new Dictionary<string, string> { ["requestId"] = requestId });

    /// <summary>Sends the Save Changes call the Edit popup would send, for a request whose Edit button is not shown.</summary>
    public Task<(int Status, string Message)> PostUpdateAsync(IDictionary<string, string> values) =>
        PostAsync("data-update-url", values);

    /// <summary>Sends a New Request with one attached file (multipart, as the popup does), without the page's own checks.</summary>
    public async Task<(int Status, string Message)> PostNewRequestWithFileAsync(IDictionary<string, string> values,
        string fileName, string contentType, byte[] content)
    {
        var result = await page.EvaluateAsync<System.Text.Json.JsonElement>(@"async ({ values, fileName, contentType, base64 }) => {
            const url = document.getElementById('mr-directory').getAttribute('data-create-url');
            const token = document.querySelector('input[name=""__RequestVerificationToken""]').value;
            const data = new FormData();
            for (const [k, v] of Object.entries(values)) data.append(k, v);
            const bytes = Uint8Array.from(atob(base64), c => c.charCodeAt(0));
            data.append('attachment', new File([bytes], fileName, { type: contentType }));
            const response = await fetch(url, {
                method: 'POST',
                credentials: 'same-origin',
                headers: { 'RequestVerificationToken': token },
                body: data
            });
            const json = await response.json().catch(() => ({}));
            return { status: response.status, message: json.message || '' };
        }", new { values, fileName, contentType, base64 = Convert.ToBase64String(content) });
        return (result.GetProperty("status").GetInt32(), result.GetProperty("message").GetString() ?? string.Empty);
    }

    private async Task<(int Status, string Message)> PostAsync(string urlAttribute, IDictionary<string, string> values)
    {
        var result = await page.EvaluateAsync<System.Text.Json.JsonElement>(@"async ({ attr, values }) => {
            const url = document.getElementById('mr-directory').getAttribute(attr);
            const token = document.querySelector('input[name=""__RequestVerificationToken""]').value;
            const response = await fetch(url, {
                method: 'POST',
                credentials: 'same-origin',
                headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'RequestVerificationToken': token },
                body: new URLSearchParams(values).toString()
            });
            const json = await response.json().catch(() => ({}));
            return { status: response.status, message: json.message || '' };
        }", new { attr = urlAttribute, values });
        return (result.GetProperty("status").GetInt32(), result.GetProperty("message").GetString() ?? string.Empty);
    }

    // ---------------- Expected wording of the "Date & Duration" column ----------------

    /// <summary>"Dec 22, 2026 · 1 day", "Dec 22–23, 2026 · 2 days" or "Dec 28 – Jan 3, 2026 · 7 days".</summary>
    public static string LeaveText(DateOnly start, DateOnly end, int days)
    {
        string span;
        if (start == end) span = start.ToString("MMM d, yyyy", C);
        else if (start.Year == end.Year && start.Month == end.Month) span = start.ToString("MMM d", C) + "–" + end.ToString("d, yyyy", C);
        else span = start.ToString("MMM d", C) + " – " + end.ToString("MMM d, yyyy", C);
        return $"{span} · {days} {(days == 1 ? "day" : "days")}";
    }

    /// <summary>"Nov 18, 2026 18:00 – Nov 18, 2026 20:00 · 2 hrs (120 mins)" (RequestService.DescribeTimeSpan).</summary>
    public static string TimeText(DateTime start, DateTime end)
    {
        var minutes = (long)Math.Round((end - start).TotalMinutes);
        var h = (minutes / 60m).ToString("0.#", C);
        return $"{start.ToString("MMM d, yyyy HH:mm", C)} – {end.ToString("MMM d, yyyy HH:mm", C)} · {h} hrs ({minutes} mins)";
    }

    public static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", C);
    public static string Iso(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm", C);
}

/// <summary>One row of the My Requests table.</summary>
public class MyRequestRow(ILocator row)
{
    public ILocator Locator => row;
    public ILocator Status => row.Locator(".mr-status");
    public ILocator Cells => row.Locator("td");

    /// <summary>Column 2: Leave / Overtime / Undertime.</summary>
    public ILocator Type => Cells.Nth(1);

    /// <summary>Column 3: "Date &amp; Duration".</summary>
    public ILocator DateAndDuration => Cells.Nth(2);

    /// <summary>Column 4: the reason.</summary>
    public ILocator Reason => Cells.Nth(3);

    public ILocator ViewButton => row.Locator("[data-mr-action='view']");

    /// <summary>Only on Pending rows; absent once the request is decided.</summary>
    public ILocator EditButton => row.Locator("[data-mr-action='edit']");

    /// <summary>Only on Pending rows; absent once the request is decided.</summary>
    public ILocator DeleteButton => row.Locator("[data-mr-action='delete']");

    /// <summary>The request ID, e.g. "#OT-007".</summary>
    public async Task<string> GetRequestIdAsync() => await row.GetAttributeAsync("data-id") ?? string.Empty;
}
