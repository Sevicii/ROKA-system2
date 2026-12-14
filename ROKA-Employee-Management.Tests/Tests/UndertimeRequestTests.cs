using System.Globalization;
using System.Text.RegularExpressions;
using ROKA_Employee_Management.Tests.Infrastructure;
using ROKA_Employee_Management.Tests.Pages;

namespace ROKA_Employee_Management.Tests.Tests;

/// <summary>
/// Feature F-03 Undertime Request — test cases TC-17 to TC-25 of test plan TP-001 (Section 7.3 / 8).
/// For undertime, the start is the absence start and the end is the scheduled shift end.
/// </summary>
[TestFixture]
[Category("F-03")]
[Category("Undertime Request")]
public class UndertimeRequestTests : EmployeeTestBase
{
    private static int ThisYear => DateTime.Today.Year;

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
    [Category("FR-15"), Category("FR-16"), Category("Positive Testing"), Category("Data Verification")]
    [Description("TC-17: Submit valid undertime from 15:00 to 17:00. Expected: saved as Pending; 120 minutes (2 hours).")]
    public async Task TC_17_SubmitValidUndertime_SavedAsPendingWith120Minutes()
    {
        await SubmitAndVerifySavedAsync(
            TestDates.At(21, 15), TestDates.At(21, 17), "Medical appointment",
            expectedInterval: "15:00 – 17:00", expectedDuration: "2 hrs / 120 mins", expectedMinutes: 120);
    }

    [Test, Order(2)]
    [Category("FR-16"), Category("Data Verification")]
    [Description("TC-18: Submit undertime from 16:15 to 17:00. Expected: 45 minutes (0.75 hours).")]
    public async Task TC_18_UndertimeDuration_IsCalculatedToTheMinute()
    {
        await SubmitAndVerifySavedAsync(
            TestDates.At(22, 16, 15), TestDates.At(22, 17), "Family errand",
            expectedInterval: "16:15 – 17:00", expectedDuration: "0.75 hrs / 45 mins", expectedMinutes: 45);
    }

    [Test, Order(3)]
    [Category("FR-17"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-19: Submit undertime with an end time earlier than the start time. Expected: rejected; nothing saved.")]
    public async Task TC_19_UndertimeEndBeforeStart_IsRejected()
    {
        await VerifyRejectedAsync(TestDates.At(23, 17), TestDates.At(23, 15),
            "Personal errand", blockedByBrowser: false);
    }

    [Test, Order(4)]
    [Category("FR-18"), Category("Negative Testing")]
    [Description("TC-20: Submit undertime with a blank reason. Expected: required-field validation appears; nothing saved.")]
    public async Task TC_20_UndertimeWithBlankReason_IsRejected()
    {
        await VerifyRejectedAsync(TestDates.At(24, 15), TestDates.At(24, 17),
            "", blockedByBrowser: true);
    }

    [Test, Order(5)]
    [Category("FR-19"), Category("Business Rule Verification")]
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

        // Step 2: Open the undertime request form.
        var undertimePage = await dashboard.Navigation.OpenUndertimeRequestsAsync();

        // Step 3: Enter absence start, scheduled shift end and reason.
        await undertimePage.FillAsync(absenceStart, shiftEnd, "Bank transaction");

        // Step 4: Confirm and submit; success confirmation displayed.
        await undertimePage.SubmitAsync();
        await Expect(undertimePage.SuccessNotice).ToContainTextAsync("Undertime request");

        // Step 5: Open My Requests: listed as an Undertime request, Pending; no leave request for that day.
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
            Assert.That(await dashboard.GetRemainingDaysAsync(vacationLeave, ThisYear), Is.EqualTo(beforeThisYear));
            Assert.That(await dashboard.GetRemainingDaysAsync(vacationLeave, ThisYear + 1), Is.EqualTo(beforeNextYear));
            Assert.That(await TestDatabase.GetRemainingVacationLeaveAsync(ThisYear), Is.EqualTo(10));
            Assert.That(await TestDatabase.GetRemainingVacationLeaveAsync(ThisYear + 1), Is.EqualTo(10));
        }
    }

