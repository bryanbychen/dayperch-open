// SPDX-License-Identifier: Apache-2.0
using Dayperch.Core;

namespace Dayperch.Checks;

internal static class IcsChecks
{
    public static int Run()
    {
        var today = new DateTime(2026, 12, 15);
        int assertions = 0;

        void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException("ICS: " + label);
            assertions++;
        }

        void Reject(string input, string label)
        {
            try { LocalCalendar.Parse(input, today); }
            catch (InvalidDataException) { assertions++; return; }
            throw new InvalidOperationException("ICS: accepted " + label);
        }

        const string header = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Checks//EN\r\n";
        const string footer = "END:VCALENDAR\r\n";

        static string Event(string uid, params string[] properties) =>
            $"BEGIN:VEVENT\r\nUID:{uid}@example.invalid\r\nDTSTAMP:20261201T000000Z\r\n" +
            string.Join("\r\n", properties) + "\r\nEND:VEVENT\r\n";

        LocalCalendar Read(params string[] events) =>
            LocalCalendar.Parse(header + string.Concat(events) + footer, today);

        var first = Event("one", "DTSTART:20261215T093000", "DTEND:20261215T101500",
            "SUMMARY:设计", @" 评审\, Team A", @"LOCATION:东楼\;A");
        var second = Event("two", "DTSTART:20261215T093000", "DTEND:20261215T101500",
            @"SUMMARY:设计评审\, Team A", "LOCATION:西楼");
        var simultaneous = Read(first, second);
        var meetings = simultaneous.ForDay(today);
        Check(simultaneous.Count == 2 && meetings.Count == 2, "keep distinct UIDs at the same time");
        Check(meetings.Select(x => x.Uid).ToHashSet().SetEquals(["one@example.invalid", "two@example.invalid"]),
            "original UIDs preserved for cross-calendar deduplication");
        var anonymous = Read(first.Replace("UID:one@example.invalid\r\n", ""),
            second.Replace("UID:two@example.invalid", "UID:"));
        Check(anonymous.Count == 2 && anonymous.ForDay(today).All(e => e.Uid == null),
            "anonymous entries keep no synthetic UID and remain independent");
        var mixedIds = Read(first, second.Replace("UID:two@example.invalid\r\n", ""));
        Check(mixedIds.ForDay(today).Single(x => x.Location == "东楼;A").Uid == "one@example.invalid" &&
            mixedIds.ForDay(today).Single(x => x.Location == "西楼").Uid == null, "UID presence follows source order");
        var localAnchor = LocalCalendar.Parse(header + Event("local", "DTSTART:20261215T090000",
            "RRULE:FREQ=DAILY;COUNT=2") + footer, DateTime.SpecifyKind(today, DateTimeKind.Local));
        Check(localAnchor.Count == 2 && localAnchor.From.Kind == DateTimeKind.Unspecified &&
            localAnchor.Until.Kind == DateTimeKind.Unspecified, "local DateTime.Today works as a wall-day anchor");
        Check(meetings.All(x => x.Title == "设计评审, Team A"), "Unicode, folding and escaped comma");
        Check(meetings.Any(x => x.Location == "东楼;A"), "escaped semicolon");
        Check(meetings.All(x => x.Start == today.AddMinutes(570) && x.End == today.AddMinutes(615)),
            "floating clock times are preserved");

        var weekly = Read(Event("weekly", "DTSTART:20261216T150000", "DTEND:20261216T153000",
            "SUMMARY:例会", "RRULE:FREQ=WEEKLY;COUNT=3;BYDAY=WE", "EXDATE:20261223T150000"));
        Check(weekly.Count == 2, "EXDATE removes an occurrence after COUNT");
        Check(weekly.NextDate(today) == today.AddDays(1), "first upcoming date");
        Check(weekly.ForDay(today.AddDays(1)).Count == 1, "first weekly occurrence");
        Check(weekly.ForDay(today.AddDays(8)).Count == 0, "excluded Wednesday");
        Check(weekly.ForDay(today.AddDays(15)).Count == 1, "last Wednesday");
        Check(weekly.ForDay(today.AddDays(22)).Count == 0, "no replacement after COUNT");

        var trip = Read(Event("trip", "DTSTART;VALUE=DATE:20261215", "DTEND;VALUE=DATE:20261217",
            "SUMMARY:外出"));
        Check(trip.Count == 1, "a multi-day event is one occurrence");
        Check(trip.ForDay(today).Single().AllDay, "all-day start");
        Check(trip.ForDay(today.AddDays(1)).Single().AllDay, "all-day continuation");
        Check(trip.ForDay(today.AddDays(2)).Count == 0, "exclusive all-day end");

