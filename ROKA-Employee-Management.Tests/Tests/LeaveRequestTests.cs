using System.Text.RegularExpressions;
using ROKA_Employee_Management.Tests.Infrastructure;
using ROKA_Employee_Management.Tests.Pages;

namespace ROKA_Employee_Management.Tests.Tests;

/// <summary>
/// Feature F-01 Leave Request — test cases TC-01 to TC-09 of test plan TP-001 (Section 7.1 / 8).
/// Each test follows the numbered procedure of its test case. Requests are filed on My Requests
/// (New Request popup); the stored records are checked in the database.
/// </summary>
[TestFixture]
[Category("F-01")]
[Category("Leave Request")]
public class LeaveRequestTests : EmployeeTestBase
{
    private const string VacationLeave = TestSettings.LeaveType;

    private async Task<MyRequestsPage> OpenMyRequestsAsync() =>
        await new SideNavigation(Page).OpenMyRequestsAsync();

    /// <summary>The server's own answer to a leave request that skips the page's checks.</summary>
    private static async Task<(int Status, string Message)> PostLeaveAsync(MyRequestsPage myRequests, DateOnly start, DateOnly end, string reason) =>
        await myRequests.PostNewRequestAsync(new Dictionary<string, string>
        {
            ["type"] = "Leave",
            ["leaveTypeId"] = await myRequests.LeaveTypeIdAsync(VacationLeave),
            ["start"] = MyRequestsPage.Iso(start),
            ["end"] = MyRequestsPage.Iso(end),
            ["reason"] = reason
        });

