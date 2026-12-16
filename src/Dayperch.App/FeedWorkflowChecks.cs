// SPDX-License-Identifier: Apache-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Dayperch.Core;

namespace Dayperch.App;

public partial class ControlCenter
{
    // Exercise the dispatcher, per-source status and actual encrypted writes using isolated responses.
    private sealed class CalendarHandler(string fixture) : HttpMessageHandler
    {
        public int Requests;
        public bool Conditional;
        public HttpStatusCode Status = HttpStatusCode.OK;
        public bool Offline;
        public System.Net.Http.Headers.RetryConditionHeaderValue? RetryAfter;
        public string Body = fixture;
        public readonly TaskCompletionSource Block = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            if (Offline) throw new HttpRequestException("Fictional offline test.");
            if (request.RequestUri!.AbsolutePath == "/slow") await Block.Task.WaitAsync(token);
            Conditional = request.Headers.IfNoneMatch.Any(e => e.Tag == "\"revision\"");
            var response = new HttpResponseMessage(Status) { Content = new StringContent(Body) };
            response.Headers.ETag = new("\"revision\"");
            response.Headers.RetryAfter = RetryAfter;
            return response;
        }
    }

    internal void VerifyFeedWorkflow(string root, LoadedSource sample, DateTime day, Action<bool,string> require,
        Action capture)
    {
        var folder = Path.Combine(root, "feed-workflow");
        var vault = new Vault(folder);
        var library = new CalendarLibrary(vault);
        var fake = new CalendarHandler(sample.Source.Text.Trim().Replace("Morning run", "Walk by the lake"));
        using var client = new FeedClient(fake, TimeSpan.FromSeconds(8));
        library.Load(day);
        foreach (string name in new[] { "Slow", "Studio" })
        {
            var uri = FeedClient.Normalize("https://calendar.example.invalid/" + name.ToLowerInvariant());
            library.Add(Subscription.Prepare(null, uri, name, new FeedResult(FeedState.Updated,
                sample.Source.Text), DateTimeOffset.Now.AddHours(-2)), false);
        }
        void Until(Func<bool> done)
        {
            var timer = Stopwatch.StartNew();
            while (!done())
            {
                if (timer.ElapsedMilliseconds > 10000) throw new TimeoutException("Feed workflow timeout.");
                var frame = new DispatcherFrame();
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(1);
            }
        }
        _library = library;
        _client = client;
        _available = true;
        var initial = _loaded;
        var originalFilters = _filters;
        _filters = new SourceFilters(folder);
        try
        {
            DisplaySources(library.Snapshot, day);
            CheckSubscriptions(DateTimeOffset.Now);
            CheckSubscriptions(DateTimeOffset.Now);
            Until(() => _downloads.Count == 1);
            require(fake.Requests == 2 && _loaded[1].Source.Text == fake.Body && _loaded[0].Source.Text != fake.Body,
                "a pending download does not stall the other source, and ticks are coalesced");
            RefreshSubscription(_loaded[0], true);
            Until(() => _downloads.Count == 0);
            require(!_busy && !_failures.ContainsKey(_loaded[0].Source.Id), "manual Stop cancels without corrupting the calendar");

            void RefreshNow()
            {
                RefreshSubscription(_loaded[1], true);
                Until(() => _downloads.Count == 0);
            }
            fake.Status = HttpStatusCode.NotModified;
            RefreshNow();
            var latest = vault.Load()[1];
            require(fake.Conditional && latest.Text == fake.Body && latest.Feed?.ETag == "\"revision\"",
                "a conditional 304 preserves the matching payload and validator");
            fake.Status = HttpStatusCode.OK;
            fake.Body = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nEND:VCALENDAR";
            RefreshNow();
            require(_failures[latest.Id].Key == "Sync.Invalid" && vault.Load()[1] == latest, "a malformed feed preserves the validated snapshot");
            fake.Body = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Empty//EN\r\nEND:VCALENDAR";
            RefreshSubscription(_loaded[1], false);
            Until(() => _downloads.Count == 0);
            require(_failures[latest.Id].Key == "Sync.Empty" && vault.Load()[1] == latest, "automatic refresh never silently clears the entire schedule");
            fake.Status = HttpStatusCode.TooManyRequests;
            RefreshNow();
            int requests = fake.Requests;
            RefreshNow();
            require(fake.Requests == requests && _failures[latest.Id].Key == "Sync.Limited" && vault.Load()[1] == latest,
                "manual refresh respects server backoff and retains the last good calendar");
            SetImportStatus(null);
            capture();

            string copyText = sample.Source.Text.Replace("Morning run", "Copy");
            library.Add(new LoadedSource(sample.Source with { Text = copyText }, LocalCalendar.Parse(copyText, day)), false);
            string Track(string name)
            {
                var path = Path.Combine(folder, name + ".ics");
                File.WriteAllText(path, sample.Source.Text.Replace("Morning run", name));
                library.Add(CalendarLibrary.Prepare(path, day), true);
                return path;
            }
            string first = Track("One");
            string second = Track("Two");
            Guid slow = library.Snapshot[0].Source.Id;
            Guid fileA = library.Snapshot[^2].Source.Id;
            Guid fileB = library.Snapshot[^1].Source.Id;
            _filters.Set(slow, false);
            _filters.Set(fileA, false);
            File.WriteAllText(first, sample.Source.Text.Replace("Morning run", "Changed A"));
            File.WriteAllText(second, sample.Source.Text.Replace("Morning run", "Changed B"));
            DisplaySources(library.Snapshot);
            require(CanSyncNow && SyncButton.IsEnabled && _hidden.Contains(slow) && _hidden.Contains(fileA),
                "hidden tracked files and subscriptions remain eligible for manual sync");

            fake.Status = HttpStatusCode.OK;
            fake.Body = sample.Source.Text.Trim().Replace("Morning run", "Changed feed");
            CheckSubscriptions(DateTimeOffset.Now);
            SyncNow();
            SyncNow();
            RetryFailedSync();
            CheckSubscriptions(DateTimeOffset.Now);
            Until(() => _batch?.Results.Count == 3 && _downloads.Count == 1 && !_busy);
            require(_batch?.Total == 4 && !SyncButton.IsEnabled && BatchStatus.Text == L.T("Batch.Progress", 3, 4) &&
                fake.Requests == requests + 1 && _batch.Results[fileA] == SyncResult.Updated &&
                _batch.Results[fileB] == SyncResult.Updated && _batch.Failed(latest.Id) &&
                !_batch.Results.ContainsKey(sample.Source.Id),
                "global sync joins in-flight downloads, queues both files, skips copies and respects per-source backoff");

            fake.Block.TrySetResult();
            Until(() => _batch?.Running == false && !_busy);
            var after = vault.Load();
            require(_batch!.Results[slow] == SyncResult.Updated && after[0].Text == fake.Body &&
                after[1] == latest && after[3].Text == File.ReadAllText(first) && after[4].Text == File.ReadAllText(second) &&
                BatchStatus.Text == L.T("Batch.Summary", 3, 0, 1) && RetrySync.Visibility == System.Windows.Visibility.Visible,
                "one blocked source did not cancel healthy siblings, and the summary identifies retries");

            var limited = _failures[latest.Id];
            _failures[latest.Id] = limited with { Next = DateTimeOffset.UtcNow.AddMinutes(-1) };
            fake.Status = HttpStatusCode.NotModified;
            File.Delete(first);
            RetryFailedSync();
            Until(() => _batch?.Running == false && !_busy);
            require(_batch!.Total == 1 && _batch.Results[latest.Id] == SyncResult.Unchanged &&
                fake.Requests == requests + 2 && RetrySync.Visibility == System.Windows.Visibility.Collapsed,
                "retry visits only the failed subscription and treats 304 as unchanged");

            SyncNow();
            Until(() => _batch?.Running == false && !_busy);
            require(_batch!.Failed(fileA) && _batch.Results[fileB] == SyncResult.Unchanged &&
                _batch.Results[slow] == SyncResult.Unchanged && _batch.Results[latest.Id] == SyncResult.Unchanged &&
                vault.Load()[3] == after[3], "a missing tracked file keeps its encrypted copy and does not stall other commits");
            File.WriteAllText(first, after[3].Text);
            requests = fake.Requests;
            RetryFailedSync();
            Until(() => _batch?.Running == false && !_busy);
            require(_batch!.Total == 1 && _batch.Results[fileA] == SyncResult.Unchanged && requests == fake.Requests,
                "retrying only the recovered file performs no network requests");
            DisplaySources([sample]);
            require(!CanSyncNow && !SyncButton.IsEnabled && (string)SyncButton.ToolTip == L.T("Batch.Empty") &&
                BatchStatus.Text.Length == 0, "a standalone copy cannot sync and the disabled control explains why");
        }
        finally
        {
            fake.Block.TrySetResult();
            _filters = originalFilters;
            _batch = null;
            _client = null;
            _library = null;
            _failures.Clear();
            _available = false;
            DisplaySources(initial, day);
        }
    }
}
