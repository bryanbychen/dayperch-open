// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dayperch.Core;

namespace Dayperch.App;

internal static class SubscriptionChecks
{
    private static readonly DateTime Day = new(2026, 12, 15);
    private static readonly DateTimeOffset Now = new(Day.AddHours(10));
    private const string Marker = "Private-Calendar-Fixture-85379";
    private const string Token = "Synthetic-URL-Secret-73191";
    private const string Validator = "\"Private-Validator-59232\"";
    private static readonly Uri First = new($"https://calendar.example.invalid/one.ics?token={Token}");
    private static readonly Uri Second = new($"https://calendar.example.invalid/two.ics?token={Token}");

    private static string Calendar(params string[] events) =>
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Offline checks//EN\r\n" +
        string.Concat(events) + "END:VCALENDAR";

    private static string Event(string? uid, string title, string dates = "DTSTART:20261215T100000") =>
        "BEGIN:VEVENT\r\n" + (uid == null ? "" : $"UID:{uid}\r\n") +
        $"DTSTAMP:20261201T000000Z\r\n{dates}\r\nSUMMARY:{title}\r\nEND:VEVENT\r\n";

    private static LoadedSource Prepare(LoadedSource? prior, Uri address, string title) =>
        Subscription.Prepare(prior, address, "Work",
            new FeedResult(FeedState.Updated, Calendar(Event("event", title)), Validator, Now.AddHours(-1)), Now);

