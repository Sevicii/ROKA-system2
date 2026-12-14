using System.Text.RegularExpressions;
using ROKA_Employee_Management.Tests.Infrastructure;
using ROKA_Employee_Management.Tests.Pages;

namespace ROKA_Employee_Management.Tests.Tests;

/// <summary>
/// Feature F-01 Leave Request — test cases TC-01 to TC-08 of test plan TP-001 (Section 7.1 / 8).
/// Each test follows the numbered procedure of its test case.
/// </summary>
[TestFixture]
[Category("F-01")]
[Category("Leave Request")]
public class LeaveRequestTests : EmployeeTestBase
{
    private const string VacationLeave = TestSettings.LeaveType;

    private async Task<LeaveRequestPage> OpenLeaveFormAsync()
    {
        // Step 1: Open the leave request form (My Requests > New request > Leave).
        var leavePage = await new SideNavigation(Page).OpenLeaveRequestsAsync();
        await Expect(leavePage.Form).ToBeVisibleAsync();
        return leavePage;
    }

    [Test, Order(1)]
    [Category("FR-01"), Category("Positive Testing"), Category("Business Rule Verification")]
    [Description("TC-01: Submit a valid two-day leave request. Expected: saved as Pending; leave credits are not deducted.")]
    public async Task TC_01_SubmitValidLeaveRequest_SavedAsPendingWithoutDeductingCredits()
    {
        var start = TestDates.Day(1);
        var end = TestDates.Day(2);

        var leavePage = await OpenLeaveFormAsync();

        // Step 2: Select Vacation Leave; the remaining balance of 10 days is displayed.
        await leavePage.SelectLeaveTypeAsync(VacationLeave);
        await Expect(leavePage.BalanceCard(VacationLeave, start.Year)).ToContainTextAsync("10/10 Days Left");

        // Step 3: Enter dates and reason; values are accepted without validation errors.
        await leavePage.EnterDatesAsync(start, end);
        await leavePage.EnterReasonAsync("Family event");
        await Expect(leavePage.CalculatedDuration).ToHaveTextAsync("Calculated Duration: 2 Days");

        // Step 4: Submit; the request is saved and a success confirmation is displayed.
        await leavePage.SubmitAsync();
        await Expect(leavePage.SuccessNotice).ToContainTextAsync("submitted");
        await Expect(leavePage.ValidationSummary).ToBeEmptyAsync();

        // Step 5: Open My Requests; the two-day request is listed as Pending.
        var rows = leavePage.RowsFor(start, end);
        await Expect(rows).ToHaveCountAsync(1);
        await Expect(leavePage.Row(rows).Status).ToHaveTextAsync("Pending");

        // Step 6: Dashboard Vacation Leave remaining balance is still 10 days.
        var dashboard = await leavePage.Navigation.OpenDashboardAsync();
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

        var leavePage = await OpenLeaveFormAsync();

        // Step 2: Select Vacation Leave; enter start 28 Dec, end 27 Dec, reason.
        await leavePage.FillAsync(VacationLeave, start, end, "Personal errand");

        // Step 3: Attempt to submit; a message says the end date cannot be earlier than the start date.
        await leavePage.SubmitAsync();
        await Expect(leavePage.ValidationSummary).ToContainTextAsync(
            new Regex("end date cannot be (before|earlier than) the start date", RegexOptions.IgnoreCase));
        await Expect(leavePage.SuccessNotice).ToHaveCountAsync(0);

        // Step 4: Open My Requests; no leave request for those two days exists.
        await leavePage.Navigation.OpenLeaveRequestsAsync();
        await Expect(leavePage.RowsStartingOn(start)).ToHaveCountAsync(0);
        await Expect(leavePage.RowsStartingOn(end)).ToHaveCountAsync(0);
        Assert.That(await TestDatabase.GetLeaveRequestsAsync(end, start), Is.Empty, $"No leave request may be stored for {TestDates.Show(end)} – {TestDates.Show(start)}.");
    }

