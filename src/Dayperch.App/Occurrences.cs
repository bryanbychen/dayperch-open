// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using Dayperch.Core;

namespace Dayperch.App;

internal sealed record Occurrence(string Key, string Sources, AgendaItem Item);

internal static class Occurrences
{
    internal static IEnumerable<Occurrence> ForDay(IEnumerable<LoadedSource> sources, DateTime day,
        CategoryMap? categories = null) =>
        sources.SelectMany(s => s.Calendar.ForDay(day).Select((item, index) => (
            Key: Identity(item, s.Source.Id, index), Source: s.Source, Item: item)))
            .GroupBy(x => x.Key, StringComparer.Ordinal)
            .Select(group =>
            {
                var (key, source, item) = group.First();
                if (group.Count() == 1)
                    return new Occurrence(key, source.Name, source.ColorHex == null ? item : item with { ColorHex = source.ColorHex });
                // A shared occurrence can have different categories on each calendar.
                // Merge before filtering so a second copy cannot bypass a hidden category.
                var merged = item with
                {
                    ColorHex = group.Select(x => x.Source.ColorHex).FirstOrDefault(color => color != null),
                    Categories = group.SelectMany(x => x.Item.Categories).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                };
                return new Occurrence(key, string.Join(" · ", group.Select(x => x.Source.Name).Distinct()), merged);
            })
            .Where(row => categories?.Visible(row.Item) != false)
            .OrderByDescending(x => x.Item.AllDay).ThenBy(x => x.Item.Start);

    private static string Identity(AgendaItem item, Guid id, int index)
    {
        string key = string.IsNullOrWhiteSpace(item.Uid) ? $"anonymous/{id:N}/{index}" : "uid/" + item.Uid;
        return FormattableString.Invariant($"{key}/{item.Start.Ticks}/{(item.AllDay ? 1 : 0)}");
    }

    internal static ReminderCandidate[] Candidates(IEnumerable<LoadedSource> sources, PlanEntry[] entries, DateTime today,
        CategoryMap? categories = null)
    {
        List<ReminderCandidate> result = [];
        for (int offset = -1; offset <= 1; offset++)
        {
            var day = today.Date.AddDays(offset);
            foreach (var row in ForDay(sources, day, categories))
            {
                var item = row.Item;
                if (item.Start.Date != day) continue;
                result.Add(new ReminderCandidate(row.Key, item.AllDay ? day.AddHours(9) : item.Start));
            }
        }
        foreach (var entry in entries)
        {
            if (entry.Done || categories?.Visible(entry.Category) == false) continue;
            foreach (var slot in CalendarRecurrence.Between(entry, today.Date.AddDays(-1), today.Date.AddDays(2)))
            {
                if (slot.Start.Date < today.Date.AddDays(-1)) continue;
                var start = slot.AllDay ? slot.Start.Date.AddHours(9) : slot.Start;
                result.Add(new ReminderCandidate(FormattableString.Invariant($"plan/{entry.Id:N}/{start.Ticks}"), start));
            }
        }
        return result.ToArray();
    }
}
