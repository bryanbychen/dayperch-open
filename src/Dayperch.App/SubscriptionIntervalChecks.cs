// SPDX-License-Identifier: Apache-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Dayperch.Core;

namespace Dayperch.App;

public partial class ControlCenter
{
    internal void VerifySubscriptionIntervals(string root, LoadedSource sample, DateTime day, Action<bool, string> require)
    {
        string folder = Path.Combine(root, "subscription-intervals");
        var vault = new Vault(folder);
        var library = new CalendarLibrary(vault);
        var fake = new CalendarHandler(sample.Source.Text) { Status = HttpStatusCode.NotModified };
        using var client = new FeedClient(fake, TimeSpan.FromSeconds(8));
        var saved = _app.Saved;
        var previousClock = _feedClock;
        var previous = (_library, _client, _available, _loaded, _batch, _filters, Restored);
        var priorDraft = Draft;
        var priorDay = Preview.Selected;
        var language = L.Code;
        string hostVersion = (FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).ProductVersion ?? "").Split('+', 2)[0];
        var clock = new DateTimeOffset(day.Date.AddHours(11).AddSeconds(37));
        _feedClock = () => clock;
        try
        {
            library.Load(day);
            var uri = new Uri("https://calendar.example.invalid/intervals");
            library.Add(Subscription.Prepare(null, uri, "Fictional timed subscription",
                new FeedResult(FeedState.Updated, sample.Source.Text, ETag: "\"revision\""), clock), false);
            _library = library;
            _client = client;
            _available = true;
            _filters = new SourceFilters(folder);
            _batch = null;
            DisplaySources(library.Snapshot);
            ShowCalendar();

            // Select Never through the same application controls the user uses.
            var settings = PrepareSettings();
            settings.CalendarsTab.IsChecked = true;
            require(SubscriptionRefresh.Choices.SequenceEqual(new[] { 1,3,5,10,30,60,120,1440,0 }) &&
                settings.IntervalPicker.Items.Count == 9,
                "ICS settings list the eight requested intervals and Never, with no extra legacy option");
            settings.IntervalPicker.SelectedIndex = SubscriptionRefresh.IndexOf(0);
            settings.SaveSettings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            require(_app.Saved.RefreshMinutes == 0 && _downloads.Count == 0 && fake.Requests == 0,
                "saving Never using real settings controls does not fetch the existing subscription");
            clock = clock.AddDays(2);
            var startup = RestoreCalendars(folder, resumeAutomatic: true);
            Until(() => startup.IsCompleted && !_busy);
            startup.GetAwaiter().GetResult();
            CheckSubscriptions(clock.AddDays(15));
            require(fake.Requests == 0 && _downloads.Count == 0 && _loaded.Single().Source.Feed != null,
                "reopening stored subscriptions and its startup/ordinary timer check never fetch when set to Never");
            Manual();
            require(fake.Requests == 1 && fake.Conditional && !(_batch?.Failed(_loaded[0].Source.Id) ?? true),
                "the actual Sync now button still performs one conditional ICS check with automatic updates off");

            foreach (var minutes in SubscriptionRefresh.Choices.Where(n => n > 0))
            {
                var priorCheck = vault.Load().Single().Feed!.CheckedAt;
                int requests = fake.Requests;
                require(_app.ApplyPreferences(saved with { RefreshMinutes = minutes }),
                    $"settings write succeeds with the {minutes}-minute automatic interval");
                clock = priorCheck.AddMinutes(minutes).AddMilliseconds(-1);
                CheckSubscriptions(clock);
                require(fake.Requests == requests && _downloads.Count == 0,
                    $"{minutes}-minute automatic check does not run before last check plus interval");
                clock = clock.AddMilliseconds(1);
                CheckSubscriptions(clock);
                CheckSubscriptions(clock);
                Until(() => _downloads.Count == 0 && !_busy);
                var currentFeed = vault.Load().Single().Feed;
                require(fake.Requests == requests + 1 && currentFeed?.CheckedAt == clock && fake.Conditional,
                    $"{minutes}-minute boundary produces one conditional check and saves its clock time");
            }

            require(_app.ApplyPreferences(saved with { RefreshMinutes = 1 }), "fake backoff trial starts at a one-minute interval");
            var beforeOffline = vault.Load().Single();
            int beforeErrors = fake.Requests;
            clock = clock.AddMinutes(1);
            fake.Offline = true;
            CheckSubscriptions(clock);
            Until(() => _downloads.Count == 0 && !_busy);
            var failure = _failures[beforeOffline.Id];
            CheckSubscriptions(clock.AddMinutes(1));
            require(failure is { Key: "Sync.Offline", RateLimited: false } && failure.Next == clock.AddMinutes(5) &&
                fake.Requests == beforeErrors + 1 && vault.Load().Single() == beforeOffline,
                "automatic offline backoff wins over a one-minute interval and keeps the last successful snapshot");

            fake.Offline = false;
            fake.Status = HttpStatusCode.TooManyRequests;
            fake.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(32));
            clock = failure.Next;
            CheckSubscriptions(clock);
            Until(() => _downloads.Count == 0 && !_busy);
            var blocked = _failures[beforeOffline.Id];
            require(blocked.RateLimited && blocked.Next == clock.AddMinutes(32) &&
                fake.Requests == beforeErrors + 2 && vault.Load().Single() == beforeOffline,
                "offline delay can recover to a 429 whose Retry-After overrides the shorter local interval and retry");
            fake.Status = HttpStatusCode.NotModified;
            fake.RetryAfter = null;
            clock = blocked.Next.AddSeconds(-1);
            CheckSubscriptions(clock);
            Manual();
            require(fake.Requests == beforeErrors + 2 && _batch!.Failed(beforeOffline.Id) &&
                ((string?)BatchStatus.ToolTip)?.Contains(L.T("Sync.Retry", blocked.Next.LocalDateTime), StringComparison.Ordinal) == true,
                "Sync now also honors an unexpired server deadline and tells the user when to retry");
            clock = blocked.Next;
            Manual();
            require(fake.Requests == beforeErrors + 3 && !_failures.ContainsKey(beforeOffline.Id) &&
                vault.Load().Single().Feed?.CheckedAt == clock,
                "manual checking resumes at the server deadline and records the conditional result");
            require(!SubscriptionRefresh.Due(clock, clock.AddMinutes(-1), 1440, clock.AddSeconds(-1)) &&
                Subscription.RetryAt(clock, 1, TimeSpan.FromDays(10)) == clock.AddDays(10),
                "expired local retry cannot speed up a daily refresh; a longer valid server deadline is honored in full");

