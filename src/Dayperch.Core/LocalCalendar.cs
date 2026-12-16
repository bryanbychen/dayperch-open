// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using System.Text;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Evaluation;

namespace Dayperch.Core;

/// <summary>Read-only display snapshot. All conversions and recurrence expansion run before commit.</summary>
public sealed class LocalCalendar
{
    public const int MaxBytes = 4 * 1024 * 1024;
    private readonly AgendaItem[] _items;
    private readonly Dictionary<DateTime, List<AgendaItem>> _byDay = [];
    public IEnumerable<string> Categories => _items.SelectMany(x => x.Categories).Distinct(StringComparer.OrdinalIgnoreCase);
    public IEnumerable<DateTime> Dates => _byDay.Keys;
    public int Count => _items.Length;
    public DateTime? FirstDate => _byDay.Keys.Cast<DateTime?>().Min();
    public DateTime From { get; }
    public DateTime Until { get; }

    private LocalCalendar(List<AgendaItem> items, DateTime from, DateTime until)
    {
        From = from;
        Until = until;
        _items = items.OrderBy(e => e.Start).ThenBy(e => e.Title).ToArray();
        int indexed = 0;
        foreach (var item in _items)
        {
            var first = item.Start.Date < from ? from : item.Start.Date;
            for (var d = first; d < until && (d < item.End || d == item.Start.Date); d = d.AddDays(1))
            {
                if (++indexed > 60000) throw new InvalidDataException(L.T("Import.ManyDays"));
                if (!_byDay.TryGetValue(d, out var list)) _byDay[d] = list = [];
                list.Add(item);
            }
        }
    }

    // A translated placeholder belongs to the current view, not to the stored event.
    private static AgendaItem Display(AgendaItem item) =>
        item.Title.Length == 0 ? item with { Title = L.T("Import.Untitled") } : item;

    public IReadOnlyList<AgendaItem> ForDay(DateTime day)
    {
        if (!_byDay.TryGetValue(day.Date, out var list)) return Array.Empty<AgendaItem>();
        return list.Exists(item => item.Title.Length == 0) ? list.Select(Display).ToArray() : list.AsReadOnly();
    }

    public IEnumerable<AgendaItem> Overlapping(DateTime first, DateTime until) =>
        _items.Where(item => item.Start < until && (item.End > first || item.End == item.Start && item.Start >= first)).Select(Display);

    public DateTime? NextDate(DateTime today) => _byDay.Keys.Where(x => x >= today.Date).Cast<DateTime?>().Min();
    public DateTime? LastDate => _byDay.Keys.Cast<DateTime?>().Max();
    public int UpcomingCount(DateTime day) =>
        _items.Count(e => e.Start < day.Date.AddDays(30) && (e.Start >= day.Date || e.End > day.Date));
    public IEnumerable<AgendaItem> Preview(DateTime day) =>
        _items.Where(e => e.Start >= day.Date || e.End > day.Date).Take(3).Select(Display);

    // A bounded, display-only snapshot from an already validated provider; not an ICS source.
    public static LocalCalendar FromTimedDisplay(IEnumerable<AgendaItem> items, DateTime today)
    {
        var from = today.Date.AddYears(-5);
        var until = today.Date.AddYears(3).AddDays(1);
        var display = items.Where(x => !x.AllDay && x.Start < x.End && x.End > from && x.Start < until &&
            x.End - x.Start <= TimeSpan.FromDays(7)).Take(5000).ToList();
        return new LocalCalendar(display, from, until);
    }

