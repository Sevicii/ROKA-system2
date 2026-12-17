using System.Text.RegularExpressions;
using ROKA_Employee_Management.Tests.Infrastructure;
using ROKA_Employee_Management.Tests.Pages;

namespace ROKA_Employee_Management.Tests.Tests;

/// <summary>
/// Feature F-03 Undertime Request — test cases TC-18 to TC-25 of test plan TP-001 (Section 7.3 / 8).
/// For undertime, the start is the absence start and the end is the scheduled shift end.
/// Requests are filed, edited and deleted on My Requests (popups, type Undertime).
/// </summary>
[TestFixture]
[Category("F-03")]
[Category("Undertime Request")]
public class UndertimeRequestTests : EmployeeTestBase
{
    private const string Undertime = "Undertime";

    private static int ThisYear => DateTime.Today.Year;

    private static readonly Regex EndNotAfterStart =
        new("end (time )?must be (after|later than) the start", RegexOptions.IgnoreCase);

    private async Task<MyRequestsPage> OpenMyRequestsAsync() =>
        await new SideNavigation(Page).OpenMyRequestsAsync();

    /// <summary>The server's own answer to an undertime request that skips the page's checks.</summary>
    private static Task<(int Status, string Message)> PostUndertimeAsync(MyRequestsPage myRequests, DateTime absenceStart, DateTime shiftEnd, string reason) =>
        myRequests.PostNewRequestAsync(new Dictionary<string, string>
        {
            ["type"] = Undertime,
            ["start"] = MyRequestsPage.Iso(absenceStart),
            ["end"] = MyRequestsPage.Iso(shiftEnd),
            ["reason"] = reason
        });