            foreach (var locale in L.Languages)
            {
                _app.SetLanguage(locale.Code);
                var pane = PrepareSettings();
                try
                {
                    pane.CalendarsTab.IsChecked = true;
                    pane.Width = 500;
                    pane.ChromeRoot.Measure(new Size(500, 590));
                    pane.ChromeRoot.Arrange(new Rect(0, 0, 500, 590));
                    string[] labels = pane.IntervalPicker.Items.Cast<string>().ToArray();
                    require(labels.Length == 9 && labels.Distinct().Count() == 9 &&
                        labels[3] == L.T("Sync.Every", 10) && labels[7] == L.T("FeedSchedule.Daily") &&
                        labels[8] == L.T("FeedSchedule.Never") && pane.IntervalPicker.ActualWidth >= 200 &&
                        Equals(pane.IntervalInfo.ToolTip, L.T("FeedSchedule.Help")) &&
                        ToolTipService.GetShowsToolTipOnKeyboardFocus(pane.IntervalInfo) == true &&
                        L.HasNativeKey(locale.Code, "FeedSchedule.Help"),
                        $"{locale.Code}: 500 DIP shows all named ICS choices and the keyboard-accessible scope explanation");
                    pane.AboutTab.IsChecked = true;
                    // Layout the realized page directly: this detached verifier window never opens visibly.
                    pane.AboutPanel.Measure(new Size(390, 490));
                    pane.AboutPanel.Arrange(new Rect(0, 0, 390, 490));
                    require(pane.BuildVersion.IsReadOnly && pane.BuildVersion.Focusable &&
                        pane.BuildVersion.ActualWidth >= 120 && pane.BuildVersion.Text == App.ProductDisplayVersion &&
                        pane.BuildVersion.Text == hostVersion &&
                        AutomationProperties.GetName(pane.BuildVersion) == L.T("FeedSchedule.Version") &&
                        !L.T("Shell.About").Contains("github.com/", StringComparison.OrdinalIgnoreCase),
                        $"{locale.Code}: About exposes the actual compiled version as copyable read-only text without a private repository reference (width {pane.BuildVersion.ActualWidth}, version {pane.BuildVersion.Text})");
                    if (locale.Code == "en")
                    {
                        var feedback = pane.CreateFeedbackDialog();
                        try
                        {
                            require(Equals(pane.FeedbackEntry.Content, L.T("Settings.Feedback")) &&
                                feedback.Preview.IsReadOnly && feedback.Preview.Text.Contains(App.ProductDisplayVersion, StringComparison.Ordinal),
                                "the Settings feedback entry uses the local copy-only dialog and the same release version as About");
                        }
                        finally { feedback.Close(); }
                    }
                }
                finally { pane.Close(); }
            }
        }
        finally
        {
            _available = false;
            CloseSettings();
            _app.SetLanguage(language);
            _app.ApplyPreferences(saved);
            RestoreAppearanceDraft(priorDraft);
            _failures.Clear();
            _feedClock = previousClock;
            (_library, _client, _available, _loaded, _batch, _filters, Restored) = previous;
            DisplaySources(previous._loaded, priorDay);
        }

        void Manual()
        {
            SyncButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => _batch is { Running: false } && _downloads.Count == 0 && !_busy);
        }

        void Until(Func<bool> done)
        {
            var timer = Stopwatch.StartNew();
            while (!done())
            {
                if (timer.ElapsedMilliseconds > 10000) throw new TimeoutException("Fictional ICS interval checks timed out.");
                var frame = new DispatcherFrame();
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(1);
            }
        }
    }
}
