using System;
using System.Linq;
using ClaudeBar.Models;
using Xunit;

namespace ClaudeBar.Tests;

/// <summary>The weekly ideal-pace reference on the quota-burn chart and its calendar exclusions.</summary>
public class IdealPaceTests
{
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    // Monday 2026-11-30 00:00, local time.
    private static readonly DateTime Monday = new(2026, 11, 30);

    [Fact]
    public void No_exclusions_is_a_straight_line()
    {
        var pts = IdealPace.WeekdayPacedPoints(Monday, Week, excludeWeekends: false, excludeNights: false)!;
        Assert.Equal(0, pts[0].pct);
        Assert.Equal(100, pts[^1].pct, 6);
        // Midnight Thursday is 3 of 7 days in.
        var thu = pts.Single(p => p.date == Monday.AddDays(3));
        Assert.Equal(300.0 / 7, thu.pct, 6);
    }

    [Fact]
    public void Excluded_weekend_stays_flat_and_weekdays_reach_100_by_friday_night()
    {
        var pts = IdealPace.WeekdayPacedPoints(Monday, Week, excludeWeekends: true, excludeNights: false)!;
        var saturday = pts.Single(p => p.date == Monday.AddDays(5));
        Assert.Equal(100, saturday.pct, 6);
        Assert.All(pts.Where(p => p.date >= Monday.AddDays(5)), p => Assert.Equal(100, p.pct, 6));
        var wednesday = pts.Single(p => p.date == Monday.AddDays(2));
        Assert.Equal(40, wednesday.pct, 6); // 2 of 5 weekdays
    }

    [Fact]
    public void Excluded_nights_stay_flat_until_morning()
    {
        var pts = IdealPace.WeekdayPacedPoints(Monday, TimeSpan.FromDays(1), excludeWeekends: false, excludeNights: true)!;
        var morning = pts.Single(p => p.date == Monday.AddHours(IdealPace.MorningHour));
        Assert.Equal(0, morning.pct);
        Assert.Equal(100, pts[^1].pct, 6);
    }

    [Fact]
    public void A_window_with_no_eligible_time_returns_null()
    {
        var saturday = Monday.AddDays(5);
        Assert.Null(IdealPace.WeekdayPacedPoints(saturday, TimeSpan.FromDays(2), excludeWeekends: true, excludeNights: false));
    }

    [Fact]
    public void Periodic_starts_walk_back_from_the_reset_and_skip_windows_right_of_the_range()
    {
        var reset = Monday.AddDays(14);
        // Range lies entirely inside the first week.
        var starts = IdealPace.PeriodicWindowStarts(reset, Week, Monday.AddDays(1), Monday.AddDays(2));
        Assert.Equal(new[] { Monday }, starts);
    }

    [Fact]
    public void Off_schedule_drop_is_a_reset_but_a_scheduled_one_is_not()
    {
        var reset = Monday.AddDays(7);
        var pts = new[]
        {
            (Monday.AddDays(2), 30.0), (Monday.AddDays(2).AddMinutes(5), 0.0), // grant mid-week
            (Monday.AddDays(7).AddMinutes(-5), 40.0), (Monday.AddDays(7).AddMinutes(5), 0.0), // scheduled
        };
        var resets = IdealPace.OffScheduleResets(pts, reset, Week);
        Assert.Single(resets);
        Assert.Equal(Monday.AddDays(2).AddMinutes(2.5), resets[0]);
    }

    [Fact]
    public void A_small_dip_is_not_a_reset()
    {
        var pts = new[] { (Monday.AddDays(2), 30.0), (Monday.AddDays(2).AddMinutes(5), 29.0) };
        Assert.Empty(IdealPace.OffScheduleResets(pts, Monday.AddDays(7), Week));
    }

