// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dayperch.Core;

namespace Dayperch.App;

internal static class ReminderChecks
{
    private static void CheckFilters(Action<bool, string> require)
    {
        var day = new DateTime(2026, 12, 16);
        LoadedSource Calendar(string name, string tag, string? color)
        {
            string text = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Filters//EN\r\n" +
                "BEGIN:VEVENT\r\nUID:meeting\r\nDTSTAMP:20261201T000000Z\r\nDTSTART:20261216T100000\r\n" +
                $"SUMMARY:Review\r\nCATEGORIES:{tag}\r\nEND:VEVENT\r\nEND:VCALENDAR";
            return new LoadedSource(new CalendarSource(Guid.NewGuid(), name, null, text, ColorHex: color),
                LocalCalendar.Parse(text, day));
        }
        var a = Calendar("Alpha", "Team", null);
        var b = Calendar("Beta", "team,Lab", "#215EAB");
        var merged = Occurrences.ForDay([a, b], day).Single().Item;
        require(merged.ColorHex == "#215EAB" && merged.Categories.SequenceEqual(new[] { "Team", "Lab" }) &&
            Occurrences.ForDay([b], day).Single().Item.ColorHex == "#215EAB" &&
            a.Calendar.ForDay(day).Single().Categories.Single() == "Team" && b.Calendar.ForDay(day).Single().ColorHex == null,
            "merged sources use the first available calendar color and deduplicate categories without modifying caches");
        var rules = new CategoryMap();
        rules.Set("lab", true, "#224422");
        require(rules.Color(merged) == "#224422" && Occurrences.Candidates([a, b], [], day, rules).Length == 1,
            "a shared event takes the matching category color with one reminder");
        var task = new PlanEntry(Guid.NewGuid(), day, "Task", null, true, false, Category: "Lab");
        var visit = new PlanEntry(Guid.NewGuid(), day, "Visit", TimeSpan.FromHours(7), false, false,
            day.AddDays(1).AddHours(8), "LAB");
        var plain = task with { Id = Guid.NewGuid(), Category = "" };
        rules.Set("lab", false, null);
        require(!Occurrences.ForDay([a, b], day, rules).Any() && Occurrences.ForDay([a], day, rules).Count() == 1 &&
            Occurrences.Candidates([a, b], [task, visit, plain], day, rules)
                .SequenceEqual(Occurrences.Candidates([], [plain], day)) &&
            !PersonalAgenda.HasEvents([visit, task], day, true, rules) &&
            PersonalAgenda.ForDay([visit], day.AddDays(1), rules).Length == 0,
            "hiding a merged category suppresses date marks, ongoing events and reminders while keeping untagged tasks");
    }

