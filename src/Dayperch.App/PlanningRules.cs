// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;

namespace Dayperch.App;

internal static class PlanningRules
{
    internal sealed record Busy(DateTime Start, DateTime End, bool AllDay = false, bool AllowBuffer = true);
    internal sealed record Carry(Guid Id, bool Done, DateTime Start, DateTime End, DateTime? Deadline);

    internal static CalendarSlot[] Free(DateTime day, TimeSpan opens, TimeSpan closes,
        IEnumerable<Busy> events, TimeSpan buffer)
    {
        if (opens < TimeSpan.Zero || closes > TimeSpan.FromDays(1) || opens >= closes)
            return [];
        var first = day.Date + opens;
        var last = day.Date + closes;
        var pad = Math.Clamp(buffer.Ticks, 0, TimeSpan.FromHours(2).Ticks);
        var busy = events.Where(x => x.Start < x.End)
            .Select(x => (
                Start: new DateTime(Math.Max(first.Ticks, x.Start.Ticks - ((x.AllDay || !x.AllowBuffer) ? 0 : pad)), first.Kind),
                End: new DateTime(Math.Min(last.Ticks, x.End.Ticks + ((x.AllDay || !x.AllowBuffer) ? 0 : pad)), last.Kind)))
            .Where(x => x.Start < x.End).OrderBy(x => x.Start);
        List<CalendarSlot> free = [];
        var cursor = first;
        foreach (var slot in busy)
        {
            if (slot.Start > cursor) free.Add(new(cursor, slot.Start));
            if (slot.End > cursor) cursor = slot.End;
        }
        if (cursor < last) free.Add(new(cursor, last));
        return [.. free];
    }

    internal static CalendarSlot[] Fitting(IEnumerable<CalendarSlot> free, DateTime after, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero) return [];
        return free.Select(slot => slot.Start < after ? slot with { Start = after } : slot)
            .Where(slot => slot.End - slot.Start >= duration).ToArray();
    }

    internal static Carry[] NonConflicting(IEnumerable<Carry> proposals, IReadOnlyList<CalendarSlot> free)
    {
        List<Carry> accepted = [];
        foreach (var proposal in proposals.OrderBy(x => x.Start).ThenBy(x => x.Id))
            if (!proposal.Done && proposal.End > proposal.Start &&
                free.Any(slot => proposal.Start >= slot.Start && proposal.End <= slot.End) &&
                !accepted.Any(x => x.Start < proposal.End && proposal.Start < x.End))
                accepted.Add(proposal);
        return [.. accepted];
    }

    internal static bool SelectionCurrent<T>(IReadOnlyCollection<T> chosen, IReadOnlyCollection<T> current) =>
        chosen.Count > 0 && chosen.Distinct().Count() == chosen.Count && chosen.All(current.Contains);

    // No mutation: the caller previews selected unfinished tasks before applying.
    internal static Carry[] ProposeCarry(DateTime day, IEnumerable<Carry> tasks, ISet<DayOfWeek> workingDays)
    {
        if (workingDays.Count == 0 || day.Date >= DateTime.MaxValue.Date.AddDays(-7)) return [];
        var next = day.Date.AddDays(1);
        while (!workingDays.Contains(next.DayOfWeek)) next = next.AddDays(1);
        var shift = next - day.Date;
        return tasks.Where(x => !x.Done && x.Start.Date == day.Date && x.End > x.Start &&
                x.End.Ticks <= DateTime.MaxValue.Ticks - shift.Ticks)
            .Select(x => x with { Start = x.Start + shift, End = x.End + shift }).ToArray();
    }

    internal static void Verify(Action<bool, string> require)
    {
        var date = new DateTime(2030, 7, 5);
        var first = new Busy(date.AddHours(10), date.AddHours(11));
        var second = new Busy(date.AddHours(10.5), date.AddHours(12));
        var free = Free(date, TimeSpan.FromHours(9), TimeSpan.FromHours(18), [second, first], TimeSpan.Zero);
        require(free.SequenceEqual(new CalendarSlot[] { new(date.AddHours(9), date.AddHours(10)),
            new(date.AddHours(12), date.AddHours(18)) }), "planning unions overlapping events without double counting");
        var padded = Free(date, TimeSpan.FromHours(9), TimeSpan.FromHours(18), [first, second], TimeSpan.FromMinutes(15));
        require(padded[0].End == date.AddHours(9.75) && padded[1].Start == date.AddHours(12.25) &&
            first.Start == date.AddHours(10), "meeting buffers change gaps without changing source events");
        require(Free(date, TimeSpan.FromHours(9), TimeSpan.FromHours(18), [new(date, date.AddDays(1), true)],
            TimeSpan.FromMinutes(15)).Length == 0, "all-day busy blocks the day");
        var block = new Busy(date.AddHours(14), date.AddHours(14.5), AllowBuffer: false);
        var normal = Free(date, TimeSpan.FromHours(9), TimeSpan.FromHours(18), [first, second, block], TimeSpan.Zero);
        var withBuffer = Free(date, TimeSpan.FromHours(9), TimeSpan.FromHours(18), [first, second, block], TimeSpan.FromMinutes(15));
        var from = date.AddHours(9.5);
        var length = TimeSpan.FromMinutes(30);
        require(Fitting(normal, from, length).FirstOrDefault() == new CalendarSlot(from, date.AddHours(10)) &&
            Fitting(withBuffer, from, length).FirstOrDefault() == new CalendarSlot(date.AddHours(12.25), date.AddHours(14)) &&
            Fitting(withBuffer, date.AddHours(17.75), length).Length == 0,
            "free slot request finds first 30 minute gap and avoids padding focus blocks");
        var task = new Carry(Guid.NewGuid(), false, date.AddHours(14), date.AddHours(15), date.AddDays(1));
        var shifts = ProposeCarry(date, [task, task with { Done = true }],
            new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Friday });
        require(shifts is [var shifted] && shifted.Id == task.Id && shifted.Start == date.AddDays(3).AddHours(14) &&
            shifted.End == date.AddDays(3).AddHours(15) && shifted.Deadline == task.Deadline,
            "carry keeps identity and deadline and skips closed days");
        var final = shifts.SingleOrDefault();
        if (final is not null)
        {
            var collision = final with { Id = Guid.Empty, Start = final.Start.AddMinutes(15) };
            require(NonConflicting([collision, final, final with { Done = true }],
                [new(final.Start, final.End)]).SequenceEqual(new[] { final }) &&
                NonConflicting([final], [new(final.Start.AddMinutes(15), final.End)]).Length == 0,
                "rollover omits completed or overlapping work without moving meetings");
            require(SelectionCurrent(new[] { final }, new[] { final }) &&
                !SelectionCurrent(new[] { final }, new[] { final with { End = final.End.AddMinutes(5) } }) &&
                !SelectionCurrent(new[] { final, final }, new[] { final }) && !SelectionCurrent(Array.Empty<Carry>(), new[] { final }),
                "rollover rejects stale, repeated, and empty apply selections");
        }
    }
}
