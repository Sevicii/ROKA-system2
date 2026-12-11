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
///   Leave      TC-03 = +0, TC-01 = +1..+2, TC-04 = +3 (Thu)..+6 (Sun), TC-02 = +14 / +13
///   Overtime   TC-06..TC-09 = +7..+10, TC-10 = +11 22:00 to +12 02:00
///   Undertime  TC-11..TC-15 = +21..+25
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

    /// <summary>Years that need a 10-day Vacation Leave balance for the dates above.</summary>
    public static int[] BalanceYears => [Today.Year, Today.Year + 1, Today.Year + 2];

    /// <summary>"Dec 14, 2026" — the format the request tables use.</summary>
    public static string Show(DateOnly date) => date.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

    public static string Show(DateTime date) => date.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

    private static DateOnly FirstMondayOnOrAfter(DateOnly date)
    {
        var daysUntilMonday = ((int)DayOfWeek.Monday - (int)date.DayOfWeek + 7) % 7;
        return date.AddDays(daysUntilMonday);
    }
}
