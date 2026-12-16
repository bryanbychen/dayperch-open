// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Dayperch.Core;

namespace Dayperch.App;

public partial class ControlCenter
{
    private sealed record Failure(string Key, DateTimeOffset Next, int Attempts, bool RateLimited);
    private readonly Dictionary<Guid, Failure> _failures = [];
    private sealed class Download
    {
        public readonly CancellationTokenSource Stop = new();
        public Task<SyncResult> Completion = null!;
        public bool Manual;
        public bool Batch;
        public void Cancel() => Stop.Cancel();
    }
    private readonly Dictionary<Guid, Download> _downloads = [];
    // Keep independent network requests responsive and cap simultaneous calendar expansion.
    private readonly SemaphoreSlim _parsers = new(2, 2);
    private FeedClient? _client;
    private FeedClient Client => _client ??= new FeedClient();
    private Guid? _editing;
    private Func<DateTimeOffset> _feedClock = static () => DateTimeOffset.UtcNow;
    internal DateTimeOffset FeedNow => _feedClock();

    internal void StopRequests()
    {
        foreach (var pending in _downloads.Values.ToArray()) pending.Cancel();
        _client?.Dispose();
    }

    private void Forget(Guid id)
    {
        if (_downloads.Remove(id, out var pending)) pending.Cancel();
        _failures.Remove(id);
        ClearResolvedFailure(id);
    }

    private void ChooseSubscription(object sender, RoutedEventArgs e) => EditSubscription(null);

