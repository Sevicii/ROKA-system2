namespace ROKA_Employee_Management.Services
{
    /// <summary>One leave request's share of a leave span, charged to one balance year.</summary>
    public readonly record struct LeaveSegment(DateOnly StartDate, DateOnly EndDate)
    {
        public short BalanceYear => (short)StartDate.Year;
        public int RequestedDays => LeaveDays.Count(StartDate, EndDate);
    }

    /// <summary>
    /// Leave day rules, matching the database:
    ///   requested_days = DATEDIFF(end_date, start_date) + 1  (inclusive calendar days,
    ///   weekends and holidays included). A request stays inside one calendar year.
    /// </summary>
    public static class LeaveDays
    {
        /// <summary>Inclusive calendar days: 26-26 Nov = 1, 26-27 Nov = 2, 26-29 Nov = 4.</summary>
        public static int Count(DateOnly start, DateOnly end)
        {
            if (end < start)
                throw new ArgumentException("The end date cannot be before the start date.", nameof(end));

            return end.DayNumber - start.DayNumber + 1;
        }

        public static decimal Allowance(int requestedDays, decimal wagePerDay) => requestedDays * wagePerDay;

        /// <summary>
        /// Splits a span at each 31 December so every segment belongs to one balance year.
        /// 30 Dec 2026 - 2 Jan 2027 becomes 30-31 Dec 2026 (2 days) and 1-2 Jan 2027 (2 days).
        /// Save the segments in order; set continues_leave_request_id on each later segment
        /// to the id of the segment before it.
        /// </summary>
        public static IReadOnlyList<LeaveSegment> SplitByYear(DateOnly start, DateOnly end)
        {
            if (end < start)
                throw new ArgumentException("The end date cannot be before the start date.", nameof(end));

            var segments = new List<LeaveSegment>();
            var segmentStart = start;
            while (segmentStart.Year < end.Year)
            {
                var yearEnd = new DateOnly(segmentStart.Year, 12, 31);
                segments.Add(new LeaveSegment(segmentStart, yearEnd));
                segmentStart = yearEnd.AddDays(1);
            }
            segments.Add(new LeaveSegment(segmentStart, end));
            return segments;
        }
    }
}
