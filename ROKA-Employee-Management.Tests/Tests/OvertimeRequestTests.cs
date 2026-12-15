using System.Text.RegularExpressions;
using ROKA_Employee_Management.Tests.Infrastructure;
using ROKA_Employee_Management.Tests.Pages;

namespace ROKA_Employee_Management.Tests.Tests;

/// <summary>
/// Feature F-02 Overtime Request — test cases TC-09 to TC-16 of test plan TP-001 (Section 7.2 / 8).
/// Requests are filed on My Requests (New Request popup, type Overtime).
/// </summary>
[TestFixture]
[Category("F-02")]
[Category("Overtime Request")]
public class OvertimeRequestTests : EmployeeTestBase
{
    private const string Overtime = "Overtime";

    private static readonly Regex EndNotAfterStart =
        new("end (time )?must be (after|later than) the start", RegexOptions.IgnoreCase);

    private async Task<MyRequestsPage> OpenMyRequestsAsync() =>
        await new SideNavigation(Page).OpenMyRequestsAsync();

    /// <summary>The server's own answer to an overtime request that skips the page's checks.</summary>
    private static Task<(int Status, string Message)> PostOvertimeAsync(MyRequestsPage myRequests, DateTime start, DateTime end, string reason) =>
        myRequests.PostNewRequestAsync(new Dictionary<string, string>
        {
            ["type"] = Overtime,
            ["start"] = MyRequestsPage.Iso(start),
            ["end"] = MyRequestsPage.Iso(end),
            ["reason"] = reason
        });

    /// <summary>Steps 1–5 shared by the valid-overtime cases: enter, submit, find the Pending row, check the duration.</summary>
    private async Task SubmitAndVerifySavedAsync(DateTime start, DateTime end, string reason,
        string expectedEstimate, int expectedMinutes)
    {
        // Step 1: Open the overtime request form (My Requests > New request > Overtime).
        var myRequests = await OpenMyRequestsAsync();

        // Step 2: Enter start, end and reason; values accepted, the popup works out the duration.
        await myRequests.FillTimeAsync(Overtime, start, end, reason);
        await Expect(myRequests.Estimate).ToHaveTextAsync(expectedEstimate);

        // Step 3: Confirm the interval and submit; a success confirmation is displayed.
        await myRequests.SubmitAsync();
        await Expect(myRequests.FormError).ToBeHiddenAsync();
        await Expect(myRequests.Toast).ToContainTextAsync("Overtime request");
        await Expect(myRequests.Toast).ToContainTextAsync("submitted");

        // Step 4: The request is listed with the entered interval and status Pending.
        var rows = myRequests.RowsFor(start, end);
        await Expect(rows).ToHaveCountAsync(1);
        var row = myRequests.Row(rows);
        await Expect(row.Status).ToHaveTextAsync("Pending");
        await Expect(row.Type).ToContainTextAsync(Overtime);

        // Step 5: Check the calculated duration (shown in hours; stored in minutes).
        await Expect(row.DateAndDuration).ToHaveTextAsync(MyRequestsPage.TimeText(start, end));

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

    /// <summary>Opens My Requests again and checks that no overtime request starts on that day.</summary>
    private async Task VerifyNothingSavedAsync(DateOnly day)
    {
        var myRequests = await OpenMyRequestsAsync();
        await Expect(myRequests.RowsStartingOn(day)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Overtime, day), Is.Empty);
    }

    [Test, Order(1)]
    [Category("FR-08"), Category("FR-09"), Category("Positive Testing"), Category("Data Verification")]
    [Description("TC-09: Submit valid overtime from 18:00 to 20:00. Expected: saved as Pending; 120 minutes (2 hours).")]
    public async Task TC_09_SubmitValidOvertime_SavedAsPendingWith120Minutes()
    {
        await SubmitAndVerifySavedAsync(
            TestDates.At(7, 18), TestDates.At(7, 20),
            "Month-end report preparation",
            expectedEstimate: "Duration: 2 hrs (120 mins)", expectedMinutes: 120);
    }