    [Test, Order(3)]
    [Category("FR-03"), Category("FR-04"), Category("Boundary Value Analysis"), Category("Data Verification")]
    [Description("TC-03: Submit a one-day leave request (start = end). Expected: 1 requested day; allowance 800.00.")]
    public async Task TC_03_OneDayLeave_CountsOneDayAndAllowanceOf800()
    {
        var day = TestDates.Day(0);

        var leavePage = await OpenLeaveFormAsync();

        // Step 2: Equal start and end dates are accepted without validation errors.
        await leavePage.FillAsync(VacationLeave, day, day, "Medical check-up");
        await Expect(leavePage.CalculatedDuration).ToHaveTextAsync("Calculated Duration: 1 Day");

        // Step 3: Submit; saved with status Pending.
        await leavePage.SubmitAsync();
        await Expect(leavePage.SuccessNotice).ToContainTextAsync("submitted");

        // Steps 4–5: Requested days is 1; allowance is 800.00.
        var rows = leavePage.RowsFor(day, day);
        await Expect(rows).ToHaveCountAsync(1);
        var row = leavePage.Row(rows);
        await Expect(row.Status).ToHaveTextAsync("Pending");
        await Expect(row.DatesOrInterval).ToHaveTextAsync($"{TestDates.Show(day)} – {TestDates.Show(day)} (1 day)");
        await Expect(row.AllowanceOrDuration).ToHaveTextAsync(new Regex(@"^₱\s?800\.00$"));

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
        var start = TestDates.Day(3); // Thursday
        var end = TestDates.Day(6);   // Sunday
        Assert.That(start.DayOfWeek, Is.EqualTo(DayOfWeek.Thursday));
        Assert.That(end.DayOfWeek, Is.EqualTo(DayOfWeek.Sunday));

        var leavePage = await OpenLeaveFormAsync();

        // Step 2: Values accepted without validation errors.
        await leavePage.FillAsync(VacationLeave, start, end, "Out-of-town trip");
        await Expect(leavePage.CalculatedDuration).ToHaveTextAsync("Calculated Duration: 4 Days");

        // Step 3: Submit; saved as Pending.
        await leavePage.SubmitAsync();
        await Expect(leavePage.SuccessNotice).ToContainTextAsync("submitted");

        // Steps 4–5: 4 requested days (weekend counted); allowance 3,200.00.
        var rows = leavePage.RowsFor(start, end);
        await Expect(rows).ToHaveCountAsync(1);
        var row = leavePage.Row(rows);
        await Expect(row.Status).ToHaveTextAsync("Pending");
        await Expect(row.DatesOrInterval).ToHaveTextAsync($"{TestDates.Show(start)} – {TestDates.Show(end)} (4 days)");
        await Expect(row.AllowanceOrDuration).ToHaveTextAsync(new Regex(@"^₱\s?3,200\.00$"));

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

        var leavePage = await OpenLeaveFormAsync();

        // Step 2: Values accepted without validation errors.
        await leavePage.FillAsync(VacationLeave, start, end, "Year-end vacation");

        // Step 3: Submit; saved and a success confirmation is displayed.
        await leavePage.SubmitAsync();
        await Expect(leavePage.ValidationSummary).ToBeEmptyAsync();
        await Expect(leavePage.SuccessNotice).ToContainTextAsync("submitted");

        // Step 4: Two Pending leave requests are listed: 30–31 Dec and 1–2 Jan.
        await Expect(leavePage.RowsFor(start, end)).ToHaveCountAsync(0);
        var first = leavePage.Row(leavePage.RowsFor(start, firstSegmentEnd));
        var second = leavePage.Row(leavePage.RowsFor(secondSegmentStart, end));
        await Expect(first.Locator).ToHaveCountAsync(1);
        await Expect(second.Locator).ToHaveCountAsync(1);
        await Expect(first.Status).ToHaveTextAsync("Pending");
        await Expect(second.Status).ToHaveTextAsync("Pending");

        // Step 5: Each segment shows 2 days and an allowance of 1,600.00; one balance year each.
        await Expect(first.DatesOrInterval).ToContainTextAsync("(2 days)");
        await Expect(second.DatesOrInterval).ToContainTextAsync("(2 days)");
        await Expect(first.AllowanceOrDuration).ToHaveTextAsync(new Regex(@"^₱\s?1,600\.00$"));
        await Expect(second.AllowanceOrDuration).ToHaveTextAsync(new Regex(@"^₱\s?1,600\.00$"));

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
    [Description("TC-06: Submit leave that starts yesterday. Expected: the browser blocks it, the server refuses it; no leave request is saved.")]
    public async Task TC_06_LeaveStartingInThePast_IsRejected()
    {
        var yesterday = TestDates.Yesterday;

        var leavePage = await OpenLeaveFormAsync();

        // Step 2: Select Vacation Leave; enter yesterday as start and end date, and a reason.
        await leavePage.FillAsync(VacationLeave, yesterday, yesterday, "Forgot to file");

        // Step 3: Attempt to submit; the browser refuses a date before today and nothing is sent.
        var urlBefore = Page.Url;
        await leavePage.TrySubmitBlockedByBrowserAsync();
        Assert.That(await leavePage.IsStartBeforeAllowedMinimumAsync(), Is.True,
            "The start date box must refuse a date before today.");
        Assert.That(await leavePage.GetStartValidationMessageAsync(), Is.Not.Empty);
        Assert.That(Page.Url, Is.EqualTo(urlBefore), "The form must not be sent with a past start date.");

        // Step 4: Bypass the browser limit and submit again; the server refuses it with its own message.
        await leavePage.RemoveBrowserDateLimitsAsync();
        await leavePage.SubmitAsync();
        await Expect(leavePage.ValidationSummary).ToContainTextAsync("The start date cannot be in the past.");
        await Expect(leavePage.SuccessNotice).ToHaveCountAsync(0);

        // Step 5: Open My Requests; no leave request for yesterday exists.
        await leavePage.Navigation.OpenLeaveRequestsAsync();
        await Expect(leavePage.RowsStartingOn(yesterday)).ToHaveCountAsync(0);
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

        var leavePage = await OpenLeaveFormAsync();

        // Step 2: Select Vacation Leave; the balance card shows 10 of 10 days left.
        await leavePage.SelectLeaveTypeAsync(VacationLeave);
        await Expect(leavePage.BalanceCard(VacationLeave, year)).ToContainTextAsync("10/10 Days Left");

        // Step 3: Enter the 11-day span and a reason; the form calculates 11 days.
        await leavePage.EnterDatesAsync(start, end);
        await leavePage.EnterReasonAsync("Extended vacation");
        await Expect(leavePage.CalculatedDuration).ToHaveTextAsync("Calculated Duration: 11 Days");

        // Step 4: Submit; the server refuses: 11 days asked, only 10 available.
        await leavePage.SubmitAsync();
        await Expect(leavePage.ValidationSummary).ToContainTextAsync(
            new Regex($@"asked for 11 day\(s\) of {VacationLeave} in {year}, but only 10 day\(s\) are available", RegexOptions.IgnoreCase));
        await Expect(leavePage.SuccessNotice).ToHaveCountAsync(0);

        // Step 5: No leave request for those days exists; the remaining balance is still 10.
        await leavePage.Navigation.OpenLeaveRequestsAsync();
        await Expect(leavePage.RowsStartingOn(start)).ToHaveCountAsync(0);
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

        var leavePage = await OpenLeaveFormAsync();

        // Step 2: Select Vacation Leave; 10 of 10 days left.
        await leavePage.SelectLeaveTypeAsync(VacationLeave);
        await Expect(leavePage.BalanceCard(VacationLeave, year)).ToContainTextAsync("10/10 Days Left");

        // Step 3: Enter the 10-day span and a reason; 10 days and an estimate of 8,000.00 are shown.
        await leavePage.EnterDatesAsync(start, end);
        await leavePage.EnterReasonAsync("Annual family trip");
        await Expect(leavePage.CalculatedDuration).ToHaveTextAsync("Calculated Duration: 10 Days");
        await Expect(leavePage.EstimatedAllowance).ToContainTextAsync("8,000.00");

        // Step 4: Submit; saved with a success confirmation.
        await leavePage.SubmitAsync();
        await Expect(leavePage.ValidationSummary).ToBeEmptyAsync();
        await Expect(leavePage.SuccessNotice).ToContainTextAsync("submitted");

        // Step 5: Listed as Pending with 10 days and an allowance of 8,000.00.
        var rows = leavePage.RowsFor(start, end);
        await Expect(rows).ToHaveCountAsync(1);
        var row = leavePage.Row(rows);
        await Expect(row.Status).ToHaveTextAsync("Pending");
        await Expect(row.DatesOrInterval).ToHaveTextAsync($"{TestDates.Show(start)} – {TestDates.Show(end)} (10 days)");
        await Expect(row.AllowanceOrDuration).ToHaveTextAsync(new Regex(@"^₱\s?8,000\.00$"));

        var stored = (await TestDatabase.GetLeaveRequestsAsync(start, end)).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.RequestedDays, Is.EqualTo(10));
            Assert.That(stored.Allowance, Is.EqualTo(8000.00m));
            Assert.That(stored.Status, Is.EqualTo("Pending"));
            Assert.That(stored.BalanceYear, Is.EqualTo(year));
        }
    }
}