    public static LocalCalendar Parse(string text, DateTime today)
    {
        if (string.IsNullOrWhiteSpace(text) || Encoding.UTF8.GetByteCount(text) > MaxBytes)
            throw new InvalidDataException(L.T("Import.Size"));
        text = text.TrimStart('\uFEFF').Trim();
        var suppliedIds = CheckStructure(text);
        var anchor = DateTime.SpecifyKind(today.Date, DateTimeKind.Unspecified);
        var from = anchor.AddYears(-5);
        var until = anchor.AddYears(3).AddDays(1);
        var clock = Stopwatch.StartNew();
        try
        {
            var calendar = Calendar.Load(text) ?? throw new InvalidDataException(L.T("Import.Unreadable"));
            if (calendar.Events.Count != suppliedIds.Count)
                throw new InvalidDataException(L.T("Import.Incomplete"));
            var items = new List<AgendaItem>();
            if (string.Equals(calendar.Method, "CANCEL", StringComparison.OrdinalIgnoreCase))
                return new LocalCalendar(items, from, until);
            int examined = 0;
            foreach (var (ev, uid, replaced) in ResolveVersions(calendar, suppliedIds))
            {
                if (ev.DtStart == null) throw new InvalidDataException(L.T("Import.NoStart"));
                var title = Clean(ev.Summary);
                var location = Clean(ev.Location);
                var categories = ev.Categories.Select(x => x.Trim()).Where(x => x.Length is > 0 and <= 100)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Take(24).ToArray();
                var duration = ev.EffectiveDuration;
                bool repeating = ev.RecurrenceIdentifier != null || ev.RecurrenceRule != null || ev.RecurrenceDates.GetAllDates().Any();
                var excluded = ev.ExceptionDates.GetAllDates().Select(Key).ToHashSet();
                var seen = new HashSet<Stamp>();
                foreach (var period in Periods(ev, from, until))
                {
                    if (++examined > 180000 || clock.Elapsed > TimeSpan.FromSeconds(8))
                        throw new InvalidDataException(L.T("Import.ManyOccurrences"));
                    var when = period.StartTime;
                    var key = Key(when);
                    if (!seen.Add(key) || replaced?.Contains(key) == true || excluded.Contains(key) ||
                        excluded.Contains(new Stamp(when.Value.Date, false, false))) continue;
                    var start = Wall(when);
                    if (start >= until) continue;
                    var end = period.EndTime is { } finish ? Wall(finish) : EndWall(when, period.Duration ?? duration);
                    if (end < start) throw new InvalidDataException(L.T("Import.InvalidEnd"));
                    if (start < from && end <= from) continue;
                    if (items.Count >= 18000) throw new InvalidDataException(L.T("Import.ManyOccurrences"));
                    items.Add(new(title, location, start, end, !when.HasTime)
                    {
                        Uid = uid, Categories = categories,
                        IsRepeating = repeating
                    });
                }
            }
            return new LocalCalendar(items, from, until);
        }
        catch (Exception ex) when (ex is not (InvalidDataException or OutOfMemoryException))
        {
            throw new InvalidDataException(L.T("Import.Parsing"), ex);
        }
    }

    // A date, a floating wall time and an instant are different recurrence identities.
    // Absolute identifiers in UTC and a named zone match when they denote the same instant.
    private readonly record struct Stamp(DateTime Value, bool Timed, bool Absolute);
    private static Stamp Key(CalDateTime time) => time.HasTime && !time.IsFloating
        ? new(time.AsUtc, true, true) : new(time.Value, time.HasTime, false);

    private static IEnumerable<(CalendarEvent Event, string? Id, HashSet<Stamp>? Replaced)> ResolveVersions(
        Calendar calendar, List<bool> suppliedIds)
    {
        // Ical.Net assigns a random UID when a component lacks one. Keep anonymous events independent
        // and never publish that synthetic identifier to the cross-calendar deduplication layer.
        var groups = calendar.Events.Select((ev, i) => (Event: ev, Id: suppliedIds[i] ? ev.Uid : null, Index: i))
            .GroupBy(row => (row.Id, Anonymous: row.Id == null ? row.Index : -1));
        foreach (var group in groups)
        {
            string? id = group.Key.Id;
            CalendarEvent? master = null;
            var changes = new Dictionary<Stamp, CalendarEvent>();
            foreach (var row in group.OrderBy(row => row.Event.Sequence).ThenBy(row => row.Event.DtStamp?.AsUtc))
            {
                var ev = row.Event;
                if (ev.RecurrenceIdentifier is not { } change) master = ev;
                else
                {
                    if (id == null) throw new InvalidDataException(L.T("Recurrence.Identity"));
                    if (change.Range != RecurrenceRange.ThisInstance)
                        throw new InvalidDataException(L.T("Recurrence.Range"));
                    changes[Key(change.StartTime)] = ev;
                }
            }
            if (master != null)
            {
                if (IsCancelled(master)) continue;
                yield return (master, id, changes.Keys.ToHashSet());
            }
            foreach (var change in changes.Values)
                if (!IsCancelled(change)) yield return (change, id, null);
        }
    }

