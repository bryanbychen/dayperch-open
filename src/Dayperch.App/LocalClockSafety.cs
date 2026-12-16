// SPDX-License-Identifier: Apache-2.0
using System;

namespace Dayperch.App;

internal enum LocalClockIssue { None, Order, Skipped, Repeated, OffsetChange }

internal static class LocalClockSafety
{
    internal static LocalClockIssue Check(CalendarSlot slot, TimeZoneInfo? zone = null)
    {
        if (slot.End <= slot.Start) return LocalClockIssue.Order;
        if (slot.AllDay) return LocalClockIssue.None;
        zone ??= TimeZoneInfo.Local;
        var start = DateTime.SpecifyKind(slot.Start, DateTimeKind.Unspecified);
        var end = DateTime.SpecifyKind(slot.End, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(start) || zone.IsInvalidTime(end)) return LocalClockIssue.Skipped;
        if (zone.IsAmbiguousTime(start) || zone.IsAmbiguousTime(end)) return LocalClockIssue.Repeated;
        if (zone.GetUtcOffset(start) != zone.GetUtcOffset(end)) return LocalClockIssue.OffsetChange;
        return LocalClockIssue.None;
    }
}
