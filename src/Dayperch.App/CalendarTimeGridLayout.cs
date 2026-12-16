// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;

namespace Dayperch.App;

/// <summary>Geometry for one local wall-time column; independent of WPF and the event source.</summary>
internal static class CalendarTimeGridLayout
{
    internal sealed record Span<T>(T Item, double StartMinute, double EndMinute);
    internal sealed record Lane<T>(Span<T> Segment, int Index, int Count);

    internal static IReadOnlyList<Lane<T>> AssignLanes<T>(IEnumerable<Span<T>> intervals)
    {
        var result = new List<Lane<T>>();
        var group = new List<(Span<T> Span, int Lane)>();
        var ends = new List<double>();
        double groupEnd = -1;
        void Flush()
        {
            foreach (var item in group) result.Add(new(item.Span, item.Lane, ends.Count));
            group.Clear();
            ends.Clear();
            groupEnd = -1;
        }
        foreach (var item in intervals.OrderBy(i => i.StartMinute).ThenByDescending(i => i.EndMinute))
        {
            if (group.Count > 0 && item.StartMinute >= groupEnd) Flush();
            int lane = ends.FindIndex(end => end <= item.StartMinute);
            if (lane < 0)
            {
                lane = ends.Count;
                ends.Add(item.EndMinute);
            }
            else ends[lane] = item.EndMinute;
            group.Add((item, lane));
            groupEnd = Math.Max(groupEnd, item.EndMinute);
        }
        Flush();
        return result;
    }

    internal static (double StartMinute, double EndMinute)? Clip(DateTime start, DateTime end, DateTime day)
    {
        DateTime min = day.Date;
        DateTime max = min.AddDays(1);
        if (end <= start) return start >= min && start < max
            ? ((start - min).TotalMinutes, Math.Min(1440, (start - min).TotalMinutes + 15)) : null;
        if (end <= min || start >= max) return null;
        return (start <= min ? 0 : (start - min).TotalMinutes, end >= max ? 1440 : (end - min).TotalMinutes);
    }

    internal const int SnapMinutes = 5;
    internal static int Snap(double minute) => (int)(Math.Round(minute / SnapMinutes, MidpointRounding.AwayFromZero) * SnapMinutes);
}
