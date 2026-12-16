// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using Dayperch.Core;

namespace Dayperch.App;

internal partial class PlanEditor
{
    private readonly Func<DateTime> _timerDate;
    private readonly Func<long> _timerTimestamp;
    private DispatcherTimer? _timerHeartbeat;
    private TaskWorkClock? _workClock;
    private PlanEntry[] _visibleProgressRows = [];
    private string? _timerNotice;
    private bool _manualMinutesEdited;

    private void LoggedMinutesChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_filling) _manualMinutesEdited = true;
    }

    private void RefreshWorkControls()
    {
        var selected = _workClock?.Task ?? (WorkTimerTask.SelectedItem as PlanEntry)?.Id;
        var choices = _visibleProgressRows.Where(p => p.IsTask && !p.Done && p.PlannedMinutes > 0 &&
            p.TotalLoggedSeconds < p.PlannedMinutes * 60 &&
            (_workClock?.Task == p.Id || _categories?.Visible(p.Category) != false)).ToArray();
        WorkTimerTask.ItemsSource = choices;
        WorkTimerTask.SelectedItem = choices.FirstOrDefault(x => x.Id == selected) ?? choices.FirstOrDefault();
        WorkTimerTask.IsEnabled = _workClock == null;
        WorkTimerToggle.IsEnabled = _store?.Writable == true && (_workClock != null || choices.Length > 0);
        WorkTimerToggle.SetResourceReference(System.Windows.Controls.ContentControl.ContentProperty, _workClock != null ? "Progress.PauseTimer" : "Progress.StartTimer");
        WorkTimerControls.Visibility = choices.Length > 0 || _workClock != null ? Visibility.Visible : Visibility.Collapsed;
        WorkTimerStatus.Text = _workClock != null ? L.T("Progress.TimerRunning") :
            _timerNotice == null ? "" : L.T(_timerNotice);
        WorkTimerStatus.Visibility = WorkTimerStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ToggleWorkTimer(object sender, RoutedEventArgs e)
    {
        if (TourPracticeActive) return;
        if (_workClock != null)
        {
            PauseTaskTiming();
            return;
        }
        if (_store?.Writable != true || WorkTimerTask.SelectedItem is not PlanEntry selected) return;
        if (selected.Id == _editing) { Report("Progress.TimerSaveEdit"); return; }
        var task = _store.Snapshot.FirstOrDefault(p => p.Id == selected.Id && p.IsTask && !p.Done);
        if (task == null || task.PlannedMinutes <= 0 || task.TotalLoggedSeconds >= task.PlannedMinutes * 60) return;
        _timerNotice = null;
        _workClock = new TaskWorkClock(task.Id, task.TotalLoggedSeconds, task.PlannedMinutes * 60, _timerDate(), _timerTimestamp());
        if (_timerHeartbeat == null)
        {
            _timerHeartbeat = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
            _timerHeartbeat.Tick += (_, _) => TickTaskTiming();
        }
        _timerHeartbeat.Start();
        RefreshWorkControls();
        RenderTaskProgress(_visibleProgressRows);
    }

    internal void TickTaskTiming()
    {
        if (_workClock is not { } clock) return;
        if (!clock.Sample(_timerDate(), _timerTimestamp()))
        {
            FinishWorkTimer(clock.WholeSeconds >= clock.TargetSeconds ? "Progress.TimerAtPlan" : "Progress.TimerInterrupted");
            return;
        }
        if (_store?.Snapshot.FirstOrDefault(p => p.Id == clock.Task) is not { } row)
        {
            FinishWorkTimer("Progress.TimerInterrupted");
            return;
        }
        if (clock.WholeSeconds - row.TotalLoggedSeconds >= 15 && !PersistWork(clock))
        {
            FinishWorkTimer("Progress.TimerNotSaved", false);
            return;
        }
        RenderTaskProgress(_visibleProgressRows);
    }

    internal void PauseTaskTiming(bool sampleUntilNow = true)
    {
        if (_workClock is not { } clock) return;
        if (sampleUntilNow) clock.Sample(_timerDate(), _timerTimestamp());
        FinishWorkTimer("Progress.TimerPaused");
    }

    private void FinishWorkTimer(string message, bool save = true)
    {
        if (_workClock is not { } clock) return;
        _workClock = null;
        _timerHeartbeat?.Stop();
        _timerNotice = save && !PersistWork(clock) ? "Progress.TimerNotSaved" : message;
        if (_store != null) Publish();
    }

    private bool PersistWork(TaskWorkClock clock)
    {
        if (_store?.Writable != true || _store.Snapshot.FirstOrDefault(p => p.Id == clock.Task) is not { IsTask: true, Done: false } entry)
            return false;
        int seconds = clock.WholeSeconds;
        if (seconds <= entry.TotalLoggedSeconds) return true;
        try
        {
            _store.Put(entry with { LoggedMinutes = seconds / 60, LoggedExtraSeconds = seconds % 60 });
            return true;
        }
        catch (Exception error) when (IsStorageError(error)) { SaveFailed(); return false; }
    }
}