    private async void EditSubscription(LoadedSource? prior)
    {
        if (!_available || _busy || _app.IsStopping || _library is not { } library) return;
        _editing = prior?.Source.Id;
        if (_editing is Guid id && _downloads.TryGetValue(id, out var active)) active.Cancel();
        try
        {
            var dialog = new SubscriptionDialog(Client, prior) { Owner = DialogOwner };
            if (dialog.ShowDialog() != true || _app.IsStopping || dialog.Candidate is not { } candidate) return;
            if (prior != null && Subscription.NeedsReview(prior, candidate) && !ConfirmClear(prior)) return;
            await Execute(async () =>
            {
                if (_loaded.Any(x => x.Source.Id != prior?.Source.Id &&
                    x.Source.Feed?.Address == candidate.Source.Feed!.Address))
                    throw new InvalidDataException(L.T("Sync.Duplicate"));
                if (prior == null) await Task.Run(() => library.Add(candidate, false));
                else if (!await Task.Run(() => library.CommitFeed(prior, candidate)))
                    throw new InvalidDataException(L.T("Import.Changed"));
                Forget(candidate.Source.Id);
                DisplaySources(library.Snapshot, candidate.FocusDate(DateTime.Today));
            }, queue: true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _app.Diagnostics?.Record(Fault.Refresh, ex);
            if (!_app.IsStopping) SetImportStatus("Import.Failed");
        }
        finally { _editing = null; }
    }

    private bool ConfirmClear(LoadedSource prior) => DialogOwner.IsVisible && !_app.IsStopping &&
        MessageBox.Show(DialogOwner, L.T("Sync.Replace", prior.Source.Name, prior.Calendar.Count),
            L.T("Import.ConfirmReplacement"), MessageBoxButton.YesNo, MessageBoxImage.Warning,
            MessageBoxResult.No) == MessageBoxResult.Yes;

    private string FeedStatus(CalendarSource source)
    {
        var checkedAt = source.Feed!.CheckedAt.LocalDateTime;
        if (_downloads.ContainsKey(source.Id)) return L.T("Sync.Checking");
        if (!_failures.TryGetValue(source.Id, out var issue)) return L.T("Sync.Updated", checkedAt);
        return L.T("Sync.LastGood", L.T(issue.Key), checkedAt);
    }

    internal void CheckSubscriptions(DateTimeOffset now)
    {
        int interval = _app.Saved.RefreshMinutes;
        if (!_available || _app.IsStopping || interval == SubscriptionRefresh.Never) return;
        foreach (var row in _loaded)
        {
            if (row.Source.Feed is not { } feed) continue;
            _failures.TryGetValue(row.Source.Id, out var failure);
            if (SubscriptionRefresh.Due(now, feed.CheckedAt, interval, failure?.Next))
                RefreshSubscription(row, false);
        }
    }

    private void RefreshSubscription(LoadedSource prior, bool manual)
    {
        if (manual && _downloads.TryGetValue(prior.Source.Id, out var active))
        {
            active.Cancel(); // The individual source row displays Stop.
            return;
        }
        _ = JoinOrStartFeed(prior, manual, batch: false);
    }

    private Task<SyncResult> JoinOrStartFeed(LoadedSource prior, bool manual, bool batch)
    {
        Guid id = prior.Source.Id;
        if (!_available || _app.IsStopping || id == _editing || _library is not { } library)
            return Task.FromResult(SyncResult.Stopped);
        if (_downloads.TryGetValue(id, out var active))
        {
            // A global sync joins auto-refresh and existing manual requests without
            // invoking the single-row Stop action or starting a second request.
            active.Manual |= manual;
            active.Batch |= batch;
            return active.Completion;
        }
        _failures.TryGetValue(id, out var last);
        if (last is { RateLimited: true } && FeedNow < last.Next)
        {
            if (manual && !batch) SetImportStatus("Sync.Retry", last.Next.LocalDateTime);
            return Task.FromResult(SyncResult.Failed);
        }
        var job = new Download { Manual = manual, Batch = batch };
        _downloads[id] = job;
        return job.Completion = DownloadFeed(prior, library, job, last);
    }

    private async Task<SyncResult> DownloadFeed(LoadedSource prior, CalendarLibrary library, Download job, Failure? last)
    {
        // Publish the task before any UI notification can re-enter JoinOrStartFeed.
        await Task.Yield();
        Guid id = prior.Source.Id;
        using var stop = job.Stop;
        var token = stop.Token;
        var operation = Guid.NewGuid();
        bool Current() => !token.IsCancellationRequested && !_app.IsStopping &&
            _loaded.Any(x => x.Source.Id == id && x.Source.Feed?.Revision == prior.Source.Feed?.Revision);
        void Failed(string key, TimeSpan? delay = null)
        {
            if (!Current()) return;
            int attempts = (last?.Attempts ?? 0) + 1;
            _failures[id] = new Failure(key, Subscription.RetryAt(FeedNow, attempts, delay),
                attempts, key == "Sync.Limited" || delay > TimeSpan.Zero);
        }
        try
        {
            if (!Current()) return SyncResult.Stopped;
            if (job.Manual && !job.Batch) SetImportStatus(null);
            BuildSources(_loaded, false);
            NotifySourceView();
            var feed = prior.Source.Feed!;
            var uri = FeedClient.Normalize(feed.Address);
            var result = await Client.FetchAsync(uri, feed.ETag, feed.Modified, token);
            if (!Current()) return SyncResult.Stopped;
            if (result.State is not (FeedState.Updated or FeedState.NotModified))
            {
                _app.Diagnostics?.Feed(operation, result.State);
                Failed("Sync." + result.State, result.RetryAfter);
                return SyncResult.Failed;
            }
            LoadedSource next;
            await _parsers.WaitAsync(token);
            try
            {
                next = await Task.Run(() => Subscription.Prepare(prior, uri, prior.Source.Name, result, FeedNow), token);
            }
            finally { _parsers.Release(); }
            if (!Current()) return SyncResult.Stopped;
            var outcome = SyncResult.Failed;
            await Execute(async () =>
            {
                if (!Current()) { outcome = SyncResult.Stopped; return; }
                if (Subscription.NeedsReview(prior, next))
                {
                    bool canReview = job.Manual && DialogOwner.IsVisible;
                    if (!canReview || !ConfirmClear(prior))
                    {
                        Failed("Sync.Empty");
                        if (canReview) outcome = SyncResult.Stopped;
                        return;
                    }
                }
                if (!Current()) { outcome = SyncResult.Stopped; return; }
                try
                {
                    if (!await Task.Run(() => library.CommitFeed(prior, next)))
                    {
                        outcome = SyncResult.Stopped;
                        return;
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Failed("Sync.Storage");
                    _app.Diagnostics?.Record(Fault.Refresh, ex);
                    return;
                }
                _app.Diagnostics?.Feed(operation, result.State);
                _failures.Remove(id);
                outcome = prior.Source.Text == next.Source.Text ? SyncResult.Unchanged : SyncResult.Updated;
                if (!job.Batch) ClearResolvedFailure(id);
                if (ReferenceEquals(prior.Calendar, next.Calendar)) _loaded = library.Snapshot;
                else DisplaySources(library.Snapshot);
            }, background: !job.Manual || job.Batch, queue: true, token: token);
            return outcome;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return SyncResult.Stopped; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _app.Diagnostics?.Record(Fault.Refresh, ex);
            _app.Diagnostics?.Feed(operation, FeedState.Invalid);
            Failed("Sync.Invalid");
            return SyncResult.Failed;
        }
        finally
        {
            if (_downloads.TryGetValue(id, out var owner) && owner == job)
            {
                _downloads.Remove(id);
                if (!_app.IsStopping)
                {
                    BuildSources(_loaded, false);
                    RefreshSyncLanguage();
                }
            }
        }
    }
}