    private static IEnumerable<Period> Periods(CalendarEvent ev, DateTime from, DateTime until)
    {
        // Prefer a supplied per-instance duration if RDATE and RRULE both select the same start.
        foreach (var period in ev.RecurrenceDates.GetAllPeriods()) yield return period;
        foreach (var extra in ev.RecurrenceDates.GetAllDates()) yield return new Period(extra);
        var start = ev.DtStart!;
        if (ev.RecurrenceRule is not { } rule)
        {
            yield return new Period(start);
            yield break;
        }
        if (rule.Count is <= 0 || (rule.Count != null && rule.Until != null) || rule.Interval < 1)
            throw new InvalidDataException(L.T("Recurrence.Rule"));
        long combinations = (long)Math.Max(1, rule.ByHour.Count) * Math.Max(1, rule.ByMinute.Count) *
            Math.Max(1, rule.BySecond.Count);
        if (combinations > 128) throw new InvalidDataException(L.T("Recurrence.Complexity"));

        // Generate the source's wall times before assigning TZID. Ical.Net otherwise shifts
        // nonexistent times forward and consumes COUNT (RFC 5545 §3.3.10).
        var zoned = start.HasTime && !start.IsFloating && !start.IsUtc;
        var pattern = new RecurrenceRule();
        pattern.CopyFrom(rule);
        var seed = zoned ? start.ToTimeZone(null) : start;
        if (zoned)
        {
            pattern.Count = null;
            pattern.Until = rule.Until?.ToTimeZone(start.TzId).ToTimeZone(null);
        }
        var duration = ev.EffectiveDuration.ToTimeSpanUnspecified();
        var earliest = from.AddDays(-2);
        var lower = rule.Count != null || duration.Ticks >= earliest.Ticks ? null :
            new CalDateTime(earliest - duration, seed.TzId, seed.HasTime);
        var options = new EvaluationOptions { MaxUnmatchedIncrementsLimit = 4096 };
        var evaluator = new RecurrencePatternEvaluator(pattern);
        int accepted = 0;
        foreach (var candidate in evaluator.Evaluate(seed, lower, options))
        {
            var wall = candidate.StartTime;
            if (wall.Value >= until.AddDays(2)) yield break;
            var actual = zoned ? wall.ToTimeZone(start.TzId) : wall;
            if (zoned && wall.Value != actual.Value && wall.Value != seed.Value) continue;
            if (zoned && rule.Until is { IsUtc: true } limit && actual.AsUtc > limit.AsUtc) yield break;
            yield return new Period(actual);
            if (++accepted == rule.Count) yield break;
        }
    }

    private static bool IsCancelled(CalendarEvent ev) =>
        string.Equals(ev.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase);

    private static DateTime Wall(CalDateTime time) => DateTime.SpecifyKind(
        time.IsFloating || !time.HasTime ? time.Value : time.AsUtc.ToLocalTime(), DateTimeKind.Unspecified);

    private static DateTime EndWall(CalDateTime start, Duration duration)
    {
        if (start.IsFloating || !start.HasTime || !duration.HasTime) return Wall(start.Add(duration));
        // Days are nominal. Add elapsed hours in UTC to preserve the second instant in a DST fold.
        if (duration.HasDate) start = start.Add(new Duration(duration.Weeks, duration.Days));
        var elapsed = new TimeSpan(duration.Hours ?? 0, duration.Minutes ?? 0, duration.Seconds ?? 0);
        return DateTime.SpecifyKind(start.AsUtc.Add(elapsed).ToLocalTime(), DateTimeKind.Unspecified);
    }

    private static string Clean(string? value)
    {
        var s = (value ?? "").Replace('\r',' ').Replace('\n',' ').Trim();
        if (s.Length > 2048) throw new InvalidDataException(L.T("Import.TooLong"));
        return s;
    }

