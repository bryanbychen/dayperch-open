// SPDX-License-Identifier: Apache-2.0
namespace Dayperch.Core;

/// <summary>Fixed examples anchored to a caller-provided date. No files, network or clock.</summary>
public static class SampleAgenda
{
    private sealed record Example(
        int DayOffset, TimeOnly From, int Minutes, string TitleKey, string LocationKey, bool AllDay = false);

    private static readonly Example[] Examples =
    [
        new(-1, new(16, 00), 45, "Card.Sample.BookClub", "Card.Sample.Library"),
        new(0, new(9, 30), 30, "Card.Sample.Sync", "Card.Sample.RoomA"),
        new(0, new(11, 00), 45, "Card.Sample.Design", "Card.Sample.Online"),
        new(0, new(14, 30), 60, "Card.Sample.Quarter", "Card.Sample.RoomB"),
        new(1, TimeOnly.MinValue, 1440, "Card.Sample.Photo", "Card.Sample.Museum", AllDay: true),
        new(1, new(14, 00), 60, "Card.Sample.Demo", "Card.Sample.Online"),
        new(1, new(23, 30), 60, "Card.Sample.Stars", "Card.Sample.Observatory"),
        new(2, new(19, 00), 90, "Card.Sample.Chamber", "Card.Sample.Hall"),
    ];

    public static IReadOnlyList<AgendaItem> ForDay(DateTime day, DateTime today)
    {
        int anchor = DateOnly.FromDateTime(today).DayNumber;
        var items = new List<AgendaItem>();
        foreach (var example in Examples)
        {
            int ordinal = anchor + example.DayOffset;
            if (ordinal < 0 || ordinal > DateOnly.MaxValue.DayNumber)
                continue;

            var start = DateOnly.FromDayNumber(ordinal).ToDateTime(example.From);
            var duration = TimeSpan.FromMinutes(example.Minutes);
            if (DateTime.MaxValue - start < duration)
                continue;

            var end = start + duration;
            if (start.Date <= day.Date && end > day.Date)
                items.Add(new AgendaItem(L.T(example.TitleKey), L.T(example.LocationKey), start, end, example.AllDay));
        }

        items.Sort((left, right) => left.Start.CompareTo(right.Start));
        return items.AsReadOnly();
    }
}