    [Test, Order(6)]
    [Category("FR-17"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-22: Submit undertime whose shift end equals its absence start (0 minutes). Expected: rejected; nothing saved.")]
    public async Task TC_22_UndertimeEndEqualToStart_IsRejected()
    {
        // Steps 1-4: enter 17:00 to 17:00, submit, check the message and that nothing was saved.
        await VerifyRejectedAsync(TestDates.At(26, 17), TestDates.At(26, 17),
            "Leaving at shift end", blockedByBrowser: false);
    }

    [Test, Order(7)]
    [Category("FR-20"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-23: Submit undertime whose absence started yesterday. Expected: the browser blocks it, the server refuses it; nothing saved.")]
    public async Task TC_23_UndertimeStartingInThePast_IsRejected()
    {
        var yesterday = TestDates.Yesterday;
        var undertimePage = await OpenUndertimeFormAsync();

        // Step 2: Enter absence start yesterday 15:00, shift end yesterday 17:00, and a reason.
        await undertimePage.FillAsync(TestDates.YesterdayAt(15), TestDates.YesterdayAt(17), "Left early yesterday");

        // Step 3: Attempt to submit; the browser refuses a start before now and nothing is sent.
        var urlBefore = Page.Url;
        await undertimePage.TrySubmitBlockedByBrowserAsync();
        Assert.That(await undertimePage.IsStartBeforeAllowedMinimumAsync(), Is.True,
            "The absence start box must refuse a date and time before now.");
        Assert.That(Page.Url, Is.EqualTo(urlBefore), "The form must not be sent with a past start.");

        // Step 4: Bypass the browser limit and submit again; the server refuses it.
        await undertimePage.RemoveBrowserDateLimitsAsync();
        await undertimePage.SubmitAsync();
        await Expect(undertimePage.ValidationSummary).ToContainTextAsync("The start time cannot be in the past.");
        await Expect(undertimePage.SuccessNotice).ToHaveCountAsync(0);

        // Step 5: Open My Requests; no undertime request for yesterday exists.
        await undertimePage.Navigation.OpenUndertimeRequestsAsync();
        await Expect(undertimePage.RowsStartingOn(yesterday)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetTimeRequestsAsync(RequestKind.Undertime, yesterday), Is.Empty);
    }

    [Test, Order(8)]
    [Category("FR-21"), Category("FR-16"), Category("Positive Testing"), Category("Data Verification")]
    [Description("TC-24: Edit one's own Pending undertime from 15:00-17:00 to 16:00-17:00. Expected: changes saved; duration recalculated to 60 minutes; still Pending.")]
    public async Task TC_24_EditPendingUndertime_RecalculatesDuration()
    {
        var day = TestDates.Day(27);
        var originalStart = TestDates.At(27, 15);
        var shiftEnd = TestDates.At(27, 17);
        var newStart = TestDates.At(27, 16);
        var dialogs = new RequestDialogs(Page);

        // Step 1-2: Submit undertime 15:00 to 17:00 (the Pending request to edit).
        var undertimePage = await OpenUndertimeFormAsync();
        await undertimePage.FillAsync(originalStart, shiftEnd, "Dental appointment");
        await undertimePage.SubmitAsync();
        await Expect(undertimePage.SuccessNotice).ToContainTextAsync("submitted");
        var row = undertimePage.Row(undertimePage.RowsFor(originalStart, shiftEnd));
        await Expect(row.AllowanceOrDuration).ToHaveTextAsync("2 hrs / 120 mins");
        var requestId = await row.GetRequestIdAsync();

        // Step 3: Click Edit; the popup shows the current values.
        await dialogs.OpenEditAsync(row);
        await Expect(dialogs.EditStartAt).ToHaveValueAsync(originalStart.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture));
        await Expect(dialogs.EditEndAt).ToHaveValueAsync(shiftEnd.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture));

        // Step 4: Change the absence start to 16:00 and the reason, then save; the page confirms the update.
        await dialogs.SaveTimeRequestChangesAsync(newStart, shiftEnd, "Dental appointment (moved to 16:00)");
        await Expect(dialogs.Toast).ToContainTextAsync($"Request {requestId} updated.");

        // Step 5: The same request now shows 16:00 – 17:00, 1 hr / 60 mins, the new reason, still Pending.
        await Expect(undertimePage.RowsFor(originalStart, shiftEnd)).ToHaveCountAsync(0);
        var edited = undertimePage.Row(undertimePage.RowsFor(newStart, shiftEnd));
        await Expect(edited.Locator).ToHaveCountAsync(1);
        Assert.That(await edited.GetRequestIdAsync(), Is.EqualTo(requestId), "The edit must change the same request, not add one.");
        await Expect(edited.DatesOrInterval).ToHaveTextAsync("16:00 – 17:00");
        await Expect(edited.AllowanceOrDuration).ToHaveTextAsync("1 hrs / 60 mins");
        await Expect(edited.Reason).ToHaveTextAsync("Dental appointment (moved to 16:00)");
        await Expect(edited.Status).ToHaveTextAsync("Pending");

        var stored = (await TestDatabase.GetTimeRequestsAsync(RequestKind.Undertime, day)).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.StartAt, Is.EqualTo(newStart));
            Assert.That(stored.EndAt, Is.EqualTo(shiftEnd));
            Assert.That(stored.Minutes, Is.EqualTo(60));
            Assert.That(stored.Reason, Is.EqualTo("Dental appointment (moved to 16:00)"));
            Assert.That(stored.Status, Is.EqualTo("Pending"));
        }
    }