        var late = Read(Event("late", "DTSTART:20261215T233000", "DTEND:20261216T003000",
            "SUMMARY:夜间观测"));
        Check(!late.ForDay(today).Single().AllDay, "timed overnight start");
        Check(late.ForDay(today.AddDays(1)).Single().End == today.AddDays(1).AddMinutes(30),
            "timed overnight continuation");

        var utc = Read(Event("utc", "DTSTART:20261215T201500Z", "DTEND:20261215T204500Z",
            "SUMMARY:UTC call"));
        var instant = new DateTime(2026, 12, 15, 20, 15, 0, DateTimeKind.Utc);
        var localStart = TimeZoneInfo.ConvertTimeFromUtc(instant, TimeZoneInfo.Local);
        var localEnd = TimeZoneInfo.ConvertTimeFromUtc(instant.AddMinutes(30), TimeZoneInfo.Local);
        Check(utc.FirstDate == localStart.Date, "UTC event indexed on its local date");
        var call = utc.ForDay(localStart).Single();
        Check(call.Start == localStart && call.End == localEnd, "UTC start and end become local wall times");
        Check(call.Start.Kind == DateTimeKind.Unspecified && call.End.Kind == DateTimeKind.Unspecified,
            "local display values are not marked as UTC");

        var plain = LocalCalendar.Parse("\uFEFF" + header + Event("point",
            "DTSTART:20261215T000000", "SUMMARY:午夜提醒") + footer, today);
        var point = plain.ForDay(today).Single();
        Check(point.Title == "午夜提醒", "leading UTF-8 BOM and non-ASCII summary");
        Check(!point.AllDay && point.Start == today && point.End == point.Start,
            "timed event without DTEND is a point");
        Check(plain.ForDay(today.AddDays(-1)).Count == 0 && plain.ForDay(today.AddDays(1)).Count == 0,
            "midnight point appears only on its own date");
        Check(plain.UpcomingCount(today) == 1 && plain.Preview(today).Single() == point,
            "midnight point appears in today's preview");

        var holiday = Read(Event("day", "DTSTART;VALUE=DATE:20261215", "SUMMARY:休假"));
        var dayOff = holiday.ForDay(today).Single();
        Check(dayOff.AllDay && dayOff.Start == today && dayOff.End == today.AddDays(1),
            "a DATE without DTEND spans exactly one local date");
        Check(holiday.ForDay(today.AddDays(1)).Count == 0, "implicit all-day end remains exclusive");
        var duration = Read(Event("duration", "DTSTART:20261215T230000", "DURATION:PT1H"));
        Check(duration.ForDay(today).Single().End == today.AddDays(1)
            && duration.ForDay(today.AddDays(1)).Count == 0, "DURATION ending at midnight");

        var mixed = Read(first, Event("cancelled", "DTSTART:20261215T120000",
            "DTEND:20261215T130000", "STATUS:CANCELLED", "SUMMARY:已取消"));
        Check(mixed.Count == 1 && mixed.ForDay(today).Single().Location == "东楼;A",
            "ignore cancelled event but retain its active neighbor");
        var series = Read(
            Event("series", "DTSTART:20261215T150000", "DTEND:20261215T153000",
                "SUMMARY:Series", "RRULE:FREQ=DAILY;COUNT=3"),
            Event("series", "RECURRENCE-ID:20261216T150000", "DTSTART:20261216T150000",
                "DTEND:20261216T153000", "STATUS:CANCELLED", "SUMMARY:Series"));
        Check(series.Count == 2 && series.ForDay(today.AddDays(1)).Count == 0,
            "cancelling one instance removes the original occurrence");
        Check(series.NextDate(today.AddDays(1)) == today.AddDays(2),
            "next date skips the cancelled occurrence");

        var master = Event("repeat", "DTSTART:20261215T140000", "RRULE:FREQ=DAILY;COUNT=3");
        var cancelled = Read(master, Event("repeat", "RECURRENCE-ID:20261216T140000", "STATUS:CANCELLED"));
        Check(cancelled.Count == 2 && cancelled.ForDay(today.AddDays(1)).Count == 0,
            "cancelled exception without DTSTART suppresses its original");
        Check(Read(master, Event("repeat", "SEQUENCE:2", "STATUS:CANCELLED")).Count == 0,
            "newer cancellation supersedes the entire series");
        var moved = Read(master,
            Event("repeat", "RECURRENCE-ID:20261216T140000", "SEQUENCE:2", "DTSTART:20261219T161500", "SUMMARY:Moved"),
            Event("repeat", "RECURRENCE-ID:20261216T140000", "SEQUENCE:1", "DTSTART:20261218T120000"));
        Check(moved.Count == 3 && moved.ForDay(today.AddDays(1)).Count == 0 && moved.ForDay(today.AddDays(3)).Count == 0,
            "moved instances suppress the original and stale exception");
        Check(moved.ForDay(today.AddDays(4)).Single() is { Title: "Moved", Uid: "repeat@example.invalid" },
            "latest revision keeps original UID");