    [Fact]
    public void Weekly_lines_split_at_a_scheduled_reset_inside_the_range()
    {
        var lines = IdealPace.WeeklyLines(Array.Empty<(DateTime, double)>(), Monday.AddDays(14), Week,
            Monday.AddDays(5), Monday.AddDays(9), excludeWeekends: false, excludeNights: false);
        Assert.Equal(2, lines.Count);
        var ending = lines.Single(l => l[^1].date == Monday.AddDays(7));
        Assert.Equal(100, ending[^1].pct, 6);
        Assert.Equal(Monday.AddDays(5), ending[0].date);
        var starting = lines.Single(l => l[0].date == Monday.AddDays(7));
        Assert.Equal(0, starting[0].pct);
        Assert.Equal(Monday.AddDays(9), starting[^1].date);
    }

    [Fact]
    public void Weekly_lines_are_clipped_to_a_range_inside_the_window()
    {
        var lines = IdealPace.WeeklyLines(Array.Empty<(DateTime, double)>(), Monday.AddDays(7), Week,
            Monday.AddDays(1), Monday.AddDays(2), excludeWeekends: false, excludeNights: false);
        var line = Assert.Single(lines);
        Assert.Equal(Monday.AddDays(1), line[0].date);
        Assert.Equal(100.0 / 7, line[0].pct, 6);
        Assert.Equal(Monday.AddDays(2), line[^1].date);
        Assert.Equal(200.0 / 7, line[^1].pct, 6);
    }

    [Fact]
    public void Restarted_segment_honours_weekend_exclusion()
    {
        var history = new[] { (Monday.AddDays(2), 30.0), (Monday.AddDays(2).AddMinutes(10), 0.0) };
        var lines = IdealPace.WeeklyLines(history, Monday.AddDays(7), Week, Monday, Monday.AddDays(7),
            excludeWeekends: true, excludeNights: false);
        var restarted = lines.Single(l => l[0].pct == 0 && l[0].date > Monday);
        var saturday = restarted.Single(p => p.date == Monday.AddDays(5));
        Assert.Equal(100, saturday.pct, 6);
        Assert.Equal(100, restarted[^1].pct, 6);
    }

    [Fact]
    public void Weekend_grant_stays_at_zero_when_the_scheduled_reset_is_also_on_the_weekend()
    {
        var grant = Monday.AddDays(5).AddHours(12);
        var reset = Monday.AddDays(6).AddHours(18);
        var history = new[] { (grant.AddMinutes(-5), 30.0), (grant.AddMinutes(5), 0.0) };

        var lines = IdealPace.WeeklyLines(history, reset, Week, grant.AddHours(-2), reset,
            excludeWeekends: true, excludeNights: false);

        Assert.Equal(2, lines.Count);
        Assert.Equal(new[] { (grant, 0.0), (reset, 0.0) }, lines[1]);
    }

    [Fact]
    public void Clip_interpolates_both_edges()
    {
        var line = new[] { (Monday, 0.0), (Monday.AddHours(10), 100.0) };
        var clipped = IdealPace.Clip(line, Monday.AddHours(2), Monday.AddHours(6));
        Assert.Equal(2, clipped.Count);
        Assert.Equal((Monday.AddHours(2), 20.0), clipped[0]);
        Assert.Equal((Monday.AddHours(6), 60.0), clipped[1]);
    }

    [Fact]
    public void Weekly_lines_restart_from_zero_after_an_early_reset()
    {
        var reset = Monday.AddDays(7);
        var history = new[] { (Monday.AddDays(2), 30.0), (Monday.AddDays(2).AddMinutes(10), 0.0) };
        var lines = IdealPace.WeeklyLines(history, reset, Week, Monday, Monday.AddDays(7),
            excludeWeekends: false, excludeNights: false);
        Assert.Equal(2, lines.Count);
        var cut = Monday.AddDays(2).AddMinutes(5);
        Assert.Equal(cut, lines[0][^1].date);
        Assert.Equal((cut, 0.0), lines[1][0]);
        Assert.Equal(100, lines[1][^1].pct, 6);
    }
}
