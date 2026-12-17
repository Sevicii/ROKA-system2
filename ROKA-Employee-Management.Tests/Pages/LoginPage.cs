using System.Text.RegularExpressions;

namespace ROKA_Employee_Management.Tests.Pages;

/// <summary>The login page (/Account/Login).</summary>
public class LoginPage(IPage page)
{
    private ILocator Email => page.Locator("#login-email-input");
    private ILocator Password => page.Locator("#login-password-input");
    private ILocator Submit => page.Locator("#login-submit-button");

    /// <summary>
    /// Opens the login page. Waits for the HTML to be ready (DOMContentLoaded), not for the full "load" event:
    /// the page also pulls a Google Fonts stylesheet from the internet, and a slow font download (or the app's
    /// first request after starting) must not fail the test before it starts. The form fields are then waited
    /// for as usual by the locators in <see cref="LogInAsync"/>.
    /// </summary>
    public async Task GotoAsync() => await page.GotoAsync("/Account/Login", new PageGotoOptions
    {
        WaitUntil = WaitUntilState.DOMContentLoaded,
        Timeout = 60_000
    });

    /// <summary>Logs in and waits until the employee dashboard is shown.</summary>
    public async Task LogInAsync(string email, string password)
    {
        await Email.FillAsync(email);
        await Password.FillAsync(password);
        await Submit.ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("/Dashboard", RegexOptions.IgnoreCase));
    }
}