        var rdate = Read(Event("extra", "DTSTART:20240131T090000", "DTEND:20240131T100000",
            "RDATE:20240202T090000,20240203T090000", "EXDATE:20240203T090000"));
        Check(rdate.Count == 2 && rdate.LastDate == new DateTime(2024, 2, 2) &&
            rdate.ForDay(new DateTime(2024, 2, 2)).Single().End.Hour == 10, "RDATE without RRULE, minus EXDATE");
        var varied = Read(Event("period", "DTSTART:20261215T090000", "DURATION:PT1H", "RRULE:FREQ=DAILY;COUNT=2",
            "RDATE;VALUE=PERIOD:20261216T090000/20261216T091500"));
        Check(varied.Count == 2 && varied.ForDay(today.AddDays(1)).Single().End == today.AddDays(1).AddMinutes(555),
            "RDATE period duration wins over coinciding RRULE");
        var longTrip = Read(Event("long", "DTSTART;VALUE=DATE:20211101", "DTEND;VALUE=DATE:20211221"));
        Check(longTrip.Count == 1 && longTrip.FirstDate == longTrip.From &&
            longTrip.ForDay(longTrip.From).Single().Start == new DateTime(2021, 11, 1) &&
            longTrip.LastDate == new DateTime(2021, 12, 20), "long overlapping event retains its actual start and clips display dates");

        static DateTime Local(int month, int day, int hour, int minute) =>
            new DateTime(2026, month, day, hour, minute, 0, DateTimeKind.Utc).ToLocalTime();
        var gap = Read(Event("gap", "DTSTART;TZID=America/New_York:20260307T023000",
            "DURATION:PT15M", "RRULE:FREQ=DAILY;COUNT=3"));
        Check(gap.Count == 3 && gap.Preview(gap.From).Select(x => x.Start)
            .SequenceEqual([Local(3, 7, 7, 30), Local(3, 9, 6, 30), Local(3, 10, 6, 30)]),
            "spring gap does not consume a COUNT slot in New York");
        var overlap = Read(Event("overlap", "DTSTART;TZID=America/New_York:20261031T013000",
            "RRULE:FREQ=DAILY;COUNT=3"));
        Check(overlap.Preview(overlap.From).Select(x => x.Start)
            .SequenceEqual([Local(10, 31, 5, 30), Local(11, 1, 5, 30), Local(11, 2, 6, 30)]),
            "fall overlap uses the first instant of the repeated source wall time");
        var elapsed = Read(Event("elapsed", "DTSTART;TZID=America/New_York:20261101T013000",
            "DURATION:PT1H")).Preview(new DateTime(2026, 10, 28)).Single();
        Check(elapsed.Start == Local(11, 1, 5, 30) && elapsed.End == Local(11, 1, 6, 30),
            "one elapsed hour reaches the second instant of a repeated source wall time");
        var zoned = Read(
            Event("meeting", "DTSTART;TZID=America/New_York:20260307T123000",
                "RRULE:FREQ=DAILY;UNTIL=20260310T163000Z", "EXDATE:20260309T163000Z"),
            Event("meeting", "RECURRENCE-ID:20260308T163000Z", "DTSTART:20260311T130000Z"));
        Check(zoned.Count == 3 && zoned.Preview(zoned.From).Select(x => x.Start)
            .SequenceEqual([Local(3, 7, 17, 30), Local(3, 10, 16, 30), Local(3, 11, 13, 0)]),
            "UTC EXDATE and RECURRENCE-ID match equivalent zoned instants, inclusive UTC UNTIL");
        var zones = Read(Event("travel", "DTSTART;TZID=America/New_York:20260110T090000",
            "DTEND;TZID=America/Los_Angeles:20260110T073000")).Preview(new DateTime(2026, 1, 1)).Single();
        Check(zones.Start == Local(1, 10, 14, 0) && zones.End == Local(1, 10, 15, 30),
            "distinct valid start and end time zones");

