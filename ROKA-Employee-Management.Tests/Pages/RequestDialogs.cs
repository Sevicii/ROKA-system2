using System.Globalization;

namespace ROKA_Employee_Management.Tests.Pages;

/// <summary>
/// The pop-ups shared by every request table (Views/Shared/_RequestDialogs.cshtml, wwwroot/js/Dashboard.js):
/// Edit request, Delete confirmation, and the toast message shown after the page reloads.
/// </summary>
public class RequestDialogs(IPage page)
{
    public ILocator EditDialog => page.Locator("#dash-edit-dialog");
    public ILocator EditStartAt => page.Locator("#dash-edit-start-at");
    public ILocator EditEndAt => page.Locator("#dash-edit-end-at");
    public ILocator EditReason => page.Locator("#dash-edit-reason");
    public ILocator EditSave => page.Locator("#dash-edit-save");
    public ILocator EditError => page.Locator("#dash-edit-error");

    public ILocator DeleteDialog => page.Locator("#dash-delete-dialog");
    public ILocator DeleteText => page.Locator("#dash-delete-text");
    public ILocator DeleteConfirm => page.Locator("#dash-delete-confirm");

    /// <summary>Message shown at the bottom of the page after an edit or delete.</summary>
    public ILocator Toast => page.Locator("#dash-toast");

    /// <summary>Clicks the row's Edit button and waits for the Edit popup.</summary>
    public async Task OpenEditAsync(RequestRow row)
    {
        await row.EditButton.ClickAsync();
        await Assertions.Expect(EditDialog).ToBeVisibleAsync();
    }

    /// <summary>Changes start, end and reason in the Edit popup of an overtime / undertime request and saves.</summary>
    public async Task SaveTimeRequestChangesAsync(DateTime start, DateTime end, string reason)
    {
        await EditStartAt.FillAsync(start.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture));
        await EditEndAt.FillAsync(end.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture));
        await EditReason.FillAsync(reason);
        await EditSave.ClickAsync();
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
    }

    /// <summary>Clicks the row's Delete button and waits for the confirmation popup.</summary>
    public async Task OpenDeleteAsync(RequestRow row)
    {
        await row.DeleteButton.ClickAsync();
        await Assertions.Expect(DeleteDialog).ToBeVisibleAsync();
    }

    public async Task ConfirmDeleteAsync()
    {
        await DeleteConfirm.ClickAsync();
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
    }

    /// <summary>
    /// Sends the same Delete call the popup sends (POST /Requests/Delete with the page's anti-forgery token),
    /// without using the (disabled) button. Returns the HTTP status and the server's message.
    /// Used to check that the server itself refuses a change, not only the screen.
    /// </summary>
    public async Task<(int Status, string Message)> SendDeleteDirectlyAsync(string requestId)
    {
        var result = await page.EvaluateAsync<System.Text.Json.JsonElement>(@"async id => {
            const section = document.getElementById('dash-recent');
            const token = document.querySelector('input[name=""__RequestVerificationToken""]').value;
            const response = await fetch(section.getAttribute('data-delete-url'), {
                method: 'POST',
                credentials: 'same-origin',
                headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'RequestVerificationToken': token },
                body: new URLSearchParams({ requestId: id }).toString()
            });
            const json = await response.json().catch(() => ({}));
            return { status: response.status, message: json.message || '' };
        }", requestId);
        return (result.GetProperty("status").GetInt32(), result.GetProperty("message").GetString() ?? string.Empty);
    }
}
