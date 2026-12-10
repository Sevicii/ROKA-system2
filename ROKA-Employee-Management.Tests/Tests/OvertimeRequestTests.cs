using System.Text.RegularExpressions;
using ROKA_Employee_Management.Tests.Infrastructure;
using ROKA_Employee_Management.Tests.Pages;

namespace ROKA_Employee_Management.Tests.Tests;

/// <summary>
/// Feature F-02 Overtime Request — test cases TC-06 to TC-10 of test plan TP-001 (Section 7.2 / 8).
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
    [Category("FR-06"), Category("FR-07"), Category("Positive Testing"), Category("Data Verification")]
    [Description("TC-06: Submit valid overtime from 18:00 to 20:00. Expected: saved as Pending; 120 minutes (2 hours).")]
    public async Task TC_06_SubmitValidOvertime_SavedAsPendingWith120Minutes()
    {
        await SubmitAndVerifySavedAsync(
            new DateTime(2026, 12, 21, 18, 0, 0), new DateTime(2026, 12, 21, 20, 0, 0),
            "Month-end report preparation",
            expectedInterval: "18:00 – 20:00", expectedDuration: "2 hrs / 120 mins", expectedMinutes: 120);
    }

    [Test, Order(2)]
    [Category("FR-07"), Category("Data Verification")]
    [Description("TC-07: Submit overtime from 18:00 to 19:45. Expected: 105 minutes (1.75 hours).")]
    public async Task TC_07_OvertimeDuration_IsCalculatedToTheMinute()
    {
        await SubmitAndVerifySavedAsync(
            new DateTime(2026, 12, 22, 18, 0, 0), new DateTime(2026, 12, 22, 19, 45, 0),
            "Server maintenance support",
            expectedInterval: "18:00 – 19:45", expectedDuration: "1.75 hrs / 105 mins", expectedMinutes: 105);
    }

    [Test, Order(3)]
    [Category("FR-08"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-08: Submit overtime with an end time earlier than the start time. Expected: rejected; nothing saved.")]
    public async Task TC_08_OvertimeEndBeforeStart_IsRejected()
    {
        var day = new DateOnly(2026, 12, 23);
        var overtimePage = await OpenOvertimeFormAsync();

        // Step 2: Enter start 20:00, end 18:00 and a reason.
        await overtimePage.FillAsync(new DateTime(2026, 12, 23, 20, 0, 0), new DateTime(2026, 12, 23, 18, 0, 0), "Deadline work");

        // Step 3: Attempt to submit; message says the end must be later than the start.
        await overtimePage.SubmitAsync();
        await Expect(overtimePage.ValidationSummary).ToContainTextAsync(
            new Regex("end (time )?must be (after|later than) the start", RegexOptions.IgnoreCase));
        await Expect(overtimePage.SuccessNotice).ToHaveCountAsync(0);

        // Step 4: Open My Requests; no overtime request for 23 Dec 2026 exists.
        await overtimePage.Navigation.OpenOvertimeRequestsAsync();
        await Expect(overtimePage.RowsStartingOn(day)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Overtime, day), Is.Empty);
    }

    [Test, Order(4)]
    [Category("FR-09"), Category("Negative Testing")]
    [Description("TC-09: Submit overtime with a blank reason. Expected: required-field validation appears; nothing saved.")]
    public async Task TC_09_OvertimeWithBlankReason_IsRejected()
    {
        var day = new DateOnly(2026, 12, 24);
        var overtimePage = await OpenOvertimeFormAsync();

        // Step 2: Enter the interval and leave the reason blank.
        await overtimePage.FillAsync(new DateTime(2026, 12, 24, 18, 0, 0), new DateTime(2026, 12, 24, 20, 0, 0), "");
        await Expect(overtimePage.ReasonInput).ToHaveValueAsync("");

        // Step 3: Attempt to submit; required-field validation appears on the reason; submission blocked.
        var urlBefore = Page.Url;
        await overtimePage.TrySubmitBlockedByBrowserAsync();
        Assert.That(await overtimePage.GetReasonValidationMessageAsync(), Is.Not.Empty,
            "The reason field must show a required-field validation message.");
        await Expect(overtimePage.SuccessNotice).ToHaveCountAsync(0);
        Assert.That(Page.Url, Is.EqualTo(urlBefore), "The form must not be sent while the reason is blank.");

        // Step 4: Open My Requests; no overtime request for 24 Dec 2026 exists.
        await overtimePage.Navigation.OpenOvertimeRequestsAsync();
        await Expect(overtimePage.RowsStartingOn(day)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Overtime, day), Is.Empty);
    }

    [Test, Order(5)]
    [Category("FR-10"), Category("Boundary Value Analysis"), Category("Data Verification")]
    [Description("TC-10: Submit overtime from 22:00 to 02:00 of the next day. Expected: saved as Pending; 240 minutes (4 hours).")]
    public async Task TC_10_OvertimeCrossingMidnight_SavedWith240Minutes()
    {
        await SubmitAndVerifySavedAsync(
            new DateTime(2026, 12, 28, 22, 0, 0), new DateTime(2026, 12, 29, 2, 0, 0),
            "Overnight system migration",
            expectedInterval: "22:00 – Dec 29, 2026 02:00", expectedDuration: "4 hrs / 240 mins", expectedMinutes: 240);
    }
}