    private static List<bool> CheckStructure(string text)
    {
        if (!text.StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase) ||
            !text.EndsWith("END:VCALENDAR", StringComparison.OrdinalIgnoreCase) || text.Contains('\0'))
            throw new InvalidDataException(L.T("Import.Incomplete"));
        int calendars = 0, events = 0;
        var suppliedIds = new List<bool>();
        bool sawRule = false;
        var blocks = new Stack<string>();
        var flat = text.Replace("\r\n", "\n").Replace('\r','\n').Replace("\n ", "").Replace("\n\t", "");
        using var lines = new StringReader(flat);
        while (lines.ReadLine() is { } raw)
        {
            if (raw.Length > 65536) throw new InvalidDataException(L.T("Import.FieldLength"));
            var line = raw.Trim().ToUpperInvariant();
            if (line.StartsWith("BEGIN:"))
            {
                blocks.Push(line[6..]);
                if (blocks.Count > 16 || (line == "BEGIN:VEVENT" && ++events > 3000))
                    throw new InvalidDataException(L.T("Import.Depth"));
                if (line == "BEGIN:VCALENDAR") calendars++;
                if (line == "BEGIN:VEVENT")
                {
                    suppliedIds.Add(false);
                    sawRule = false;
                }
            }
            else if (line.StartsWith("END:") && (!blocks.TryPop(out var name) || name != line[4..]))
                throw new InvalidDataException(L.T("Import.Mismatched"));
            if (line.StartsWith("RRULE:") && (line.Contains("FREQ=SECONDLY") || line.Contains("FREQ=MINUTELY") ||
                line.Contains("FREQ=HOURLY") || line.Length > 1024))
                throw new InvalidDataException(L.T("Import.Unsupported"));
            if (!blocks.TryPeek(out var block) || block != "VEVENT") continue;
            if (line.StartsWith("UID:") || line.StartsWith("UID;"))
            {
                if (suppliedIds[^1]) throw new InvalidDataException(L.T("Recurrence.Identity"));
                int colon = line.IndexOf(':');
                suppliedIds[^1] = colon >= 0 && colon < line.Length - 1;
            }
            if (line.StartsWith("EXRULE:") || line.StartsWith("RRULE;"))
                throw new InvalidDataException(L.T("Recurrence.Rule"));
            if (line.StartsWith("RRULE:"))
            {
                if (sawRule) throw new InvalidDataException(L.T("Recurrence.Rule"));
                sawRule = true;
                if (!AcceptsRule(line.AsSpan(6))) throw new InvalidDataException(L.T("Recurrence.Rule"));
            }
        }
        if (calendars != 1 || blocks.Count != 0)
            throw new InvalidDataException(L.T("Import.SingleFile"));
        return suppliedIds;
    }

    // RFC 5545 §3.3.10. Check field structure and the supported subset before expansion.
    // Each standard key gets one bit so duplicate keys require no allocations.
    private static bool AcceptsRule(ReadOnlySpan<char> text)
    {
        const int freq = 1, until = 2, count = 4;
        int seen = 0;
        Span<Range> parts = stackalloc Range[3];
        foreach (Range range in text.Split(';'))
        {
            var field = text[range];
            if (field.Split(parts, '=') != 2) return false;
            var value = field[parts[1]];
            if (value.IsEmpty) return false;
            int flag = field[parts[0]] switch
            {
                "FREQ" => freq,
                "UNTIL" => until,
                "COUNT" => count,
                "INTERVAL" => 1 << 3,
                "WKST" => 1 << 4,
                "BYSECOND" => 1 << 5,
                "BYMINUTE" => 1 << 6,
                "BYHOUR" => 1 << 7,
                "BYDAY" => 1 << 8,
                "BYMONTHDAY" => 1 << 9,
                "BYYEARDAY" => 1 << 10,
                "BYWEEKNO" => 1 << 11,
                "BYMONTH" => 1 << 12,
                "BYSETPOS" => 1 << 13,
                _ => 0
            };
            if (flag == 0 || (seen & flag) != 0) return false;
            if (flag == freq && value is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY")) return false;
            seen |= flag;
        }
        return (seen & freq) != 0 && (seen & (until | count)) != (until | count);
    }
}