    [Test, Order(2)]
    [Category("FR-09"), Category("Data Verification")]
    [Description("TC-10: Submit overtime from 18:00 to 19:45. Expected: 105 minutes (1.75 hours).")]
    public async Task TC_10_OvertimeDuration_IsCalculatedToTheMinute()
    {
        await SubmitAndVerifySavedAsync(
            TestDates.At(8, 18), TestDates.At(8, 19, 45),
            "Server maintenance support",
            expectedEstimate: "Duration: 1.8 hrs (105 mins)", expectedMinutes: 105);
    }

    [Test, Order(3)]
    [Category("FR-10"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-11: Submit overtime with an end time earlier than the start time. Expected: rejected; nothing saved.")]
    public async Task TC_11_OvertimeEndBeforeStart_IsRejected()
    {
        var day = TestDates.Day(9);
        var myRequests = await OpenMyRequestsAsync();

        // Step 2: Enter start 20:00, end 18:00 and a reason.
        await myRequests.FillTimeAsync(Overtime, TestDates.At(9, 20), TestDates.At(9, 18), "Deadline work");

        // Step 3: Attempt to submit; message says the end must be later than the start.
        await myRequests.SubmitAsync();
        await Expect(myRequests.FormError).ToContainTextAsync(EndNotAfterStart);
        await Expect(myRequests.Toast).ToBeHiddenAsync();

        // The server refuses it too (not only the page).
        var (status, message) = await PostOvertimeAsync(myRequests, TestDates.At(9, 20), TestDates.At(9, 18), "Deadline work");
        Assert.That(status, Is.EqualTo(400));
        Assert.That(message, Does.Match(EndNotAfterStart));

        // Step 4: Open My Requests; no overtime request for that day exists.
        await VerifyNothingSavedAsync(day);
    }

    [Test, Order(4)]
    [Category("FR-11"), Category("Negative Testing")]
    [Description("TC-12: Submit overtime with a blank reason. Expected: required-field validation appears; nothing saved.")]
    public async Task TC_12_OvertimeWithBlankReason_IsRejected()
    {
        var day = TestDates.Day(10);
        var myRequests = await OpenMyRequestsAsync();

        // Step 2: Enter the interval and leave the reason blank.
        await myRequests.FillTimeAsync(Overtime, TestDates.At(10, 18), TestDates.At(10, 20), "");
        await Expect(myRequests.ReasonInput).ToHaveValueAsync("");

        // Step 3: Attempt to submit; the reason is marked as required and nothing is sent.
        var urlBefore = Page.Url;
        await myRequests.SubmitAsync();
        await Expect(myRequests.FormError).ToHaveTextAsync("Enter a reason.");
        await Expect(myRequests.ReasonInput).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(myRequests.Toast).ToBeHiddenAsync();
        Assert.That(Page.Url, Is.EqualTo(urlBefore), "The request must not be sent while the reason is blank.");

        // Step 4: Open My Requests; no overtime request for that day exists.
        await VerifyNothingSavedAsync(day);
    }

    [Test, Order(5)]
    [Category("FR-12"), Category("Boundary Value Analysis"), Category("Data Verification")]
    [Description("TC-13: Submit overtime from 22:00 to 02:00 of the next day. Expected: saved as Pending; 240 minutes (4 hours).")]
    public async Task TC_13_OvertimeCrossingMidnight_SavedWith240Minutes()
    {
        await SubmitAndVerifySavedAsync(
            TestDates.At(11, 22), TestDates.At(12, 2),
            "Overnight system migration",
            expectedEstimate: "Duration: 4 hrs (240 mins)", expectedMinutes: 240);
    }

    [Test, Order(6)]
    [Category("FR-10"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-14: Submit overtime whose end equals its start (0 minutes). Expected: rejected; nothing saved.")]
    public async Task TC_14_OvertimeEndEqualToStart_IsRejected()
    {
        var day = TestDates.Day(15);
        var myRequests = await OpenMyRequestsAsync();

        // Step 2: Enter start 18:00 and end 18:00 on the same day, and a reason; no duration can be calculated.
        await myRequests.FillTimeAsync(Overtime, TestDates.At(15, 18), TestDates.At(15, 18), "Quick hand-over");
        await Expect(myRequests.Estimate).ToHaveTextAsync("Duration: —");

        // Step 3: Attempt to submit; message says the end must be later than the start.
        await myRequests.SubmitAsync();
        await Expect(myRequests.FormError).ToHaveTextAsync("The end time must be after the start time.");
        await Expect(myRequests.Toast).ToBeHiddenAsync();

        // Step 4: Open My Requests; no overtime request for that day exists.
        await VerifyNothingSavedAsync(day);
    }

    [Test, Order(7)]
    [Category("FR-13"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-15: Submit overtime that started yesterday. Expected: the page blocks it, the server refuses it; nothing saved.")]
    public async Task TC_15_OvertimeStartingInThePast_IsRejected()
    {
        var yesterday = TestDates.Yesterday;
        var myRequests = await OpenMyRequestsAsync();

        // Step 2: Enter yesterday 18:00 to 20:00 and a reason.
        await myRequests.FillTimeAsync(Overtime, TestDates.YesterdayAt(18), TestDates.YesterdayAt(20), "Late encoding of past overtime");

        // Step 3: Attempt to submit; the start box refuses a time before now and the popup blocks the request.
        var urlBefore = Page.Url;
        Assert.That(await myRequests.IsStartBeforeAllowedMinimumAsync(), Is.True,
            "The start box must refuse a date and time before now.");
        await myRequests.SubmitAsync();
        await Expect(myRequests.FormError).ToHaveTextAsync("The start time cannot be in the past.");
        await Expect(myRequests.Toast).ToBeHiddenAsync();
        Assert.That(Page.Url, Is.EqualTo(urlBefore), "The request must not be sent with a past start.");

        // Step 4: Send it to the server anyway; the server refuses it with its own message.
        var (status, message) = await PostOvertimeAsync(myRequests, TestDates.YesterdayAt(18), TestDates.YesterdayAt(20), "Late encoding of past overtime");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(message, Is.EqualTo("The start time cannot be in the past."));
        }

        // Step 5: Open My Requests; no overtime request for yesterday exists.
        await VerifyNothingSavedAsync(yesterday);
    }

    [Test, Order(8)]
    [Category("FR-14"), Category("Positive Testing"), Category("Data Verification")]
    [Description("TC-16: Delete one's own Pending overtime request. Expected: request is removed from the list and from the records.")]
    public async Task TC_16_DeletePendingOvertimeRequest_RemovesIt()
    {
        var day = TestDates.Day(16);
        var start = TestDates.At(16, 18);
        var end = TestDates.At(16, 21);

        // Steps 1–2: Open My Requests and submit overtime 18:00 to 21:00 (the Pending request to delete).
        var myRequests = await OpenMyRequestsAsync();
        await myRequests.FillTimeAsync(Overtime, start, end, "Inventory count");
        await myRequests.SubmitAsync();
        await Expect(myRequests.Toast).ToContainTextAsync("submitted");
        var row = myRequests.Row(myRequests.RowsFor(start, end));
        await Expect(row.Locator).ToHaveCountAsync(1);
        await Expect(row.Status).ToHaveTextAsync("Pending");
        var requestId = await row.GetRequestIdAsync();
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Overtime, day), Has.Count.EqualTo(1));

        // Step 3: Click Delete on the row; a confirmation naming the request is shown.
        await myRequests.OpenDeleteAsync(row);
        await Expect(myRequests.DeleteId).ToContainTextAsync(requestId);

        // Step 4: Confirm; the page reloads and says the request was deleted.
        await myRequests.ConfirmDeleteAsync();
        await Expect(myRequests.Toast).ToContainTextAsync($"Request {requestId} deleted.");

        // Step 5: The request is no longer listed and no longer stored.
        await Expect(myRequests.RowsFor(start, end)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Overtime, day), Is.Empty,
            "The deleted overtime request must be removed from the records.");
    }
}