    private async Task SubmitAndVerifySavedAsync(DateTime absenceStart, DateTime shiftEnd, string reason,
        string expectedEstimate, int expectedMinutes)
    {
        // Open the undertime request form (My Requests > New request > Undertime).
        var myRequests = await OpenMyRequestsAsync();

        // Enter absence start, scheduled shift end and the reason; accepted, the popup works out the duration.
        await myRequests.FillTimeAsync(Undertime, absenceStart, shiftEnd, reason);
        await Expect(myRequests.Estimate).ToHaveTextAsync(expectedEstimate);

        // Confirm the interval and submit; a success confirmation is displayed.
        await myRequests.SubmitAsync();
        await Expect(myRequests.FormError).ToBeHiddenAsync();
        await Expect(myRequests.Toast).ToContainTextAsync("Undertime request");
        await Expect(myRequests.Toast).ToContainTextAsync("submitted");

        // My Requests: listed with the entered interval and status Pending.
        var rows = myRequests.RowsFor(absenceStart, shiftEnd);
        await Expect(rows).ToHaveCountAsync(1);
        var row = myRequests.Row(rows);
        await Expect(row.Status).ToHaveTextAsync("Pending");
        await Expect(row.Type).ToContainTextAsync(Undertime);

        // Check the calculated duration.
        await Expect(row.DateAndDuration).ToHaveTextAsync(MyRequestsPage.TimeText(absenceStart, shiftEnd));

        var stored = (await TestDatabase.GetTimeRequestsAsync(RequestKind.Undertime, DateOnly.FromDateTime(absenceStart))).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.StartAt, Is.EqualTo(absenceStart));
            Assert.That(stored.EndAt, Is.EqualTo(shiftEnd));
            Assert.That(stored.Minutes, Is.EqualTo(expectedMinutes));
            Assert.That(stored.Status, Is.EqualTo("Pending"));
        }
    }

    /// <summary>Steps 2–4 of the rejected cases: enter, try to submit, check the message and that nothing was saved.</summary>
    private async Task VerifyRejectedAsync(DateTime absenceStart, DateTime shiftEnd, string reason, bool blankReason)
    {
        var day = DateOnly.FromDateTime(absenceStart);
        var myRequests = await OpenMyRequestsAsync();

        // Step 2: Enter the values.
        await myRequests.FillTimeAsync(Undertime, absenceStart, shiftEnd, reason);

        // Step 3: Attempt to submit; submission is blocked with a validation message.
        var urlBefore = Page.Url;
        await myRequests.SubmitAsync();
        if (blankReason)
        {
            await Expect(myRequests.FormError).ToHaveTextAsync("Enter a reason.");
            await Expect(myRequests.ReasonInput).ToHaveAttributeAsync("aria-invalid", "true");
        }
        else
        {
            await Expect(myRequests.FormError).ToContainTextAsync(EndNotAfterStart);

            // The server refuses it too (not only the page).
            var (status, message) = await PostUndertimeAsync(myRequests, absenceStart, shiftEnd, reason);
            Assert.That(status, Is.EqualTo(400));
            Assert.That(message, Does.Match(EndNotAfterStart));
        }
        await Expect(myRequests.Toast).ToBeHiddenAsync();
        Assert.That(Page.Url, Is.EqualTo(urlBefore), "The popup must stay open and the page must not reload.");

        // Step 4: Open My Requests; no undertime request exists for that day.
        myRequests = await OpenMyRequestsAsync();
        await Expect(myRequests.RowsStartingOn(day)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Undertime, day), Is.Empty);
    }

    [Test, Order(1)]
    [Category("FR-16"), Category("FR-17"), Category("Positive Testing"), Category("Data Verification")]
    [Description("TC-18: Submit valid undertime from 15:00 to 17:00. Expected: saved as Pending; 120 minutes (2 hours).")]
    public async Task TC_18_SubmitValidUndertime_SavedAsPendingWith120Minutes()
    {
        await SubmitAndVerifySavedAsync(
            TestDates.At(21, 15), TestDates.At(21, 17), "Medical appointment",
            expectedEstimate: "Duration: 2 hrs (120 mins)", expectedMinutes: 120);
    }

    [Test, Order(2)]
    [Category("FR-18"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-19: Submit undertime with an end time earlier than the start time. Expected: rejected; nothing saved.")]
    public async Task TC_19_UndertimeEndBeforeStart_IsRejected()
    {
        await VerifyRejectedAsync(TestDates.At(23, 17), TestDates.At(23, 15),
            "Personal errand", blankReason: false);
    }

    [Test, Order(3)]
    [Category("FR-19"), Category("Negative Testing")]
    [Description("TC-20: Submit undertime with a blank reason. Expected: required-field validation appears; nothing saved.")]
    public async Task TC_20_UndertimeWithBlankReason_IsRejected()
    {
        await VerifyRejectedAsync(TestDates.At(24, 15), TestDates.At(24, 17),
            "", blankReason: true);
    }

    [Test, Order(4)]
    [Category("FR-20"), Category("Business Rule Verification")]
    [Description("TC-21: Submit undertime and compare leave balances before and after. Expected: saved as Undertime; leave credits unchanged.")]
    public async Task TC_21_Undertime_DoesNotDeductLeaveCredits()
    {
        var day = TestDates.Day(25);
        var absenceStart = TestDates.At(25, 15);
        var shiftEnd = TestDates.At(25, 17);
        const string vacationLeave = TestSettings.LeaveType;

        // Step 1: Open the dashboard and note the Vacation Leave balances: 10 (this year) and 10 (next year).
        var dashboard = await new SideNavigation(Page).OpenDashboardAsync();
        await dashboard.WaitUntilShownAsync();
        var beforeThisYear = await dashboard.GetRemainingDaysAsync(vacationLeave, ThisYear);
        var beforeNextYear = await dashboard.GetRemainingDaysAsync(vacationLeave, ThisYear + 1);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(beforeThisYear, Is.EqualTo(10));
            Assert.That(beforeNextYear, Is.EqualTo(10));
        }

        // Steps 2–3: Open My Requests > New request > Undertime; enter absence start, shift end and reason.
        var myRequests = await dashboard.Navigation.OpenMyRequestsAsync();
        await myRequests.FillTimeAsync(Undertime, absenceStart, shiftEnd, "Bank transaction");

        // Step 4: Confirm and submit; success confirmation displayed.
        await myRequests.SubmitAsync();
        await Expect(myRequests.Toast).ToContainTextAsync("Undertime request");

        // Step 5: Request History lists it as an Undertime request, Pending; no leave request for that day.
        var history = await myRequests.Navigation.OpenRequestHistoryAsync();
        var undertimeRows = history.RowsOfTypeStartingOn(Undertime, day);
        await Expect(undertimeRows).ToHaveCountAsync(1);
        await Expect(undertimeRows.Locator(".dash-status")).ToHaveTextAsync("Pending");
        await Expect(history.RowsOfTypeStartingOn("Leave", day)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetLeaveRequestsAsync(day, day), Is.Empty, "Undertime must not create a leave request.");

        // Step 6: Back on the dashboard, the balances are unchanged.
        dashboard = await history.Navigation.OpenDashboardAsync();
        await dashboard.WaitUntilShownAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await dashboard.GetRemainingDaysAsync(vacationLeave, ThisYear), Is.EqualTo(beforeThisYear));
            Assert.That(await dashboard.GetRemainingDaysAsync(vacationLeave, ThisYear + 1), Is.EqualTo(beforeNextYear));
            Assert.That(await TestDatabase.GetRemainingVacationLeaveAsync(ThisYear), Is.EqualTo(10));
            Assert.That(await TestDatabase.GetRemainingVacationLeaveAsync(ThisYear + 1), Is.EqualTo(10));
        }
    }

    [Test, Order(5)]
    [Category("FR-18"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-22: Submit undertime whose shift end equals its absence start (0 minutes). Expected: rejected; nothing saved.")]
    public async Task TC_22_UndertimeEndEqualToStart_IsRejected()
    {
        // Steps 1–4: enter 17:00 to 17:00, submit, check the message and that nothing was saved.
        await VerifyRejectedAsync(TestDates.At(26, 17), TestDates.At(26, 17),
            "Leaving at shift end", blankReason: false);
    }

    [Test, Order(6)]
    [Category("FR-21"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-23: Submit undertime whose absence started yesterday. Expected: the page blocks it, the server refuses it; nothing saved.")]
    public async Task TC_23_UndertimeStartingInThePast_IsRejected()
    {
        var yesterday = TestDates.Yesterday;
        var myRequests = await OpenMyRequestsAsync();

        // Step 2: Enter absence start yesterday 15:00, shift end yesterday 17:00, and a reason.
        await myRequests.FillTimeAsync(Undertime, TestDates.YesterdayAt(15), TestDates.YesterdayAt(17), "Left early yesterday");

        // Step 3: Attempt to submit; the start box refuses a time before now and the popup blocks the request.
        var urlBefore = Page.Url;
        Assert.That(await myRequests.IsStartBeforeAllowedMinimumAsync(), Is.True,
            "The absence start box must refuse a date and time before now.");
        await myRequests.SubmitAsync();
        await Expect(myRequests.FormError).ToHaveTextAsync("The start time cannot be in the past.");
        await Expect(myRequests.Toast).ToBeHiddenAsync();
        Assert.That(Page.Url, Is.EqualTo(urlBefore), "The request must not be sent with a past start.");

        // Step 4: Send it to the server anyway; the server refuses it.
        var (status, message) = await PostUndertimeAsync(myRequests, TestDates.YesterdayAt(15), TestDates.YesterdayAt(17), "Left early yesterday");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(message, Is.EqualTo("The start time cannot be in the past."));
        }

        // Step 5: Open My Requests; no undertime request for yesterday exists.
        myRequests = await OpenMyRequestsAsync();
        await Expect(myRequests.RowsStartingOn(yesterday)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Undertime, yesterday), Is.Empty);
    }

    [Test, Order(7)]
    [Category("FR-22"), Category("FR-17"), Category("Positive Testing"), Category("Data Verification")]
    [Description("TC-24: Edit one's own Pending undertime from 15:00-17:00 to 16:00-17:00. Expected: changes saved; duration recalculated to 60 minutes; still Pending.")]
    public async Task TC_24_EditPendingUndertime_RecalculatesDuration()
    {
        var day = TestDates.Day(27);
        var originalStart = TestDates.At(27, 15);
        var shiftEnd = TestDates.At(27, 17);
        var newStart = TestDates.At(27, 16);
        const string newReason = "Dental appointment (moved to 16:00)";

        // Steps 1–2: Submit undertime 15:00 to 17:00 (the Pending request to edit).
        var myRequests = await OpenMyRequestsAsync();
        await myRequests.FillTimeAsync(Undertime, originalStart, shiftEnd, "Dental appointment");
        await myRequests.SubmitAsync();
        await Expect(myRequests.Toast).ToContainTextAsync("submitted");
        var row = myRequests.Row(myRequests.RowsFor(originalStart, shiftEnd));
        await Expect(row.DateAndDuration).ToHaveTextAsync(MyRequestsPage.TimeText(originalStart, shiftEnd));
        var requestId = await row.GetRequestIdAsync();

        // Step 3: Click Edit; the popup shows the current values.
        await myRequests.OpenEditAsync(row);
        await Expect(myRequests.StartInput).ToHaveValueAsync(MyRequestsPage.Iso(originalStart));
        await Expect(myRequests.EndInput).ToHaveValueAsync(MyRequestsPage.Iso(shiftEnd));

        // Step 4: Change the absence start to 16:00 and the reason, then save; the page confirms the update.
        await myRequests.StartInput.FillAsync(MyRequestsPage.Iso(newStart));
        await myRequests.EnterReasonAsync(newReason);
        await Expect(myRequests.Estimate).ToHaveTextAsync("Duration: 1 hrs (60 mins)");
        await myRequests.SubmitAsync();
        await Expect(myRequests.Toast).ToContainTextAsync($"Request {requestId} updated.");

        // Step 5: The same request now shows 16:00 – 17:00 · 1 hrs (60 mins), the new reason, still Pending.
        await Expect(myRequests.RowsFor(originalStart, shiftEnd)).ToHaveCountAsync(0);
        var edited = myRequests.Row(myRequests.RowsFor(newStart, shiftEnd));
        await Expect(edited.Locator).ToHaveCountAsync(1);
        Assert.That(await edited.GetRequestIdAsync(), Is.EqualTo(requestId), "The edit must change the same request, not add one.");
        await Expect(edited.DateAndDuration).ToHaveTextAsync(MyRequestsPage.TimeText(newStart, shiftEnd));
        await Expect(edited.DateAndDuration).ToContainTextAsync("16:00 – ");
        await Expect(edited.DateAndDuration).ToContainTextAsync("· 1 hrs (60 mins)");
        await Expect(edited.Reason).ToHaveTextAsync(newReason);
        await Expect(edited.Status).ToHaveTextAsync("Pending");

        var stored = (await TestDatabase.GetTimeRequestsAsync(RequestKind.Undertime, day)).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.StartAt, Is.EqualTo(newStart));
            Assert.That(stored.EndAt, Is.EqualTo(shiftEnd));
            Assert.That(stored.Minutes, Is.EqualTo(60));
            Assert.That(stored.Reason, Is.EqualTo(newReason));
            Assert.That(stored.Status, Is.EqualTo("Pending"));
        }
    }

    [Test, Order(8)]
    [Category("FR-23"), Category("Negative Testing"), Category("Business Rule Verification")]
    [Description("TC-25: Try to edit or delete an undertime request that the manager already approved. Expected: Edit and Delete are not offered and the server refuses the delete and the edit; the request stays Approved.")]
    public async Task TC_25_ApprovedUndertime_CannotBeEditedOrDeleted()
    {
        var day = TestDates.Day(28);
        var absenceStart = TestDates.At(28, 15);
        var shiftEnd = TestDates.At(28, 17);

        // Precondition: E-001 has an undertime request on this day that manager E-000 approved.
        var myRequests = await OpenMyRequestsAsync();
        await myRequests.FillTimeAsync(Undertime, absenceStart, shiftEnd, "Government office appointment");
        await myRequests.SubmitAsync();
        await Expect(myRequests.Toast).ToContainTextAsync("submitted");
        Assert.That(await TestDatabase.ApproveTimeRequestAsync(RequestKind.Undertime, day), Is.EqualTo(1),
            "Precondition: the manager's approval must be recorded.");

        // Step 1: Open My Requests > Approved; the request is listed as Approved.
        myRequests = await OpenMyRequestsAsync();
        await myRequests.ShowStatusAsync("approved");
        var row = myRequests.Row(myRequests.RowsFor(absenceStart, shiftEnd));
        await Expect(row.Locator).ToHaveCountAsync(1);
        await Expect(row.Locator).ToBeVisibleAsync();
        await Expect(row.Status).ToHaveTextAsync("Approved");
        var requestId = await row.GetRequestIdAsync();

        // Step 2: Edit and Delete are not offered on a decided request (View is still available).
        await Expect(row.EditButton).ToHaveCountAsync(0);
        await Expect(row.DeleteButton).ToHaveCountAsync(0);
        await Expect(row.ViewButton).ToBeEnabledAsync();

        // Step 3: Send the delete to the server anyway; it is refused because the request was already reviewed.
        var (status, message) = await myRequests.PostDeleteAsync(requestId);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(409), "The server must refuse to delete a reviewed request.");
            Assert.That(message, Does.Contain("already been reviewed"));
        }

        // Step 4: Send an edit for the request straight to the server; it is refused the same way.
        var (editStatus, editMessage) = await myRequests.PostUpdateAsync(new Dictionary<string, string>
        {
            ["requestId"] = requestId,
            ["start"] = MyRequestsPage.Iso(absenceStart.AddHours(1)),
            ["end"] = MyRequestsPage.Iso(shiftEnd),
            ["reason"] = "Changed after approval"
        });
        using (Assert.EnterMultipleScope())
        {
            Assert.That(editStatus, Is.EqualTo(409), "The server must refuse to edit a reviewed request.");
            Assert.That(editMessage, Does.Contain("already been reviewed"));
        }

        // Step 5: The request is still stored and still Approved, with the same times.
        var stored = (await TestDatabase.GetTimeRequestsAsync(RequestKind.Undertime, day)).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.Status, Is.EqualTo("Approved"));
            Assert.That(stored.StartAt, Is.EqualTo(absenceStart));
            Assert.That(stored.EndAt, Is.EqualTo(shiftEnd));
        }
    }
}
