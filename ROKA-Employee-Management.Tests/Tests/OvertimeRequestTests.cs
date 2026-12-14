using System.Text.RegularExpressions;
using ROKA_Employee_Management.Tests.Infrastructure;
using ROKA_Employee_Management.Tests.Pages;

namespace ROKA_Employee_Management.Tests.Tests;

/// <summary>
/// Feature F-02 Overtime Request — test cases TC-09 to TC-16 of test plan TP-001 (Section 7.2 / 8).
/// </summary>
[TestFixture]
[Category("F-02")]
[Category("Overtime Request")]
public class OvertimeRequestTests : EmployeeTestBase
{
    private async Task<TimeRequestPage> OpenOvertimeFormAsync()
    {
        // Step 1: Open the overtime request form (My Requests > New request > Overtime).
        var overtimePage = await new SideNavigation(Page).OpenOvertimeRequestsAsync();
        await Expect(overtimePage.Form).ToBeVisibleAsync();
        return overtimePage;
    }

    /// <summary>Steps 2–5 shared by the valid-overtime cases: enter, submit, find the Pending row, check the duration.</summary>
    private async Task SubmitAndVerifySavedAsync(DateTime start, DateTime end, string reason,
        string expectedInterval, string expectedDuration, int expectedMinutes)
    {
        var overtimePage = await OpenOvertimeFormAsync();

        // Step 2: Enter start, end and reason; values accepted without validation errors.
        await overtimePage.FillAsync(start, end, reason);
        await Expect(overtimePage.CalculatedDuration).ToContainTextAsync($"({expectedMinutes} mins)");

        // Step 3: Confirm the interval and submit; a success confirmation is displayed.
        await overtimePage.SubmitAsync();
        await Expect(overtimePage.ValidationSummary).ToBeEmptyAsync();
        await Expect(overtimePage.SuccessNotice).ToContainTextAsync("Overtime request");
        await Expect(overtimePage.SuccessNotice).ToContainTextAsync("submitted");

        // Step 4: The request is listed with the entered interval and status Pending.
        var rows = overtimePage.RowsFor(start, end);
        await Expect(rows).ToHaveCountAsync(1);
        var row = overtimePage.Row(rows);
        await Expect(row.Status).ToHaveTextAsync("Pending");
        await Expect(row.SecondColumn).ToHaveTextAsync(start.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture));
        await Expect(row.DatesOrInterval).ToHaveTextAsync(expectedInterval);

        // Step 5: Check the calculated duration (minutes and hours).
        await Expect(row.AllowanceOrDuration).ToHaveTextAsync(expectedDuration);