    [Test, Order(1)]
    [Category("FR-01"), Category("Positive Testing"), Category("Business Rule Verification")]
    [Description("TC-01: Submit a valid two-day leave request. Expected: saved as Pending; leave credits are not deducted.")]
    public async Task TC_01_SubmitValidLeaveRequest_SavedAsPendingWithoutDeductingCredits()
    {
        var start = TestDates.Day(1);
        var end = TestDates.Day(2);

        // Precondition: the dashboard shows 10 Vacation Leave days remaining.
        var dashboard = await new SideNavigation(Page).OpenDashboardAsync();
        Assert.That(await dashboard.GetRemainingDaysAsync(VacationLeave, start.Year), Is.EqualTo(10));

        // Step 1: Open the leave request form (My Requests > New request > Leave).
        var myRequests = await dashboard.Navigation.OpenMyRequestsAsync();

        // Steps 2–3: Select Vacation Leave, enter dates and reason; the popup works out 2 days.
        await myRequests.FillLeaveAsync(VacationLeave, start, end, "Family event");
        await Expect(myRequests.Estimate).ToHaveTextAsync("Duration: 2 days");
        await Expect(myRequests.FormError).ToBeHiddenAsync();

        // Step 4: Submit; the request is saved and a success confirmation is displayed.
        await myRequests.SubmitAsync();
        await Expect(myRequests.Toast).ToContainTextAsync("submitted");

        // Step 5: My Requests lists the two-day request as Pending.
        var rows = myRequests.RowsFor(start, end);
        await Expect(rows).ToHaveCountAsync(1);
        await Expect(myRequests.Row(rows).Status).ToHaveTextAsync("Pending");

        // Step 6: Dashboard Vacation Leave remaining balance is still 10 days.
        dashboard = await myRequests.Navigation.OpenDashboardAsync();
        Assert.That(await dashboard.GetRemainingDaysAsync(VacationLeave, start.Year), Is.EqualTo(10),
            $"Remaining Vacation Leave ({start.Year}) on the dashboard must not change when a request is only Pending.");

        // Stored record: one Pending request, credits not deducted.
        var stored = await TestDatabase.GetLeaveRequestsAsync(start, end);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored, Has.Count.EqualTo(1));
            Assert.That(stored[0].Status, Is.EqualTo("Pending"));
            Assert.That(await TestDatabase.GetRemainingVacationLeaveAsync(start.Year), Is.EqualTo(10));
        }
    }

    [Test, Order(2)]
    [Category("FR-02"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-02: Submit leave with the end date one day before the start date. Expected: rejected; no leave request is saved.")]
    public async Task TC_02_LeaveEndDateBeforeStartDate_IsRejected()
    {
        var start = TestDates.Day(14);
        var end = TestDates.Day(13);
        var endDateBeforeStart = new Regex("end date cannot be (before|earlier than) the start date", RegexOptions.IgnoreCase);

        var myRequests = await OpenMyRequestsAsync();

        // Step 2: Select Vacation Leave; enter the end date one day before the start date, and a reason.
        await myRequests.FillLeaveAsync(VacationLeave, start, end, "Personal errand");

        // Step 3: Attempt to submit; a message says the end date cannot be earlier than the start date.
        await myRequests.SubmitAsync();
        await Expect(myRequests.FormError).ToContainTextAsync(endDateBeforeStart);
        await Expect(myRequests.Toast).ToBeHiddenAsync();

        // The server refuses it too (not only the page).
        var (status, message) = await PostLeaveAsync(myRequests, start, end, "Personal errand");
        Assert.That(status, Is.EqualTo(400));
        Assert.That(message, Does.Match(endDateBeforeStart));

        // Step 4: Open My Requests; no leave request for those two days exists.
        myRequests = await OpenMyRequestsAsync();
        await Expect(myRequests.RowsStartingOn(start)).ToHaveCountAsync(0);
        await Expect(myRequests.RowsStartingOn(end)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetLeaveRequestsAsync(end, start), Is.Empty, $"No leave request may be stored for {TestDates.Show(end)} – {TestDates.Show(start)}.");
    }

    [Test, Order(3)]
    [Category("FR-03"), Category("FR-04"), Category("Boundary Value Analysis"), Category("Data Verification")]
    [Description("TC-03: Submit a one-day leave request (start = end). Expected: 1 requested day; allowance 800.00.")]
    public async Task TC_03_OneDayLeave_CountsOneDayAndAllowanceOf800()
    {
        var day = TestDates.Day(0);

        var myRequests = await OpenMyRequestsAsync();

        // Step 2: Equal start and end dates are accepted without validation errors.
        await myRequests.FillLeaveAsync(VacationLeave, day, day, "Medical check-up");
        await Expect(myRequests.Estimate).ToHaveTextAsync("Duration: 1 day");

        // Step 3: Submit; saved with status Pending.
        await myRequests.SubmitAsync();
        await Expect(myRequests.Toast).ToContainTextAsync("submitted");

        // Steps 4–5: Requested days is 1; the allowance stored is 800.00.
        var rows = myRequests.RowsFor(day, day);
        await Expect(rows).ToHaveCountAsync(1);
        var row = myRequests.Row(rows);
        await Expect(row.Status).ToHaveTextAsync("Pending");
        await Expect(row.DateAndDuration).ToHaveTextAsync(MyRequestsPage.LeaveText(day, day, 1));

        var stored = (await TestDatabase.GetLeaveRequestsAsync(day, day)).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.RequestedDays, Is.EqualTo(1));
            Assert.That(stored.WageApplied, Is.EqualTo(800.00m));
            Assert.That(stored.Allowance, Is.EqualTo(800.00m));
            Assert.That(stored.Status, Is.EqualTo("Pending"));
        }
    }

    [Test, Order(4)]
    [Category("FR-03"), Category("FR-04"), Category("Data Verification")]
    [Description("TC-04: Submit leave from Thursday to Sunday. Expected: 4 requested days; allowance 3,200.00.")]
    public async Task TC_04_LeaveSpanningWeekend_CountsAllCalendarDays()
    {
        var start = TestDates.ThursdayToSundayStart; // Thursday
        var end = start.AddDays(3);                   // Sunday
        Assert.That(start.DayOfWeek, Is.EqualTo(DayOfWeek.Thursday));
        Assert.That(end.DayOfWeek, Is.EqualTo(DayOfWeek.Sunday));

        var myRequests = await OpenMyRequestsAsync();

        // Step 2: Values accepted without validation errors.
        await myRequests.FillLeaveAsync(VacationLeave, start, end, "Out-of-town trip");
        await Expect(myRequests.Estimate).ToHaveTextAsync("Duration: 4 days");

        // Step 3: Submit; saved as Pending.
        await myRequests.SubmitAsync();
        await Expect(myRequests.Toast).ToContainTextAsync("submitted");

        // Steps 4–5: 4 requested days (weekend counted); allowance 3,200.00.
        var rows = myRequests.RowsFor(start, end);
        await Expect(rows).ToHaveCountAsync(1);
        var row = myRequests.Row(rows);
        await Expect(row.Status).ToHaveTextAsync("Pending");
        await Expect(row.DateAndDuration).ToHaveTextAsync(MyRequestsPage.LeaveText(start, end, 4));

        var stored = (await TestDatabase.GetLeaveRequestsAsync(start, end)).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.RequestedDays, Is.EqualTo(4));
            Assert.That(stored.Allowance, Is.EqualTo(3200.00m));
        }
    }

    [Test, Order(5)]
    [Category("FR-05"), Category("Boundary Value Analysis"), Category("Business Rule Verification")]
    [Description("TC-05: Submit leave from 30 Dec to 2 Jan of the next year. Expected: two linked Pending segments of 2 days each, one per year.")]
    public async Task TC_05_LeaveCrossingDecember31_IsSplitIntoTwoLinkedSegments()
    {
        var start = TestDates.YearEndStart;
        var end = TestDates.YearEndEnd;
        var firstSegmentEnd = new DateOnly(TestDates.YearEndYear, 12, 31);
        var secondSegmentStart = new DateOnly(TestDates.YearEndYear + 1, 1, 1);

        var myRequests = await OpenMyRequestsAsync();

        // Step 2: Values accepted without validation errors.
        await myRequests.FillLeaveAsync(VacationLeave, start, end, "Year-end vacation");

        // Step 3: Submit; saved and a success confirmation is displayed.
        await myRequests.SubmitAsync();
        await Expect(myRequests.FormError).ToBeHiddenAsync();
        await Expect(myRequests.Toast).ToContainTextAsync("submitted");

        // Step 4: Two Pending leave requests are listed: 30–31 Dec and 1–2 Jan.
        await Expect(myRequests.RowsFor(start, end)).ToHaveCountAsync(0);
        var first = myRequests.Row(myRequests.RowsFor(start, firstSegmentEnd));
        var second = myRequests.Row(myRequests.RowsFor(secondSegmentStart, end));
        await Expect(first.Locator).ToHaveCountAsync(1);
        await Expect(second.Locator).ToHaveCountAsync(1);
        await Expect(first.Status).ToHaveTextAsync("Pending");
        await Expect(second.Status).ToHaveTextAsync("Pending");

        // Step 5: Each segment shows 2 days (allowance 1,600.00 each, checked below); one balance year each.
        await Expect(first.DateAndDuration).ToHaveTextAsync(MyRequestsPage.LeaveText(start, firstSegmentEnd, 2));
        await Expect(second.DateAndDuration).ToHaveTextAsync(MyRequestsPage.LeaveText(secondSegmentStart, end, 2));

        var stored = await TestDatabase.GetLeaveRequestsAsync(start, end);
        Assert.That(stored, Has.Count.EqualTo(2), "The span must be stored as exactly two segments.");
        var (dec, jan) = (stored[0], stored[1]);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((DateOnly.FromDateTime(dec.StartDate), DateOnly.FromDateTime(dec.EndDate)), Is.EqualTo((start, firstSegmentEnd)));
            Assert.That((DateOnly.FromDateTime(jan.StartDate), DateOnly.FromDateTime(jan.EndDate)), Is.EqualTo((secondSegmentStart, end)));
            Assert.That(dec.BalanceYear, Is.EqualTo(TestDates.YearEndYear));
            Assert.That(jan.BalanceYear, Is.EqualTo(TestDates.YearEndYear + 1));
            Assert.That(dec.RequestedDays, Is.EqualTo(2));
            Assert.That(jan.RequestedDays, Is.EqualTo(2));
            Assert.That(dec.Allowance, Is.EqualTo(1600.00m));
            Assert.That(jan.Allowance, Is.EqualTo(1600.00m));
            Assert.That(dec.Status, Is.EqualTo("Pending"));
            Assert.That(jan.Status, Is.EqualTo("Pending"));

            // Step 6: The 1–2 Jan segment is linked to the 30–31 Dec segment.
            Assert.That(jan.LinkedLeaveRequestId, Is.EqualTo(dec.Id), "The January segment must link to the December segment.");
            Assert.That(dec.LinkedLeaveRequestId, Is.Null, "The first segment is the original request (no link).");
        }
    }

    [Test, Order(6)]
    [Category("FR-06"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-06: Submit leave that starts yesterday. Expected: the page blocks it, the server refuses it; no leave request is saved.")]
    public async Task TC_06_LeaveStartingInThePast_IsRejected()
    {
        var yesterday = TestDates.Yesterday;

        var myRequests = await OpenMyRequestsAsync();

        // Step 2: Select Vacation Leave; enter yesterday as start and end date, and a reason.
        await myRequests.FillLeaveAsync(VacationLeave, yesterday, yesterday, "Forgot to file");

        // Step 3: Attempt to submit; the date box refuses a date before today and the popup blocks the request.
        var urlBefore = Page.Url;
        Assert.That(await myRequests.IsStartBeforeAllowedMinimumAsync(), Is.True,
            "The start date box must refuse a date before today.");
        await myRequests.SubmitAsync();
        await Expect(myRequests.FormError).ToHaveTextAsync("The start date cannot be in the past.");
        await Expect(myRequests.Toast).ToBeHiddenAsync();
        Assert.That(Page.Url, Is.EqualTo(urlBefore), "The request must not be sent with a past start date.");

        // Step 4: Send it to the server anyway; the server refuses it with its own message.
        var (status, message) = await PostLeaveAsync(myRequests, yesterday, yesterday, "Forgot to file");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(message, Is.EqualTo("The start date cannot be in the past."));
        }

        // Step 5: Open My Requests; no leave request for yesterday exists.
        myRequests = await OpenMyRequestsAsync();
        await Expect(myRequests.RowsStartingOn(yesterday)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetLeaveRequestsAsync(yesterday, yesterday), Is.Empty,
            $"No leave request may be stored for {TestDates.Show(yesterday)}.");
    }

    [Test, Order(7)]
    [Category("FR-07"), Category("Negative Testing"), Category("Boundary Value Analysis")]
    [Description("TC-07: Submit an 11-day leave when only 10 days are available. Expected: rejected with an insufficient-balance message; nothing saved; balance unchanged.")]
    public async Task TC_07_LeaveExceedingAvailableBalance_IsRejected()
    {
        var start = TestDates.ElevenDayLeaveStart;
        var end = start.AddDays(10); // 11 calendar days
        var year = start.Year;

        // Step 1: The dashboard shows 10 of 10 Vacation Leave days left.
        var dashboard = await new SideNavigation(Page).OpenDashboardAsync();
        Assert.That(await dashboard.GetRemainingDaysAsync(VacationLeave, year), Is.EqualTo(10));

        // Steps 2–3: Open My Requests > New request > Leave; enter the 11-day span and a reason; 11 days are calculated.
        var myRequests = await dashboard.Navigation.OpenMyRequestsAsync();
        await myRequests.FillLeaveAsync(VacationLeave, start, end, "Extended vacation");
        await Expect(myRequests.Estimate).ToHaveTextAsync("Duration: 11 days");

        // Step 4: Submit; the server refuses: 11 days asked, only 10 available.
        await myRequests.SubmitAsync();
        await Expect(myRequests.FormError).ToContainTextAsync(
            new Regex($@"asked for 11 day\(s\) of {VacationLeave} in {year}, but only 10 day\(s\) are available", RegexOptions.IgnoreCase));
        await Expect(myRequests.Toast).ToBeHiddenAsync();

        // Step 5: No leave request for those days exists; the remaining balance is still 10.
        myRequests = await OpenMyRequestsAsync();
        await Expect(myRequests.RowsStartingOn(start)).ToHaveCountAsync(0);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await TestDatabase.GetLeaveRequestsAsync(start, end), Is.Empty);
            Assert.That(await TestDatabase.GetRemainingVacationLeaveAsync(year), Is.EqualTo(10));
        }
    }

    [Test, Order(8)]
    [Category("FR-07"), Category("FR-04"), Category("Boundary Value Analysis"), Category("Data Verification")]
    [Description("TC-08: Submit a 10-day leave when exactly 10 days are available. Expected: saved as Pending; 10 days; allowance 8,000.00.")]
    public async Task TC_08_LeaveEqualToAvailableBalance_IsAccepted()
    {
        var start = TestDates.TenDayLeaveStart;
        var end = start.AddDays(9); // 10 calendar days
        var year = start.Year;

        // Step 1: The dashboard shows 10 of 10 Vacation Leave days left.
        var dashboard = await new SideNavigation(Page).OpenDashboardAsync();
        Assert.That(await dashboard.GetRemainingDaysAsync(VacationLeave, year), Is.EqualTo(10));

        // Steps 2–3: Enter the 10-day span and a reason; 10 days are calculated.
        var myRequests = await dashboard.Navigation.OpenMyRequestsAsync();
        await myRequests.FillLeaveAsync(VacationLeave, start, end, "Annual family trip");
        await Expect(myRequests.Estimate).ToHaveTextAsync("Duration: 10 days");

        // Step 4: Submit; saved with a success confirmation.
        await myRequests.SubmitAsync();
        await Expect(myRequests.FormError).ToBeHiddenAsync();
        await Expect(myRequests.Toast).ToContainTextAsync("submitted");

        // Step 5: Listed as Pending with 10 days; the allowance stored is 8,000.00.
        var rows = myRequests.RowsFor(start, end);
        await Expect(rows).ToHaveCountAsync(1);
        var row = myRequests.Row(rows);
        await Expect(row.Status).ToHaveTextAsync("Pending");
        await Expect(row.DateAndDuration).ToHaveTextAsync(MyRequestsPage.LeaveText(start, end, 10));

        var stored = (await TestDatabase.GetLeaveRequestsAsync(start, end)).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.RequestedDays, Is.EqualTo(10));
            Assert.That(stored.Allowance, Is.EqualTo(8000.00m));
            Assert.That(stored.Status, Is.EqualTo("Pending"));
            Assert.That(stored.BalanceYear, Is.EqualTo(year));
        }
    }

    [Test, Order(9)]
    [Category("FR-08"), Category("Negative Testing")]
    [Description("TC-09: Submit a leave request with a Word document (.docx) attached. Expected: rejected with a file-type message; no leave request (and so no attachment) is saved.")]
    public async Task TC_09_LeaveWithUnsupportedAttachment_IsRejected()
    {
        var day = TestDates.Day(29);
        const string fileName = "medical_certificate.docx";
        const string wordMime = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
        // A Word document is a ZIP file: "PK" header, about 20 KB.
        var wordBytes = new byte[20 * 1024];
        new byte[] { 0x50, 0x4B, 0x03, 0x04 }.CopyTo(wordBytes, 0);

        // Steps 1–2: Open My Requests > New Request > Leave; Vacation Leave, one day, reason Sick leave.
        var myRequests = await OpenMyRequestsAsync();
        await myRequests.FillLeaveAsync(VacationLeave, day, day, "Sick leave");
        await Expect(myRequests.Estimate).ToHaveTextAsync("Duration: 1 day");
        await Expect(myRequests.AttachmentInput).ToBeAttachedAsync();

        // Step 3: Choose medical_certificate.docx as the attachment.
        await myRequests.AttachmentInput.SetInputFilesAsync(new FilePayload { Name = fileName, MimeType = wordMime, Buffer = wordBytes });

        // Step 4: Submit; the page refuses the file type.
        await myRequests.SubmitAsync();
        await Expect(myRequests.FormError).ToHaveTextAsync("Attach a PDF, JPG or PNG file.");
        await Expect(myRequests.Toast).ToBeHiddenAsync();

        // The server refuses it too (not only the page).
        var (status, message) = await myRequests.PostNewRequestWithFileAsync(new Dictionary<string, string>
        {
            ["type"] = "Leave",
            ["leaveTypeId"] = await myRequests.LeaveTypeIdAsync(VacationLeave),
            ["start"] = MyRequestsPage.Iso(day),
            ["end"] = MyRequestsPage.Iso(day),
            ["reason"] = "Sick leave"
        }, fileName, wordMime, wordBytes);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(message, Is.EqualTo("Attach a PDF, JPG or PNG file."));
        }

        // Step 5: No leave request for that day exists (an attachment is only stored with its leave request).
        myRequests = await OpenMyRequestsAsync();
        await myRequests.ShowStatusAsync("all");
        await Expect(myRequests.RowsStartingOn(day)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetLeaveRequestsAsync(day, day), Is.Empty);
    }
}