    [Test, Order(9)]
    [Category("FR-22"), Category("Negative Testing"), Category("Business Rule Verification")]
    [Description("TC-25: Try to edit or delete an undertime request that the manager already approved. Expected: Edit and Delete are disabled and the server refuses the delete; the request stays Approved.")]
    public async Task TC_25_ApprovedUndertime_CannotBeEditedOrDeleted()
    {
        var day = TestDates.Day(28);
        var absenceStart = TestDates.At(28, 15);
        var shiftEnd = TestDates.At(28, 17);
        var dialogs = new RequestDialogs(Page);

        // Precondition: E-001 has an undertime request on this day that manager E-000 approved.
        var undertimePage = await OpenUndertimeFormAsync();
        await undertimePage.FillAsync(absenceStart, shiftEnd, "Government office appointment");
        await undertimePage.SubmitAsync();
        await Expect(undertimePage.SuccessNotice).ToContainTextAsync("submitted");
        Assert.That(await TestDatabase.ApproveTimeRequestAsync(RequestKind.Undertime, day), Is.EqualTo(1),
            "Precondition: the manager's approval must be recorded.");

        // Step 1: Open My Requests > Undertime; the request is listed as Approved.
        undertimePage = await undertimePage.Navigation.OpenUndertimeRequestsAsync();
        var row = undertimePage.Row(undertimePage.RowsFor(absenceStart, shiftEnd));
        await Expect(row.Locator).ToHaveCountAsync(1);
        await Expect(row.Status).ToHaveTextAsync("Approved");
        var requestId = await row.GetRequestIdAsync();

        // Step 2: The Edit and Delete buttons are disabled (View is still available).
        await Expect(row.EditButton).ToBeDisabledAsync();
        await Expect(row.DeleteButton).ToBeDisabledAsync();
        await Expect(row.ViewButton).ToBeEnabledAsync();

        // Step 3: Send the delete to the server anyway; it is refused because the request was already reviewed.
        var (status, message) = await dialogs.SendDeleteDirectlyAsync(requestId);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(409), "The server must refuse to delete a reviewed request.");
            Assert.That(message, Does.Contain("already been reviewed"));
        }

        // Step 4: The request is still stored and still Approved, with the same times.
        var stored = (await TestDatabase.GetTimeRequestsAsync(RequestKind.Undertime, day)).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.Status, Is.EqualTo("Approved"));
            Assert.That(stored.StartAt, Is.EqualTo(absenceStart));
            Assert.That(stored.EndAt, Is.EqualTo(shiftEnd));
        }
    }
}
