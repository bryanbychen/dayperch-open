// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using Dayperch.Core;

namespace Dayperch.App;

internal sealed record CalendarDisplayEvent(string Key, string Title, DateTime Start, DateTime End, bool AllDay,
    string ColorHex, string Calendar, string Category, bool Editable, bool Repeating = false, Guid? LocalId = null,
    bool IsTask = false, bool TaskDone = false, Guid? WorkBlockId = null, string? LocalNote = null);
internal sealed record CalendarSlot(DateTime Start, DateTime End, bool AllDay = false);
internal enum CalendarRepeat { None, Daily, Weekly, Monthly }
internal enum CalendarViewMode { Day, Week, Month }

internal static class CalendarRecurrence
{
    internal static IEnumerable<CalendarSlot> OnDay(PlanEntry entry, DateTime day) => Between(entry, day.Date, day.Date.AddDays(1));

    internal static IEnumerable<CalendarSlot> Between(PlanEntry entry, DateTime first, DateTime until)
    {
        DateTime baseStart = entry.Day.Date + entry.Time.GetValueOrDefault();
        DateTime baseEnd = entry.End ?? (entry.Time.HasValue ? baseStart : baseStart.AddDays(1));
        TimeSpan duration = baseEnd - baseStart;
        bool allDay = !entry.Time.HasValue;
        bool Intersects(DateTime start, DateTime end) => start < until && (end > first || end == start && start >= first);
        if (entry.Repeat == CalendarRepeat.None)
        {
            if (Intersects(baseStart, baseEnd)) yield return new(baseStart, baseEnd, allDay);
            yield break;
        }

        // Include occurrences beginning before this view when their span overlaps it.
        long floor = Math.Max(0, first.Ticks - duration.Ticks);
        var earliest = new DateTime(floor).Date;
        if (earliest < entry.Day.Date) earliest = entry.Day.Date;
        var last = entry.RepeatUntil?.Date ?? DateTime.MaxValue.Date;
        if (entry.Repeat is CalendarRepeat.Daily or CalendarRepeat.Weekly)
        {
            int step = entry.Repeat == CalendarRepeat.Daily ? 1 : 7;
            int offset = (earliest - entry.Day.Date).Days;
            int aligned = (offset + step - 1) / step * step;
            if (aligned > (DateTime.MaxValue.Date - entry.Day.Date).Days) yield break;
            for (DateTime day = entry.Day.Date.AddDays(aligned); day <= last && day < until;)
            {
                var start = day + baseStart.TimeOfDay;
                if (duration.Ticks <= DateTime.MaxValue.Ticks - start.Ticks && Intersects(start, start + duration))
                    yield return new(start, start + duration, allDay);
                if (day > DateTime.MaxValue.Date.AddDays(-step)) break;
                day = day.AddDays(step);
            }
        }
        else if (entry.Repeat == CalendarRepeat.Monthly)
        {
            // A series on the 31st skips short months rather than drifting to the 28th.
            for (var month = new DateTime(earliest.Year, earliest.Month, 1); month < until && month <= last;)
            {
                int number = entry.Day.Day;
                if (number <= DateTime.DaysInMonth(month.Year, month.Month))
                {
                    var day = new DateTime(month.Year, month.Month, number);
                    var start = day + baseStart.TimeOfDay;
                    if (day >= earliest && day <= last && duration.Ticks <= DateTime.MaxValue.Ticks - start.Ticks &&
                        Intersects(start, start + duration))
                        yield return new(start, start + duration, allDay);
                }
                if (month.Year == 9999 && month.Month == 12) break;
                month = month.AddMonths(1);
            }
        }
    }
}

internal static class CalendarProjection
{
    internal static readonly Guid PersonalKey = Guid.Parse("b6695eec-8349-4d67-a219-6e48a1bd1876");
    internal const string PersonalColor = "#A84A39";
    internal const string CalendarColor = "#666DCE";

    internal static DateTime WeekStart(DateTime day, DayOfWeek firstDay) =>
        day.Date.AddDays(-((7 + (int)day.DayOfWeek - (int)firstDay) % 7));

