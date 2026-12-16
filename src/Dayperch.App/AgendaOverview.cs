// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using Dayperch.Core;

namespace Dayperch.App;

internal static class AgendaOverview
{
    internal sealed record Row(DateTime Day, string Title, DateTime Start, DateTime End, bool AllDay, bool Task, string Source, string? Note = null);
    internal static Row[] List(IEnumerable<LoadedSource> sourceList, PlanEntry[] plans, CategoryMap categories, DateTime today, int days)
    {
        if (days is not (7 or 14 or 31)) throw new ArgumentOutOfRangeException(nameof(days));
        var sources = sourceList.ToArray();
        var rows = new List<Row>();
        var until = today.Date.AddDays(days);
        foreach (var task in plans.Where(p => p.IsTask && !p.Done && categories.Visible(p.Category)))
        {
            var blocks = TaskSchedule.Blocks(task).Where(work => work.Start < until && work.End > today.Date).ToArray();
            if (blocks.FirstOrDefault() is { } slot)
            {
                string due = L.T("TaskInbox.DueOnly", TaskScheduleDefaults.Due(task));
                if (blocks.Length > 1) due = L.T("TaskBlocks.MoreToday", due, blocks.Length - 1);
                rows.Add(new(slot.Start.Date < today.Date ? today.Date : slot.Start.Date, task.Title, slot.Start, slot.End,
                    false, true, due));
            }
            else if (task.Day.Date >= today.Date && task.Day.Date < until)
            {
                var due = task.Day.Date + task.Time.GetValueOrDefault();
                rows.Add(new(task.Day.Date, task.Title, due, due, task.Time == null, true, ""));
            }
        }
        var local = plans.Where(p => !p.IsTask && categories.Visible(p.Category)).ToArray();
        for (int offset = 0; offset < days; offset++)
        {
            var day = today.Date.AddDays(offset);
            foreach (var row in Occurrences.ForDay(sources, day, categories))
                rows.Add(new(day, row.Item.Title, row.Item.Start, row.Item.End, row.Item.AllDay, false, row.Sources));
            foreach (var plan in local)
                foreach (var slot in CalendarRecurrence.OnDay(plan, day))
                    rows.Add(new(day, plan.Title, slot.Start, slot.End, slot.AllDay, false, "", plan.LocalNote));

        }
        return rows.OrderBy(row => row.Day).ThenByDescending(row => row.AllDay)
            .ThenBy(row => row.Start).ThenBy(row => row.Task).ToArray();
    }

    internal static Row? Next(IEnumerable<Row> rows, DateTime now) =>
        rows.Where(r => !r.AllDay && !r.Task && r.Start > now).OrderBy(r => r.Start).FirstOrDefault();

    internal static int MinutesRemaining(DateTime start, DateTime now) =>
        Math.Max(0, (int)Math.Ceiling((start - now).TotalMinutes));
}