    internal static void Run(string root, Action<bool, string> require)
    {
        CheckFilters(require);
        string folder = Path.Combine(Path.GetFullPath(root), $"reminders-{Guid.NewGuid():N}");
        string file = Path.Combine(folder, "reminders.dpapi");
        var now = new DateTime(2026, 12, 16, 8, 50, 0);
        const string secret = "Synthetic-Private-Marker-48269";
        var primary = new ReminderCandidate(secret, now.AddMinutes(10));
        var second = new ReminderCandidate("second", primary.StartsAt);
        var engine = new ReminderEngine(folder);

        static bool Rejected(Action action)
        {
            try { action(); return false; }
            catch (InvalidDataException e)
            {
                return e.InnerException == null && e.Message == "Reminder storage unavailable.";
            }
        }

        try
        {
            require(engine.Poll(now.AddTicks(-1), 10, [primary]).Length == 0 && !Directory.Exists(folder),
                "early polling does not create a reminder file");
            engine.Snooze(now, [second]);
            require(!Directory.Exists(folder), "a never-delivered occurrence cannot be snoozed");
            var first = engine.Poll(now, 10, [primary, primary, second]);
            require(first.SequenceEqual(new[] { primary, second }) && File.Exists(file),
                "coincident items are delivered once each and persisted before returning");
            byte[] bytes = File.ReadAllBytes(file);
            require(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(secret)) < 0 &&
                Directory.GetFileSystemEntries(folder).Length == 1, "the reminder file has no clear ID or temporary sibling");
            var plain = ProtectedData.Unprotect(bytes, "Dayperch.Reminders"u8.ToArray(), DataProtectionScope.CurrentUser);
            try
            {
                using var document = JsonDocument.Parse(plain);
                var records = document.RootElement.GetProperty("Entries");
                require(plain.AsSpan().IndexOf(Encoding.UTF8.GetBytes(secret)) < 0 &&
                    records.EnumerateObject().Count() == 2 &&
                    records.EnumerateObject().All(entry => entry.Name.Length == 64 &&
                        entry.Value.EnumerateObject().All(field => field.Name is "Sent" or "Snooze")),
                    "even decrypted records contain only identity hashes and timestamps");
            }
            finally { CryptographicOperations.ZeroMemory(plain); }

            var restarted = new ReminderEngine(folder);
            require(restarted.Poll(now, 10, [primary, second]).Length == 0 &&
                engine.Poll(now.AddMinutes(5), 5, [primary]).Length == 0 &&
                File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes),
                "restart and a changed lead time do not duplicate a delivered reminder");
            engine.Snooze(now, [primary, primary]);
            require(restarted.Poll(now.AddMinutes(5).AddTicks(-1), 10, [primary]).Length == 0,
                "snoozing suppresses the original trigger until five minutes have elapsed");
            require(new ReminderEngine(folder).Poll(now.AddMinutes(5), 10, [second, primary, primary])
                    .SequenceEqual(new[] { primary }) &&
                engine.Poll(now.AddMinutes(6), 10, [primary]).Length == 0,
                "snooze survives restart and fires once");
            engine.Snooze(now.AddMinutes(6), [primary, second]);
            require(engine.Poll(now.AddMinutes(11), 10, []).Length == 0 &&
                engine.Poll(now.AddMinutes(11), 10, [primary with { StartsAt = now.AddHours(2) }]).Length == 0,
                "deleted and rescheduled occurrences never fire stale snoozes");
            require(engine.Poll(now.AddMinutes(21), 10, [second]).Single() == second &&
                engine.Poll(now.AddMinutes(21).AddTicks(1), 10, [primary]).Length == 0,
                "snoozes catch up through exactly ten minutes after the deferred trigger");

            var delayed = new ReminderCandidate("resume", now.AddHours(1));
            var stale = delayed with { Id = "stale", StartsAt = delayed.StartsAt.AddTicks(-1) };
            require(new ReminderEngine(folder).Poll(now.AddMinutes(70), 0, [stale, delayed]).Single() == delayed,
                "resume catches up through exactly ten minutes and skips older occurrences");
            var nextDay = new ReminderCandidate("midnight", now.Date.AddDays(1).AddMinutes(5));
            require(engine.Poll(now.Date.AddDays(1).AddMinutes(-55), 60, [nextDay]).Single() == nextDay,
                "lead time crosses midnight without changing the event date");
            var moved = primary with { StartsAt = now.AddDays(1) };
            require(engine.Poll(moved.StartsAt.AddMinutes(-15), 15, [moved]).Single() == moved,
                "rescheduled occurrence gets its own future reminder");

            var retention = new DateTime(2026, 12, 19, 11, 0, 0);
            var retained = new ReminderCandidate("long-retention", retention);
            engine.Poll(retention.AddMinutes(-30), 30, [retained]);
            engine.Poll(retention.AddDays(61), 0, []);
            require(restarted.Poll(retention.AddMinutes(-30), 30, [retained]).Length == 0,
                "the deduplication ledger spans more than sixty days even after a clock rollback");
            engine.Poll(retention.AddDays(91), 0, []);
            require(restarted.Poll(retention.AddMinutes(-30), 30, [retained]).Single() == retained,
                "expired ledger entries are pruned after ninety days");

            var good = File.ReadAllBytes(file);
            var damaged = good[..16];
            File.WriteAllBytes(file, damaged);
            require(Rejected(() => engine.Poll(now, 10, [primary])) && Rejected(() => engine.Snooze(now, [primary])) &&
                File.ReadAllBytes(file).AsSpan().SequenceEqual(damaged),
                "damaged encrypted ledgers block delivery and snooze without exposing details or overwriting evidence");
            File.WriteAllBytes(file, good);
            require(engine.Poll(now, 10, [primary]).Single() == primary,
                "a failed delivery does not poison a later retry");
            using (var limit = File.Open(file, FileMode.Create, FileAccess.Write, FileShare.None))
                limit.SetLength(8 * 1024 * 1024 + 1);
            require(Rejected(() => engine.Poll(now, 10, [primary])) && new FileInfo(file).Length == 8 * 1024 * 1024 + 1,
                "oversized ledgers are rejected before allocation");
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                File.Delete(file);
                Directory.Delete(folder);
            }
        }
    }
}
