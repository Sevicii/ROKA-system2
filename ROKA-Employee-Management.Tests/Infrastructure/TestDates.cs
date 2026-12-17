using System.Globalization;

namespace ROKA_Employee_Management.Tests.Infrastructure;

/// <summary>
/// Test dates, computed from today so the suite never runs into the app's
/// "the start date cannot be in the past" rule.
///
/// Every date keeps the shape its test case needs (one day, Thursday to Sunday,
/// crossing midnight, crossing 31 December), and each test case gets its own days
/// so saved requests from one test never overlap another.
///
/// Layout, counted in days from <see cref="Base"/> (always a Monday, at least 7 days ahead):
///   Leave      TC-03 = +0, TC-01 = +1..+2, TC-04 = +3 (Thu)..+6 (Sun) (or -4..-1 near 31 Dec), TC-02 = +14 / +13,
///              TC-08 = 10 days from +35, TC-07 = 11 days right after TC-08 (see LongLeaveStart), TC-09 = +29
///   Overtime   TC-10..TC-13 = +7..+10, TC-14 = +11 22:00 to +12 02:00, TC-15 = +15, TC-17 = +16
///   Undertime  TC-18 = +21, TC-19..TC-21 = +23..+25, TC-22 = +26, TC-24 = +27, TC-25 = +28
///   Past       TC-06, TC-16, TC-23 = yesterday (must be refused)
///   Year end   TC-05 = 30 Dec to 2 Jan of the first year whose 30 Dec is after all of the above.
/// </summary>
public static class TestDates
{
    public static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    /// <summary>The first Monday that is at least 7 days from today.</summary>
    public static readonly DateOnly Base = FirstMondayOnOrAfter(Today.AddDays(7));

    public static DateOnly Day(int offset) => Base.AddDays(offset);

    public static DateTime At(int offset, int hour, int minute = 0) =>
        Day(offset).ToDateTime(new TimeOnly(hour, minute));

    /// <summary>Year of the 30 Dec – 2 Jan span (TC-05): this year when it is far enough ahead, else next year.</summary>
    public static readonly int YearEndYear =
        new DateOnly(Today.Year, 12, 30) > Day(30) ? Today.Year : Today.Year + 1;

    public static DateOnly YearEndStart => new(YearEndYear, 12, 30);
    public static DateOnly YearEndEnd => new(YearEndYear + 1, 1, 2);

    /// <summary>
    /// Thursday of the Thursday-to-Sunday leave (TC-04): +3, or the week before Base (-4..-1) when +3..+6 would
    /// cross 31 December (the app would rightly split it in two). The two weeks can never both cross the year end,
    /// and -4 is still at least 3 days ahead because Base is at least 7 days ahead.
    /// </summary>
    public static DateOnly ThursdayToSundayStart => Day(3).Year == Day(6).Year ? Day(3) : Day(-4);

    /// <summary>Yesterday: used by the "start in the past" cases (TC-06, TC-16, TC-23).</summary>
    public static DateOnly Yesterday => Today.AddDays(-1);

    public static DateTime YesterdayAt(int hour, int minute = 0) => Yesterday.ToDateTime(new TimeOnly(hour, minute));

    /// <summary>Start of the 10-day leave (TC-08, at the balance limit).</summary>
    public static DateOnly TenDayLeaveStart => LongLeaveStart(Day(35), 10);

    /// <summary>Start of the 11-day leave (TC-07, one day over the balance), after the TC-08 days.</summary>
    public static DateOnly ElevenDayLeaveStart => LongLeaveStart(TenDayLeaveStart.AddDays(10 + 2), 11);

    /// <summary>
    /// First day on or after <paramref name="from"/> where a leave of <paramref name="days"/> days stays
    /// in one calendar year (so it is checked against one balance) and does not touch the TC-05 year-end span.
    /// </summary>
    public static DateOnly LongLeaveStart(DateOnly from, int days)
    {
        var start = from;
        while (true)
        {
            var end = start.AddDays(days - 1);
            var sameYear = end.Year == start.Year;
            var touchesYearEnd = start <= YearEndEnd && end >= YearEndStart;
            if (sameYear && !touchesYearEnd) return start;
            start = start.AddDays(1);
        }
    }

    /// <summary>Years that need a 10-day Vacation Leave balance for the dates above (last year covers "yesterday" on 1 Jan).</summary>
    public static int[] BalanceYears => [Today.Year - 1, Today.Year, Today.Year + 1, Today.Year + 2];

    /// <summary>"Dec 14, 2026" — the format the request tables use.</summary>
    public static string Show(DateOnly date) => date.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

    public static string Show(DateTime date) => date.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

    private static DateOnly FirstMondayOnOrAfter(DateOnly date)
    {
        var daysUntilMonday = ((int)DayOfWeek.Monday - (int)date.DayOfWeek + 7) % 7;
        return date.AddDays(daysUntilMonday);
    }
}