        var stored = (await TestDatabase.GetTimeRequestsAsync(RequestKind.Overtime, DateOnly.FromDateTime(start))).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.StartAt, Is.EqualTo(start));
            Assert.That(stored.EndAt, Is.EqualTo(end));
            Assert.That(stored.Minutes, Is.EqualTo(expectedMinutes));
            Assert.That(stored.Minutes / 60m, Is.EqualTo(expectedMinutes / 60m));
            Assert.That(stored.Status, Is.EqualTo("Pending"));
        }
    }

    [Test, Order(1)]
    [Category("FR-08"), Category("FR-09"), Category("Positive Testing"), Category("Data Verification")]
    [Description("TC-09: Submit valid overtime from 18:00 to 20:00. Expected: saved as Pending; 120 minutes (2 hours).")]
    public async Task TC_09_SubmitValidOvertime_SavedAsPendingWith120Minutes()
    {
        await SubmitAndVerifySavedAsync(
            TestDates.At(7, 18), TestDates.At(7, 20),
            "Month-end report preparation",
            expectedInterval: "18:00 – 20:00", expectedDuration: "2 hrs / 120 mins", expectedMinutes: 120);
    }

    [Test, Order(2)]
    [Category("FR-09"), Category("Data Verification")]
    [Description("TC-10: Submit overtime from 18:00 to 19:45. Expected: 105 minutes (1.75 hours).")]
    public async Task TC_10_OvertimeDuration_IsCalculatedToTheMinute()
    {
        await SubmitAndVerifySavedAsync(
            TestDates.At(8, 18), TestDates.At(8, 19, 45),
            "Server maintenance support",
            expectedInterval: "18:00 – 19:45", expectedDuration: "1.75 hrs / 105 mins", expectedMinutes: 105);
    }

    [Test, Order(3)]
    [Category("FR-10"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-11: Submit overtime with an end time earlier than the start time. Expected: rejected; nothing saved.")]
    public async Task TC_11_OvertimeEndBeforeStart_IsRejected()
    {
        var day = TestDates.Day(9);
        var overtimePage = await OpenOvertimeFormAsync();

        // Step 2: Enter start 20:00, end 18:00 and a reason.
        await overtimePage.FillAsync(TestDates.At(9, 20), TestDates.At(9, 18), "Deadline work");

        // Step 3: Attempt to submit; message says the end must be later than the start.
        await overtimePage.SubmitAsync();
        await Expect(overtimePage.ValidationSummary).ToContainTextAsync(
            new Regex("end (time )?must be (after|later than) the start", RegexOptions.IgnoreCase));
        await Expect(overtimePage.SuccessNotice).ToHaveCountAsync(0);

        // Step 4: Open My Requests; no overtime request for that day exists.
        await overtimePage.Navigation.OpenOvertimeRequestsAsync();
        await Expect(overtimePage.RowsStartingOn(day)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Overtime, day), Is.Empty);
    }

    [Test, Order(4)]
    [Category("FR-11"), Category("Negative Testing")]
    [Description("TC-12: Submit overtime with a blank reason. Expected: required-field validation appears; nothing saved.")]
    public async Task TC_12_OvertimeWithBlankReason_IsRejected()
    {
        var day = TestDates.Day(10);
        var overtimePage = await OpenOvertimeFormAsync();

        // Step 2: Enter the interval and leave the reason blank.
        await overtimePage.FillAsync(TestDates.At(10, 18), TestDates.At(10, 20), "");
        await Expect(overtimePage.ReasonInput).ToHaveValueAsync("");

        // Step 3: Attempt to submit; required-field validation appears on the reason; submission blocked.
        var urlBefore = Page.Url;
        await overtimePage.TrySubmitBlockedByBrowserAsync();
        Assert.That(await overtimePage.GetReasonValidationMessageAsync(), Is.Not.Empty,
            "The reason field must show a required-field validation message.");
        await Expect(overtimePage.SuccessNotice).ToHaveCountAsync(0);
        Assert.That(Page.Url, Is.EqualTo(urlBefore), "The form must not be sent while the reason is blank.");

        // Step 4: Open My Requests; no overtime request for that day exists.
        await overtimePage.Navigation.OpenOvertimeRequestsAsync();
        await Expect(overtimePage.RowsStartingOn(day)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Overtime, day), Is.Empty);
    }

    [Test, Order(5)]
    [Category("FR-12"), Category("Boundary Value Analysis"), Category("Data Verification")]
    [Description("TC-13: Submit overtime from 22:00 to 02:00 of the next day. Expected: saved as Pending; 240 minutes (4 hours).")]
    public async Task TC_13_OvertimeCrossingMidnight_SavedWith240Minutes()
    {
        await SubmitAndVerifySavedAsync(
            TestDates.At(11, 22), TestDates.At(12, 2),
            "Overnight system migration",
            expectedInterval: $"22:00 – {TestDates.Show(TestDates.Day(12))} 02:00", expectedDuration: "4 hrs / 240 mins", expectedMinutes: 240);
    }

    [Test, Order(6)]
    [Category("FR-10"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-14: Submit overtime whose end equals its start (0 minutes). Expected: rejected; nothing saved.")]
    public async Task TC_14_OvertimeEndEqualToStart_IsRejected()
    {
        var day = TestDates.Day(15);
        var overtimePage = await OpenOvertimeFormAsync();

        // Step 2: Enter start 18:00 and end 18:00 on the same day, and a reason; no duration can be calculated.
        await overtimePage.FillAsync(TestDates.At(15, 18), TestDates.At(15, 18), "Quick hand-over");
        await Expect(overtimePage.CalculatedDuration).ToHaveTextAsync("Enter a valid start and end range.");

        // Step 3: Attempt to submit; message says the end must be later than the start.
        await overtimePage.SubmitAsync();
        await Expect(overtimePage.ValidationSummary).ToContainTextAsync("The end time must be after the start time.");
        await Expect(overtimePage.SuccessNotice).ToHaveCountAsync(0);

        // Step 4: Open My Requests; no overtime request for that day exists.
        await overtimePage.Navigation.OpenOvertimeRequestsAsync();
        await Expect(overtimePage.RowsStartingOn(day)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Overtime, day), Is.Empty);
    }

    [Test, Order(7)]
    [Category("FR-13"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-15: Submit overtime that started yesterday. Expected: the browser blocks it, the server refuses it; nothing saved.")]
    public async Task TC_15_OvertimeStartingInThePast_IsRejected()
    {
        var yesterday = TestDates.Yesterday;
        var overtimePage = await OpenOvertimeFormAsync();

        // Step 2: Enter yesterday 18:00 to 20:00 and a reason.
        await overtimePage.FillAsync(TestDates.YesterdayAt(18), TestDates.YesterdayAt(20), "Late encoding of past overtime");

        // Step 3: Attempt to submit; the browser refuses a start before now and nothing is sent.
        var urlBefore = Page.Url;
        await overtimePage.TrySubmitBlockedByBrowserAsync();
        Assert.That(await overtimePage.IsStartBeforeAllowedMinimumAsync(), Is.True,
            "The start box must refuse a date and time before now.");
        Assert.That(Page.Url, Is.EqualTo(urlBefore), "The form must not be sent with a past start.");

        // Step 4: Bypass the browser limit and submit again; the server refuses it.
        await overtimePage.RemoveBrowserDateLimitsAsync();
        await overtimePage.SubmitAsync();
        await Expect(overtimePage.ValidationSummary).ToContainTextAsync("The start time cannot be in the past.");
        await Expect(overtimePage.SuccessNotice).ToHaveCountAsync(0);

        // Step 5: Open My Requests; no overtime request for yesterday exists.
        await overtimePage.Navigation.OpenOvertimeRequestsAsync();
        await Expect(overtimePage.RowsStartingOn(yesterday)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Overtime, yesterday), Is.Empty);
    }

    [Test, Order(8)]
    [Category("FR-14"), Category("Positive Testing"), Category("Data Verification")]
    [Description("TC-16: Delete one's own Pending overtime request. Expected: request is removed from the list and from the records.")]
    public async Task TC_16_DeletePendingOvertimeRequest_RemovesIt()
    {
        var day = TestDates.Day(16);
        var start = TestDates.At(16, 18);
        var end = TestDates.At(16, 21);
        var dialogs = new RequestDialogs(Page);

        // Step 1-2: Open the overtime page and submit 18:00 to 21:00 (the Pending request to delete).
        var overtimePage = await OpenOvertimeFormAsync();
        await overtimePage.FillAsync(start, end, "Inventory count");
        await overtimePage.SubmitAsync();
        await Expect(overtimePage.SuccessNotice).ToContainTextAsync("submitted");
        var row = overtimePage.Row(overtimePage.RowsFor(start, end));
        await Expect(row.Locator).ToHaveCountAsync(1);
        await Expect(row.Status).ToHaveTextAsync("Pending");
        var requestId = await row.GetRequestIdAsync();
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Overtime, day), Has.Count.EqualTo(1));

        // Step 3: Click Delete on the row; a confirmation naming the request is shown.
        await dialogs.OpenDeleteAsync(row);
        await Expect(dialogs.DeleteText).ToContainTextAsync(requestId);

        // Step 4: Confirm; the page reloads and says the request was deleted.
        await dialogs.ConfirmDeleteAsync();
        await Expect(dialogs.Toast).ToContainTextAsync($"Request {requestId} deleted.");

        // Step 5: The request is no longer listed and no longer stored.
        await Expect(overtimePage.RowsFor(start, end)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Overtime, day), Is.Empty,
            "The deleted overtime request must be removed from the records.");
    }
}
