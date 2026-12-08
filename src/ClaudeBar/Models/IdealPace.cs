namespace ClaudeBar.Models;

/// <summary>
/// The dashed "ideal pace" reference the quota-burn chart draws for the weekly window: rising from
/// 0 % at a window's start to 100 % at its reset, flat across the calendar periods the user chose to
/// exclude (weekends, nights). A port of the macOS <c>idealPaceLines</c> / <c>weekdayPacedPoints</c>
/// helpers, kept free of WPF so it can be tested on its own.
/// </summary>
public static class IdealPace
{
    /// <summary>Hour at which an excluded night ends (local time).</summary>
    public const int MorningHour = 8;

    /// <summary>
    /// The weekly ideal-pace polylines that overlap <paramref name="from"/>…<paramref name="to"/>.
    /// Past windows sit at exact multiples of the duration back from the known reset; a reset seen
    /// in <paramref name="history"/> off that schedule (a quota grant) splits its window, so the
    /// reference restarts from 0 % where the real usage did. Points outside the range are clipped.
    /// </summary>
    public static List<List<(DateTime date, double pct)>> WeeklyLines(
        IReadOnlyList<(DateTime date, double pct)> history, DateTime resetsAt, TimeSpan duration,
        DateTime from, DateTime to, bool excludeWeekends, bool excludeNights)
    {
        var lines = new List<List<(DateTime, double)>>();
        if (to <= from || duration <= TimeSpan.Zero) return lines;

        var early = OffScheduleResets(history, resetsAt, duration);
        foreach (var windowStart in PeriodicWindowStarts(resetsAt, duration, from, to))
        {
            var windowEnd = windowStart + duration;
            var paceStart = windowStart;
            var cuts = early.Where(c => c > windowStart && c < windowEnd).Append(windowEnd);
            foreach (var cut in cuts)
            {
                var points = WeekdayPacedPoints(paceStart, windowEnd - paceStart, excludeWeekends, excludeNights)
                             ?? new List<(DateTime, double)> { (paceStart, 0), (windowEnd, 100) };
                var clipped = Clip(points, from, cut < to ? cut : to);
                if (clipped.Count >= 2) lines.Add(clipped);
                paceStart = cut;
            }
        }
        return lines;
    }

    /// <summary>
    /// Spread 100 % over the eligible time of a window, keeping excluded local periods (Saturday
    /// and Sunday; 00:00–08:00) flat. Null when nothing in the window is eligible, so the caller
    /// can fall back to a straight line.
    /// </summary>
    public static List<(DateTime date, double pct)>? WeekdayPacedPoints(
        DateTime windowStart, TimeSpan duration, bool excludeWeekends, bool excludeNights)
    {
        var windowEnd = windowStart + duration;
        var segments = new List<(DateTime end, bool excluded)>();
        var t = windowStart;
        while (t < windowEnd)
        {
            var dayStart = t.Date;
            var nextDay = dayStart.AddDays(1);
            var morning = dayStart.AddHours(MorningHour);
            var beforeMorning = t < morning;
            var boundary = excludeNights && beforeMorning ? morning : nextDay;
            var segEnd = boundary < windowEnd ? boundary : windowEnd;
            var weekend = t.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            segments.Add((segEnd, (excludeWeekends && weekend) || (excludeNights && beforeMorning)));
            t = segEnd;
        }

        var segStart = windowStart;
        var eligible = 0.0;
        foreach (var (end, excluded) in segments)
        {
            if (!excluded) eligible += (end - segStart).TotalSeconds;
            segStart = end;
        }
        if (eligible <= 0) return null;

        var points = new List<(DateTime, double)> { (windowStart, 0) };
        var cum = 0.0;
        segStart = windowStart;
        foreach (var (end, excluded) in segments)
        {
            if (!excluded) cum += (end - segStart).TotalSeconds / eligible * 100;
            points.Add((end, cum));
            segStart = end;
        }
        return points;
    }

    /// <summary>
    /// Starts of every window of <paramref name="duration"/> that overlaps the visible range,
    /// walking back from a known reset. The walk steps over windows to the right of a range
    /// scrolled into the past rather than stopping at them.
    /// </summary>
    public static List<DateTime> PeriodicWindowStarts(DateTime resetsAt, TimeSpan duration, DateTime from, DateTime to)
    {
        var starts = new List<DateTime>();
        if (duration <= TimeSpan.Zero) return starts;
        for (var end = resetsAt; end > from; end -= duration)
        {
            var start = end - duration;
            if (start < to) starts.Add(start);
        }
        return starts;
    }

    /// <summary>
    /// Resets of a fixed-schedule window that happened off its schedule: a drop of at least
    /// <paramref name="minDrop"/> points (so a rounding dip or a stale snapshot is not a reset),
    /// placed midway between the two samples, and farther than the tolerance from every scheduled
    /// boundary (multiples of the duration from the reset).
    /// </summary>
    public static List<DateTime> OffScheduleResets(
        IReadOnlyList<(DateTime date, double pct)> points, DateTime resetsAt, TimeSpan duration,
        double minDrop = 5, TimeSpan? tolerance = null)
    {
        var resets = new List<DateTime>();
        if (duration <= TimeSpan.Zero || points.Count < 2) return resets;
        var tol = (tolerance ?? TimeSpan.FromHours(2)).TotalSeconds;
        var dur = duration.TotalSeconds;
        for (var i = 1; i < points.Count; i++)
        {
            if (points[i - 1].pct - points[i].pct < minDrop) continue;
            var gap = (points[i].date - points[i - 1].date).TotalSeconds;
            var reset = points[i - 1].date.AddSeconds(gap / 2);
            var phase = Math.Abs((reset - resetsAt).TotalSeconds % dur);
            var fromBoundary = Math.Min(phase, dur - phase);
            if (fromBoundary > Math.Max(tol, gap / 2)) resets.Add(reset);
        }
        return resets;
    }

    /// <summary>
    /// The part of a date-ordered polyline inside <paramref name="from"/>…<paramref name="to"/>,
    /// with interpolated end points where it crosses either edge.
    /// </summary>
    public static List<(DateTime date, double pct)> Clip(
        IReadOnlyList<(DateTime date, double pct)> points, DateTime from, DateTime to)
    {
        var result = new List<(DateTime, double)>();
        if (points.Count == 0 || to <= from) return result;
        if (points[^1].date <= from || points[0].date >= to) return result;

        if (points[0].date < from) result.Add((from, At(points, from)));
        foreach (var p in points)
            if (p.date >= from && p.date <= to) result.Add(p);
        if (points[^1].date > to) result.Add((to, At(points, to)));
        return result;
    }

    private static double At(IReadOnlyList<(DateTime date, double pct)> points, DateTime when)
    {
        for (var i = 1; i < points.Count; i++)
        {
            var (d0, p0) = points[i - 1];
            var (d1, p1) = points[i];
            if (when < d0 || when > d1) continue;
            var span = (d1 - d0).TotalSeconds;
            return span <= 0 ? p1 : p0 + (p1 - p0) * (when - d0).TotalSeconds / span;
        }
        return when <= points[0].date ? points[0].pct : points[^1].pct;
    }
}