        // A yearly ordinal counts weekdays across the year, not within the start month.
        var annual = Read(Event("annual", "DTSTART:20260518T100000",
            "RRULE:FREQ=YEARLY;BYDAY=20MO;COUNT=3", "SUMMARY:Twentieth Monday"));
        Check(annual.Count == 3 && annual.ForDay(new DateTime(2026, 5, 18)).Count == 1
            && annual.ForDay(new DateTime(2027, 5, 17)).Count == 1
            && annual.ForDay(new DateTime(2028, 5, 15)).Count == 1, "yearly ordinal weekday");
        var monthEnd = Read(Event("month-end", "DTSTART:20280131T100000",
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=-1;COUNT=3", "SUMMARY:Month end"));
        Check(monthEnd.Count == 3 && monthEnd.ForDay(new DateTime(2028, 2, 29)).Count == 1
            && monthEnd.LastDate == new DateTime(2028, 3, 31), "month-end recurrence covers leap day");

        var empty = Read();
        Check(empty.Count == 0 && empty.ForDay(today).Count == 0, "intact empty calendar");
        Check(empty.NextDate(today) is null, "no upcoming date");
        Reject("not a calendar", "non-calendar input");
        Reject(header + first, "missing calendar terminator after a complete event");
        Reject(header + "BEGIN:VEVENT\r\nUID:unfinished\r\n", "truncated event");
        Reject(header + Event("no-start", "SUMMARY:Missing start") + footer, "missing DTSTART");
        Reject(header + footer + header + footer, "multiple calendars");
        Reject(header + Event("bad", "DTSTART:20261215T120000", "SUMMARY:A\0B") + footer, "embedded NUL");

        const string start = "DTSTART:20261215T120000";
        foreach (string invalid in new[] { "COUNT=2", "FREQ=DAILY;COUNT=2;COUNT=3", "FREQ=DAILY;INTERVAL=1=2",
            "FREQ=DAILY;WKST=", "FREQ=DAILY;;COUNT=1", "FREQ=DAILY;=MO", "FREQ=DAILY;" })
            Reject(header + Event("syntax", start, "RRULE:" + invalid) + footer, "invalid RRULE field structure " + invalid);
        Check(Read(Event("order", start, "RRULE:COUNT=2;FREQ=DAILY")).Count == 2, "rule fields may be supplied in either order");
        Reject(header + Event("unsupported", start, "RRULE:FREQ=DAILY;RSCALE=HEBREW") + footer,
            "unsupported calendar scale");
        Reject(header + Event("range", start, "RECURRENCE-ID;RANGE=THISANDFUTURE:20261216T120000") + footer,
            "unsupported future-range edit");
        Reject(header + Event("twice", start, "RRULE:FREQ=DAILY;COUNT=2", "RRULE:FREQ=MONTHLY;COUNT=1") + footer,
            "multiple recurrence rules on one event");
        Reject(header + Event("both", start, "RRULE:FREQ=DAILY;COUNT=2;UNTIL=20261220T120000") + footer,
            "simultaneous COUNT and UNTIL");
        Reject(header + Event("unknown", "DTSTART;TZID=Invalid/Zone:20261215T120000") + footer,
            "unknown TZID");
        var exact = Read(Event("limit", start, "SUMMARY:" + new string('字', 2048)));
        Check(exact.ForDay(today).Single().Title.Length == 2048, "title at supported length");
        foreach (var field in new[] { "SUMMARY", "LOCATION" })
            Reject(header + Event("too-long", start, field + ":" + new string('字', 2049)) + footer,
                "oversized " + field);
        Reject(header + Event("field", start, "DESCRIPTION:" + new string('x', 65536)) + footer,
            "oversized unfolded property");
        // Each line stays below the property limit. Only its UTF-8 byte count exceeds 4 MiB.
        var padding = "X-PADDING:" + new string('字', 21000) + "\r\n";
        var oversizedFile = header + string.Concat(Enumerable.Repeat(padding, 67)) + footer;
        Reject(oversizedFile, "UTF-8 file above byte limit");
        foreach (var frequency in new[] { "SECONDLY", "MINUTELY", "HOURLY" })
            Reject(header + Event("freq", start, $"RRULE:FREQ={frequency};COUNT=2") + footer,
                "unsupported recurrence " + frequency);
        Reject(header + Event("folded", start, "RRULE:FREQ=MINU", "\tTELY;COUNT=2") + footer,
            "folded high-frequency recurrence");
        Reject(header + Event("rule", start, "RRULE:FREQ=DAILY;COUNT=2;BYMONTHDAY="
            + string.Join(",", Enumerable.Repeat("15", 350))) + footer, "overlong recurrence");
        return assertions;
    }
}
