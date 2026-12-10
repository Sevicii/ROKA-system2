using System.Text.RegularExpressions;

namespace ROKA_Employee_Management.Tests.Pages;

/// <summary>The login page (/Account/Login).</summary>
public class LoginPage(IPage page)
{
    private ILocator Email => page.Locator("#login-email-input");
    private ILocator Password => page.Locator("#login-password-input");
    private ILocator Submit => page.Locator("#login-submit-button");

    public async Task GotoAsync() => await page.GotoAsync("/Account/Login");

    /// <summary>Logs in and waits until the employee dashboard is shown.</summary>
    public async Task LogInAsync(string email, string password)
    {
        await Email.FillAsync(email);
        await Password.FillAsync(password);
        await Submit.ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("/Dashboard", RegexOptions.IgnoreCase));
    }
}