    // No socket, sleep or UI pump. The test controls both the request and response barriers.
    private sealed class DelayedResponse : HttpMessageHandler
    {
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<HttpResponseMessage> Release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Entered.SetResult();
            return Release.Task.WaitAsync(token);
        }
    }

    internal static void Run(string root, Action<bool, string> require)
    {
        string folder = Path.Combine(Path.GetFullPath(root), $"subscriptions-{Guid.NewGuid():N}");
        string file = Path.Combine(folder, "sources.dpapi");
        Directory.CreateDirectory(folder);
        try
        {
            var legacy = new CalendarSource(Guid.NewGuid(), "Offline calendar", null, Calendar(Event("other", "Offline")));
            // Encode the actual v1 schema without a Feed property, independently of the v2 writer.
            var v1 = JsonSerializer.SerializeToUtf8Bytes(new
            {
                Version = 1,
                Sources = new[] { new { legacy.Id, legacy.Name, legacy.Path, legacy.Text } }
            });
            File.WriteAllBytes(file, ProtectedData.Protect(v1, "Dayperch.Sources"u8.ToArray(), DataProtectionScope.CurrentUser));
            var vault = new Vault(folder);
            var library = new CalendarLibrary(vault);
            library.Load(Day);
            require(library.Snapshot.Single().Source == legacy && library.FailedCount == 0,
                "G11 original v1 local copy loads with no feed metadata");

            var original = Prepare(null, First, Marker);
            library.Add(original, false);
            var bytes = File.ReadAllBytes(file);
            bool Concealed(string secret) => bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(secret)) < 0 &&
                bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(secret)) < 0;
            require(Concealed(Token) && Concealed(Marker) && Concealed(Validator) &&
                Directory.GetFileSystemEntries(folder).Length == 1 && !original.Source.ToString().Contains(Marker) &&
                !original.Source.Feed!.ToString().Contains(Token),
                "G11 subscription text, address and validator absent from plaintext and metadata formatting");
            var reopened = new CalendarLibrary(new Vault(folder));
            reopened.Load(Day);
            require(reopened.Snapshot.Select(x => x.Source).SequenceEqual(new[] { legacy, original.Source }),
                "G11 v2 reload preserves the subscription, its revision and the legacy copy");

            var checkedAt = Now.AddMinutes(15);
            var response = new FeedResult(FeedState.NotModified, ETag: Validator, Modified: Now.AddHours(-1));
            var next = Subscription.Prepare(original, First, "Work", response, checkedAt);
            require(ReferenceEquals(original.Calendar, next.Calendar) && next.Source.Text == original.Source.Text &&
                next.Source.Feed!.Revision != original.Source.Feed!.Revision &&
                next.Source.Feed.CheckedAt == checkedAt && next.Source.Feed.ETag == Validator &&
                library.CommitFeed(original, next) && vault.Load().Last() == next.Source,
                "G04 a matching same-day 304 commits fresh validation metadata while reusing the calendar");
            var good = File.ReadAllBytes(file);
            bool Preserved() => library.Snapshot.Last().Source == next.Source && vault.Load().Last() == next.Source &&
                File.ReadAllBytes(file).AsSpan().SequenceEqual(good);
            static bool Rejected(Action action)
            {
                try { action(); return false; }
                catch (InvalidDataException) { return true; }
            }
            require(Rejected(() => Subscription.Prepare(null, First, "Work", response, checkedAt)) &&
                Rejected(() => Subscription.Prepare(next, Second, "Work", response, checkedAt)) && Preserved(),
                "G04 304 cannot borrow the payload of an absent or different address");
            foreach (var error in Enum.GetValues<FeedState>().Where(s => s is not (FeedState.Updated or FeedState.NotModified)))
                require(Rejected(() => Subscription.Prepare(next, First, "Work",
                        new FeedResult(error, Calendar()), checkedAt)) && Preserved(),
                    $"G04 {error} leaves the in-memory and encrypted snapshots untouched");
            require(Rejected(() => Subscription.Prepare(next, First, "Work",
                    new FeedResult(FeedState.Updated, "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nEND:VCALENDAR"), checkedAt)) &&
                Preserved(), "G04 a truncated successful response cannot replace a usable calendar");
            var empty = Subscription.Prepare(next, First, "Work", new FeedResult(FeedState.Updated, Calendar()), checkedAt);
            require(Subscription.NeedsReview(next, empty) && !Subscription.NeedsReview(original, next) && Preserved(),
                "G04 an empty replacement requests manual review and the unconfirmed draft changes nothing");
            require(library.CommitFeed(next, empty) && vault.Load().Last() == empty.Source &&
                !library.CommitFeed(next, original), "G04 explicit approval commits the empty draft once");
            require(Subscription.RetryAt(Now, 1, null) == Now.AddMinutes(5) &&
                Subscription.RetryAt(Now, 20, null) == Now.AddMinutes(120) &&
                Subscription.RetryAt(Now, 1, TimeSpan.FromHours(3)) == Now.AddHours(3),
                "G04 retry delay grows, is capped and honors a longer Retry-After");

            var independent = Subscription.Prepare(null, new Uri("https://calendar.example.invalid/independent.ics"),
                "Studio", new FeedResult(FeedState.Updated, Calendar(Event("studio", "Light"))), Now);
            library.Add(independent, false);
            foreach (var scenario in new[] { "change address", "delete", "delete and recreate" })
            {
                int rejected = 0;
                for (int i = 0; i < 100; i++)
                {
                    if (library.Snapshot.Length == 2) library.Add(Prepare(null, First, Marker), false);
                    var prior = library.Snapshot.Single(s => s.Source.Feed != null && s.Source.Id != independent.Source.Id);
                    var feed = prior.Source.Feed!;
                    var address = new Uri(feed.Address);
                    var gate = new DelayedResponse();
                    using var client = new FeedClient(gate, TimeSpan.FromSeconds(10));
                    var pending = client.FetchAsync(address, feed.ETag, feed.Modified, CancellationToken.None);
                    gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                    if (pending.IsCompleted) throw new InvalidOperationException("G05 response bypassed the request barrier.");

                    if (scenario == "change address")
                    {
                        var replacement = Prepare(prior, address == First ? Second : First, "New URL");
                        if (!library.CommitFeed(prior, replacement)) throw new InvalidOperationException("G05 fresh edit refused.");
                    }
                    else
                    {
                        library.Remove(prior.Source.Id);
                        if (scenario == "delete and recreate") library.Add(Prepare(null, address, "Recreated"), false);
                    }
                    var expected = library.Snapshot.Select(s => s.Source).ToArray();
                    var stable = File.ReadAllBytes(file);
                    gate.Release.SetResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(Calendar(Event("stale", "Stale response")), Encoding.UTF8, "text/calendar")
                    });
                    var delayed = pending.GetAwaiter().GetResult();
                    var stale = Subscription.Prepare(prior, address, "Work", delayed, checkedAt);
                    if (library.CommitFeed(prior, stale) || !library.Snapshot.Select(s => s.Source).SequenceEqual(expected) ||
                        !new Vault(folder).Load().SequenceEqual(expected) || expected[0] != legacy ||
                        !expected.Contains(independent.Source) || expected.Length != (scenario == "delete" ? 2 : 3) ||
                        !File.ReadAllBytes(file).AsSpan().SequenceEqual(stable))
                        throw new InvalidOperationException($"G05 stale response accepted during {scenario}, iteration {i + 1}.");
                    rejected++;
                }
                require(rejected == 100, $"G05 {scenario} rejects 100 delayed responses with encrypted reread and independent sources preserved");
            }

            CheckOccurrences(require);
        }
        finally
        {
            File.Delete(file);
            Directory.Delete(folder);
        }
    }

    private static void CheckOccurrences(Action<bool, string> require)
    {
        static LoadedSource Source(string name, params string[] events)
        {
            var text = Calendar(events);
            return new LoadedSource(new CalendarSource(Guid.NewGuid(), name, null, text), LocalCalendar.Parse(text, Day));
        }
        var a = Source("Alpha", Event("same", "Meeting"));
        var b = Source("Beta", Event("same", "Renamed"));
        var c = Source("Gamma", Event("other", "Meeting"));
        var merged = Occurrences.ForDay([a, b, c], Day).ToArray();
        require(merged.Length == 2 && merged.Single(x => x.Item.Uid == "same").Sources == "Alpha · Beta" &&
            merged.Single(x => x.Item.Uid == "other").Sources == "Gamma",
            "G07 shared UID and start merge across sources while equal titles with different UIDs stay distinct");
        var anonymous = Source("Anonymous", Event(null, "Meeting"));
        var other = Source("Copy", Event(null, "Meeting"));
        var noIds = Occurrences.ForDay([anonymous, other], Day).ToArray();
        require(noIds.Length == 2 && noIds[0].Key != noIds[1].Key &&
            noIds.All(x => string.IsNullOrWhiteSpace(x.Item.Uid)),
            "G07 missing UIDs are never merged across sources");
        var shifted = Source("Later", Event("same", "Meeting", "DTSTART:20261215T110000"));
        require(Occurrences.ForDay([a, shifted], Day).Count() == 2 &&
            Occurrences.ForDay([b], Day).Single().Key == Occurrences.ForDay([a], Day).Single().Key,
            "G07 rescheduled instances differ and switching sources keeps a shared reminder identity");
        var spanning = Source("Travel",
            Event("night", "Night", "DTSTART:20261214T233000\r\nDTEND:20261215T013000"),
            Event("holiday", "Holiday", "DTSTART;VALUE=DATE:20261215\r\nDTEND;VALUE=DATE:20261217"));
        var planned = new PlanEntry(Guid.NewGuid(), Day, "Task", null, true, false);
        var tomorrow = new PlanEntry(Guid.NewGuid(), Day.AddDays(1), "Event", TimeSpan.FromMinutes(5), false, false);
        var finished = planned with { Id = Guid.NewGuid(), Done = true };
        var later = planned with { Id = Guid.NewGuid(), Day = Day.AddDays(2) };
        var reminders = Occurrences.Candidates([a, b, spanning], [planned, tomorrow, finished, later], Day);
        require(reminders.Length == 5 && reminders.Select(r => r.Id).Distinct().Count() == 5 &&
            reminders.Count(r => r.StartsAt == Day.AddHours(9)) == 2 &&
            reminders.Count(r => r.StartsAt == Day.AddHours(10)) == 1 &&
            reminders.Count(r => r.StartsAt == Day.AddMinutes(-30)) == 1 &&
            reminders.Count(r => r.StartsAt == Day.AddDays(1).AddMinutes(5)) == 1,
            "G07 one reminder per shared or spanning occurrence, all-day at nine, tomorrow included, done and later plans excluded");
    }
}