    internal static (DateTime Begin, DateTime End) Range(CalendarViewMode mode, DateTime day, DayOfWeek firstDay)
    {
        if (mode == CalendarViewMode.Day) return (day.Date, day.Date.AddDays(1));
        if (mode == CalendarViewMode.Week)
        {
            var start = WeekStart(day, firstDay);
            return (start, start.AddDays(7));
        }
        var month = new DateTime(day.Year, day.Month, 1);
        var startMonth = WeekStart(month, firstDay);
        var nextMonth = month.AddMonths(1);
        var endMonth = WeekStart(nextMonth.AddDays(6), firstDay);
        return (startMonth, endMonth);
    }

    internal static CalendarDisplayEvent[] Build(IEnumerable<LoadedSource> sources, IEnumerable<PlanEntry> plans,
        CategoryMap categories, DateTime first, DateTime until, Guid? sourceFilter = null, string? categoryFilter = null, bool unfiled = false)
    {
        var results = new List<CalendarDisplayEvent>();
        bool Visible(string[] keys) =>
            keys.All(categories.Visible) && (!unfiled || keys.Length == 0) &&
            (categoryFilter == null || keys.Contains(categoryFilter, StringComparer.OrdinalIgnoreCase));
        string CategoryLabel(string[] keys) => string.Join(", ", keys.Select(categories.DisplayName));
        if (sourceFilter is null || sourceFilter == PersonalKey)
        {
            foreach (var entry in plans)
            {
                string[] keys = entry.Category.Length == 0 ? [] : [entry.Category];
                if (!Visible(keys)) continue;
                string color = entry.EventColorHex ?? categories.Color(entry.Category) ?? PersonalColor;
                if (entry.IsTask)
                {
                    foreach (var work in TaskSchedule.Blocks(entry).Where(work => work.Start < until && work.End > first))
                        results.Add(new($"task/{entry.Id:N}/{work.Id:N}", entry.Title, work.Start, work.End, false,
                            color, L.T("Card.Personal"), CategoryLabel(keys), true, LocalId: entry.Id,
                            IsTask: true, TaskDone: entry.Done, WorkBlockId: work.Id));
                    continue;
                }
                foreach (var slot in CalendarRecurrence.Between(entry, first, until))
                    results.Add(new($"local/{entry.Id:N}/{slot.Start.Ticks}", entry.Title, slot.Start, slot.End, slot.AllDay,
                        color, L.T("Card.Personal"), CategoryLabel(keys), true, entry.Repeat != CalendarRepeat.None, entry.Id,
                        LocalNote: entry.LocalNote));
            }
        }

        var imported = new List<(string SharedKey, LoadedSource Source, AgendaItem Item, int Index)>();
        foreach (var source in sources.Where(source => sourceFilter == null || source.Source.Id == sourceFilter))
            imported.AddRange(source.Calendar.Overlapping(first, until).Select((item, i) => (
                string.IsNullOrWhiteSpace(item.Uid) ? $"{source.Source.Id:N}/{i}" :
                    $"{item.Uid}/{item.Start.Ticks}/{item.End.Ticks}/{item.AllDay}",
                source, item, i)));
        foreach (var group in imported.GroupBy(x => x.SharedKey, StringComparer.Ordinal))
        {
            var item = group.First().Item;
            var keys = group.SelectMany(x => x.Item.Categories).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (!Visible(keys)) continue;
            string color = group.Select(x => x.Item.EventColorHex).FirstOrDefault(x => x != null) ??
                keys.Select(categories.Color).FirstOrDefault(x => x != null) ??
                group.Select(x => x.Source.Source.ColorHex ?? x.Item.ColorHex).FirstOrDefault(x => x != null) ?? CalendarColor;
            string name = string.Join(" / ", group.Select(x => x.Source.Source.Name).Distinct(StringComparer.Ordinal));
            results.Add(new("source/" + group.Key, item.Title, item.Start, item.End, item.AllDay, color, name,
                CategoryLabel(keys), false, item.IsRepeating));
        }
        return results.OrderByDescending(item => item.AllDay).ThenBy(item => item.Start).ThenBy(item => item.End).ToArray();
    }
}

