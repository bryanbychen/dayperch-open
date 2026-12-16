// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dayperch.Core;

namespace Dayperch.App;

public partial class ControlCenter
{
    private enum SyncResult { Updated, Unchanged, Failed, Stopped }

    // Keep only opaque IDs and outcomes after a run, never an extra copy of the calendar.
    private sealed class SyncBatch(int total)
    {
        public int Total { get; } = total;
        public Dictionary<Guid, SyncResult> Results { get; } = [];
        public bool Running => Results.Count < Total;
        public bool Failed(Guid id) => Results.TryGetValue(id, out var result) && result == SyncResult.Failed;
        public string Summary()
        {
            if (Running) return L.T("Batch.Progress", Results.Count, Total);
            int Count(SyncResult kind) => Results.Values.Count(value => value == kind);
            int stopped = Count(SyncResult.Stopped);
            return L.T(stopped == 0 ? "Batch.Summary" : "Batch.SummaryStopped",
                Count(SyncResult.Updated), Count(SyncResult.Unchanged), Count(SyncResult.Failed), stopped);
        }
    }

    private SyncBatch? _batch;

    private static bool CanRefresh(LoadedSource item) => item.Source.Feed != null || item.Source.Path != null;
    internal bool CanManageSources => _available && !_busy && !_app.IsStopping;
    internal bool CanAddSource => CanManageSources && _library?.FailedCount == 0;
    internal bool CanSyncNow => _available && !_app.IsStopping && _batch?.Running != true && _loaded.Any(CanRefresh);

    internal void SyncNow() => StartSync(false);
    internal void RetryFailedSync() => StartSync(true);

    internal void RefreshSyncLanguage()
    {
        if (_app.IsStopping) return;
        var batch = _batch;
        bool hasSources = _loaded.Any(CanRefresh);
        if (!hasSources && batch?.Running != true) _batch = batch = null;

        SyncButton.Content = L.T("Batch.Now");
        SyncButton.IsEnabled = CanSyncNow;
        SyncButton.ToolTip = L.T(hasSources ? "Batch.Hint" : "Batch.Empty");
        ToolTipService.SetShowOnDisabled(SyncButton, true);

        string status = batch?.Summary() ?? "";
        BatchStatus.Text = status;
        BatchStatus.Visibility = status.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetLiveSetting(BatchStatus, AutomationLiveSetting.Polite);
        var failed = batch is { Running: false }
            ? _loaded.Where(item => CanRefresh(item) && batch.Failed(item.Source.Id)).ToArray()
            : [];
        string details = string.Join(Environment.NewLine, failed.Select(item =>
        {
            var message = L.T("Batch.FileFailed");
            if (_failures.TryGetValue(item.Source.Id, out var failure))
                message = failure.RateLimited && FeedNow < failure.Next
                    ? L.T("Sync.Retry", failure.Next.LocalDateTime) : L.T(failure.Key);
            return L.T("Batch.FailedSource", item.Source.Name, message);
        }));
        BatchStatus.ToolTip = details.Length > 0 ? details : null;
        RetrySync.Visibility = failed.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        RetrySync.Content = L.T("Batch.Retry");
        RetrySync.ToolTip = details.Length > 0 ? details : L.T("Batch.RetryHint");
        AutomationProperties.SetHelpText(RetrySync, details);
        NotifySourceView();
    }

    private async void StartSync(bool retry)
    {
        if (!CanSyncNow) return;
        // Snapshot the targets, including hidden calendars. A replacement during this
        // run must get its own request, not inherit a late result for its previous URL.
        var targets = _loaded.Where(item => CanRefresh(item) &&
            (!retry || _batch?.Failed(item.Source.Id) == true)).ToArray();
        if (targets.Length == 0) return;
        var run = _batch = new SyncBatch(targets.Length);
        if (_library?.FailedCount == 0) SetImportStatus(null);
        RefreshSyncLanguage();

        async Task Check(LoadedSource target)
        {
            var id = target.Source.Id;
            SyncResult result;
            try
            {
                result = target.Source.Feed != null
                    ? await JoinOrStartFeed(target, manual: true, batch: true)
                    : await RefreshTracked(target, batch: true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _app.Diagnostics?.Record(Fault.Refresh, ex);
                result = SyncResult.Failed;
            }
            run.Results[id] = result;
            RefreshSyncLanguage();
        }

        // Feed requests overlap. File operations queue with feed commits in Execute.
        await Task.WhenAll(targets.Select(Check));
    }

    private void ClearResolvedFailure(Guid id)
    {
        if (_batch is { Running: false } last && last.Failed(id))
        {
            last.Results[id] = SyncResult.Unchanged;
            if (!last.Results.Values.Contains(SyncResult.Failed)) _batch = null;
        }
    }
}
