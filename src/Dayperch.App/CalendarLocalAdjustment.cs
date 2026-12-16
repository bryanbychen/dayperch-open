// SPDX-License-Identifier: Apache-2.0
using System;

namespace Dayperch.App;

internal sealed record CalendarLocalAdjustment(PlanEntry Before, PlanEntry After)
{
    internal static CalendarLocalAdjustment? Create(PlanEntry? entry, CalendarDisplayEvent item, CalendarSlot slot)
    {
        if (entry == null || entry.IsTask || entry.Id != item.LocalId || entry.Repeat != CalendarRepeat.None ||
            !entry.Time.HasValue || !CalendarTimeGrid.CanAdjust(item) || slot.AllDay || slot.End <= slot.Start ||
            slot.Start.Kind != DateTimeKind.Unspecified || slot.End.Kind != DateTimeKind.Unspecified ||
            slot.Start.Year is < 1901 or > 2099 || slot.End.Year is < 1901 or > 2099 ||
            slot.Start.Ticks % TimeSpan.TicksPerMinute != 0 || slot.End.Ticks % TimeSpan.TicksPerMinute != 0)
            return null;
        var originalStart = entry.Day.Date + entry.Time.Value;
        if (item.Start != originalStart || item.End != entry.End ||
            (slot.Start == originalStart && slot.End == entry.End)) return null;
        return new(entry, entry with { Day = slot.Start.Date, Time = slot.Start.TimeOfDay, End = slot.End });
    }
}
