using System.Globalization;
using System.Text.RegularExpressions;
using ROKA_Employee_Management.Tests.Infrastructure;
using ROKA_Employee_Management.Tests.Pages;

namespace ROKA_Employee_Management.Tests.Tests;

/// <summary>
/// Feature F-03 Undertime Request — test cases TC-11 to TC-15 of test plan TP-001 (Section 7.3 / 8).
/// For undertime, the start is the absence start and the end is the scheduled shift end.
/// </summary>
[TestFixture]
[Category("F-03")]
[Category("Undertime Request")]
public class UndertimeRequestTests : EmployeeTestBase
{
    private async Task<TimeRequestPage> OpenUndertimeFormAsync()
    {
        // Open the undertime request form (My Requests > New request > Undertime).
        var undertimePage = await new SideNavigation(Page).OpenUndertimeRequestsAsync();
        await Expect(undertimePage.Form).ToBeVisibleAsync();
        return undertimePage;
    }

    private async Task SubmitAndVerifySavedAsync(DateTime absenceStart, DateTime shiftEnd, string reason,
        string expectedInterval, string expectedDuration, int expectedMinutes)
    {
        var undertimePage = await OpenUndertimeFormAsync();

        // Enter absence start, scheduled shift end and the reason; accepted without errors.
        await undertimePage.FillAsync(absenceStart, shiftEnd, reason);
        await Expect(undertimePage.CalculatedDuration).ToContainTextAsync($"({expectedMinutes} mins)");

        // Confirm the interval and submit; a success confirmation is displayed.
        await undertimePage.SubmitAsync();
        await Expect(undertimePage.ValidationSummary).ToBeEmptyAsync();
        await Expect(undertimePage.SuccessNotice).ToContainTextAsync("Undertime request");
        await Expect(undertimePage.SuccessNotice).ToContainTextAsync("submitted");

        // Open My Requests: listed with the entered interval and status Pending.
        var rows = undertimePage.RowsFor(absenceStart, shiftEnd);
        await Expect(rows).ToHaveCountAsync(1);
        var row = undertimePage.Row(rows);
        await Expect(row.Status).ToHaveTextAsync("Pending");
        await Expect(row.SecondColumn).ToHaveTextAsync(absenceStart.ToString("MMM d, yyyy", CultureInfo.InvariantCulture));
        await Expect(row.DatesOrInterval).ToHaveTextAsync(expectedInterval);

        // Check the calculated duration.
        await Expect(row.AllowanceOrDuration).ToHaveTextAsync(expectedDuration);

        var stored = (await TestDatabase.GetTimeRequestsAsync(RequestKind.Undertime, DateOnly.FromDateTime(absenceStart))).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.StartAt, Is.EqualTo(absenceStart));
            Assert.That(stored.EndAt, Is.EqualTo(shiftEnd));
            Assert.That(stored.Minutes, Is.EqualTo(expectedMinutes));
            Assert.That(stored.Status, Is.EqualTo("Pending"));
        }
    }

    private async Task VerifyRejectedAsync(DateTime absenceStart, DateTime shiftEnd, string reason, bool blockedByBrowser)
    {
        var day = DateOnly.FromDateTime(absenceStart);
        var undertimePage = await OpenUndertimeFormAsync();

        // Step 2: Enter the values.
        await undertimePage.FillAsync(absenceStart, shiftEnd, reason);

        // Step 3: Attempt to submit; submission is blocked with a validation message.
        if (blockedByBrowser)
        {
            var urlBefore = Page.Url;
            await undertimePage.TrySubmitBlockedByBrowserAsync();
            Assert.That(await undertimePage.GetReasonValidationMessageAsync(), Is.Not.Empty,
                "The reason field must show a required-field validation message.");
            Assert.That(Page.Url, Is.EqualTo(urlBefore), "The form must not be sent while the reason is blank.");
        }
        else
        {
            await undertimePage.SubmitAsync();
            await Expect(undertimePage.ValidationSummary).ToContainTextAsync(
                new Regex("end (time )?must be (after|later than) the start", RegexOptions.IgnoreCase));
        }
        await Expect(undertimePage.SuccessNotice).ToHaveCountAsync(0);

        // Step 4: Open My Requests; no undertime request exists for that day.
        await undertimePage.Navigation.OpenUndertimeRequestsAsync();
        await Expect(undertimePage.RowsStartingOn(day)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Undertime, day), Is.Empty);
    }

    [Test, Order(1)]
    [Category("FR-11"), Category("FR-12"), Category("Positive Testing"), Category("Data Verification")]
    [Description("TC-11: Submit valid undertime from 15:00 to 17:00. Expected: saved as Pending; 120 minutes (2 hours).")]
    public async Task TC_11_SubmitValidUndertime_SavedAsPendingWith120Minutes()
    {
        await SubmitAndVerifySavedAsync(
            new DateTime(2027, 1, 5, 15, 0, 0), new DateTime(2027, 1, 5, 17, 0, 0), "Medical appointment",
            expectedInterval: "15:00 – 17:00", expectedDuration: "2 hrs / 120 mins", expectedMinutes: 120);
    }

    [Test, Order(2)]
    [Category("FR-12"), Category("Data Verification")]
    [Description("TC-12: Submit undertime from 16:15 to 17:00. Expected: 45 minutes (0.75 hours).")]
    public async Task TC_12_UndertimeDuration_IsCalculatedToTheMinute()
    {
        await SubmitAndVerifySavedAsync(
            new DateTime(2027, 1, 6, 16, 15, 0), new DateTime(2027, 1, 6, 17, 0, 0), "Family errand",
            expectedInterval: "16:15 – 17:00", expectedDuration: "0.75 hrs / 45 mins", expectedMinutes: 45);
    }

    [Test, Order(3)]
    [Category("FR-13"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-13: Submit undertime with an end time earlier than the start time. Expected: rejected; nothing saved.")]
    public async Task TC_13_UndertimeEndBeforeStart_IsRejected()
    {
        await VerifyRejectedAsync(new DateTime(2027, 1, 7, 17, 0, 0), new DateTime(2027, 1, 7, 15, 0, 0),
            "Personal errand", blockedByBrowser: false);
    }

    [Test, Order(4)]
    [Category("FR-14"), Category("Negative Testing")]
    [Description("TC-14: Submit undertime with a blank reason. Expected: required-field validation appears; nothing saved.")]
    public async Task TC_14_UndertimeWithBlankReason_IsRejected()
    {
        await VerifyRejectedAsync(new DateTime(2027, 1, 8, 15, 0, 0), new DateTime(2027, 1, 8, 17, 0, 0),
            "", blockedByBrowser: true);
    }

    [Test, Order(5)]
    [Category("FR-15"), Category("Business Rule Verification")]
    [Description("TC-15: Submit undertime and compare leave balances before and after. Expected: saved as Undertime; leave credits unchanged.")]
    public async Task TC_15_Undertime_DoesNotDeductLeaveCredits()
    {
        var day = new DateOnly(2027, 1, 11);
        var absenceStart = new DateTime(2027, 1, 11, 15, 0, 0);
        var shiftEnd = new DateTime(2027, 1, 11, 17, 0, 0);
        const string vacationLeave = TestSettings.LeaveType;

        // Step 1: Open the dashboard and note the Vacation Leave balances: 10 (2026) and 10 (2027).
        var dashboard = await new SideNavigation(Page).OpenDashboardAsync();
        await dashboard.WaitUntilShownAsync();
        var before2026 = await dashboard.GetRemainingDaysAsync(vacationLeave, 2026);
        var before2027 = await dashboard.GetRemainingDaysAsync(vacationLeave, 2027);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(before2026, Is.EqualTo(10));
            Assert.That(before2027, Is.EqualTo(10));
        }

        // Step 2: Open the undertime request form.
        var undertimePage = await dashboard.Navigation.OpenUndertimeRequestsAsync();

        // Step 3: Enter absence start, scheduled shift end and reason.
        await undertimePage.FillAsync(absenceStart, shiftEnd, "Bank transaction");

        // Step 4: Confirm and submit; success confirmation displayed.
        await undertimePage.SubmitAsync();
        await Expect(undertimePage.SuccessNotice).ToContainTextAsync("Undertime request");

        // Step 5: Open My Requests: listed as an Undertime request, Pending; no leave request for 11 Jan 2027.
        var history = await undertimePage.Navigation.OpenRequestHistoryAsync();
        var undertimeRows = history.RowsOfTypeStartingOn("Undertime", day);
        await Expect(undertimeRows).ToHaveCountAsync(1);
        await Expect(undertimeRows.Locator(".dash-status")).ToHaveTextAsync("Pending");
        await Expect(history.RowsOfTypeStartingOn("Leave", day)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetLeaveRequestsAsync(day, day), Is.Empty, "Undertime must not create a leave request.");

        // Step 6: Back on the dashboard, the balances are unchanged.
        dashboard = await history.Navigation.OpenDashboardAsync();
        await dashboard.WaitUntilShownAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await dashboard.GetRemainingDaysAsync(vacationLeave, 2026), Is.EqualTo(before2026));
            Assert.That(await dashboard.GetRemainingDaysAsync(vacationLeave, 2027), Is.EqualTo(before2027));
            Assert.That(await TestDatabase.GetRemainingVacationLeaveAsync(2026), Is.EqualTo(10));
            Assert.That(await TestDatabase.GetRemainingVacationLeaveAsync(2027), Is.EqualTo(10));
        }
    }
}
