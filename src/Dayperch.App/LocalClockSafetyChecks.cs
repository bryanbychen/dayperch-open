// SPDX-License-Identifier: Apache-2.0
using System;

namespace Dayperch.App;

internal static class LocalClockSafetyChecks
{
    internal static void Run(Action<bool, string> require)
    {
        var time = new DateTime(1, 1, 1, 2, 0, 0, DateTimeKind.Unspecified);
        var daylight = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new(2025, 1, 1), new(2028, 12, 31),
            TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(time, 3, 2, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(time, 11, 1, DayOfWeek.Sunday));
        var zone = TimeZoneInfo.CreateCustomTimeZone("Dayperch fictional DST", TimeSpan.FromHours(-5),
            "Fictional", "Fictional standard", "Fictional DST", [daylight]);
        var spring = new DateTime(2026, 3, 8);
        var fall = new DateTime(2026, 11, 1);
        require(LocalClockSafety.Check(new(spring.AddHours(2.25), spring.AddHours(3.5)), zone) == LocalClockIssue.Skipped,
            "fictional spring forward rejects a nonexistent wall time without editing Windows time zone");
        require(LocalClockSafety.Check(new(fall.AddHours(1.25), fall.AddHours(2.5)), zone) == LocalClockIssue.Repeated,
            "fictional fall back rejects an ambiguous wall time without silently choosing either offset");
        require(LocalClockSafety.Check(new(spring.AddHours(1), spring.AddHours(4)), zone) == LocalClockIssue.OffsetChange &&
            LocalClockSafety.Check(new(fall.AddHours(.5), fall.AddHours(3)), zone) == LocalClockIssue.OffsetChange,
            "timed work spans crossing an offset change require explicit separate segments");
        var midnight = new DateTime(2026, 12, 17, 23, 30, 0);
        require(LocalClockSafety.Check(new(midnight, midnight.AddHours(1)), zone) == LocalClockIssue.None &&
            LocalClockSafety.Check(new(spring, spring.AddDays(1), true), zone) == LocalClockIssue.None,
            "an ordinary crossing of midnight and all-day dates stay available");
    }
}
