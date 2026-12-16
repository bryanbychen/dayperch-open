// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Windows;
using Dayperch.Core;

namespace Dayperch.App;

public partial class ControlCenter
{
    private CalendarLocalAdjustment? _lastCalendarAdjustment;

    private void SetUpCalendarViews()
    {
        CalendarViews.EventInvoked += OpenCalendarViewEvent;
        CalendarViews.CreateRequested += slot => EditCalendarViewEvent(null, slot);
        CalendarViews.ChangeRequested += MoveCalendarViewEvent;
        CalendarViews.UndoRequested += UndoCalendarViewAdjustment;
        CalendarViews.MonthSourcesRequested += OpenMonthSourceSettings;
        CalendarViews.TaskOpenRequested += id => OpenTaskSchedule(id);
        CalendarViews.TaskDropRequested += (id, slot) => MoveTaskSchedule(id, slot, null);
        Editor.EditCalendarSeriesRequested += entry => EditCalendarViewEvent(entry, OriginalSlot(entry));
    }

    private void RefreshCalendarViews()
    {
        if (CalendarViewsTab?.IsChecked != true || CalendarViews == null) return;
        var saved = _app.Saved;
        CalendarViews.SetSources(ActiveSources.ToArray(), _personal, new CategoryMap(saved.CategoryRules), saved.FirstDay);
        RefreshMonthSourceStatus();
    }

    private void OpenMonthSourceSettings()
    {
        if (TourActive) return;
        PrepareSettings().CalendarsTab.IsChecked = true;
        OpenSettings();
    }

    private void RefreshMonthSourceStatus()
    {
        if (CalendarViewsTab?.IsChecked != true || CalendarViews == null) return;
        bool failed = _library is { FailedCount: > 0 } ||
            _importStatusKey is "Import.Blocked" or "Import.RefreshFailed" or "Import.RefreshBoth" ||
            _loaded.Any(source => _failures.ContainsKey(source.Source.Id) || _batch?.Failed(source.Source.Id) == true);
        CalendarViews.SetMonthSourceFailure(failed);
    }

    private void OpenCalendarViewEvent(CalendarDisplayEvent item)
    {
        if (_app.ScreenPrivacy) return;
        if (TourActive)
        {
            CalendarViews.PickPracticeBlock(item);
            return;
        }
        if (item.IsTask && item.LocalId is Guid taskId) { OpenTaskSchedule(taskId, item.WorkBlockId); return; }
        bool hasGoogleAction = CanOpenGooglePreview && item.Key.StartsWith("source/dayperch-google/", StringComparison.Ordinal);
        var option = CalendarEditWindow.Details(this, item, hasGoogleAction, item.LocalNote);
        if (option == "google") { OpenGooglePreview(this, new RoutedEventArgs()); return; }
        if (item.LocalId is not Guid id || _personal.FirstOrDefault(x => x.Id == id && !x.IsTask) is not { } original) return;
        if (option == "edit")
        {
            EditCalendarViewEvent(original, OriginalSlot(original));
        }
        else if (option == "delete")
        {
            string prompt = L.T(original.Repeat == CalendarRepeat.None ? "Intro.DeletePrompt" : "CalView.DeleteSeriesPrompt", original.Title);
            if (MessageBox.Show(this, prompt, L.T("CalView.Details"), MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) == MessageBoxResult.Yes && !Editor.SaveCalendarViewEntry(null, original))
                CalendarSaveError();
        }
    }

    private static CalendarSlot OriginalSlot(PlanEntry entry)
    {
        var start = entry.Day.Date + entry.Time.GetValueOrDefault();
        return new(start, entry.End ?? start.AddMinutes(entry.Time.HasValue ? 30 : 1440), !entry.Time.HasValue);
    }

    private void EditCalendarViewEvent(PlanEntry? previous, CalendarSlot slot)
    {
        if (TourActive || _app.ScreenPrivacy) return;
        CalendarEditWindow.Edit(this, previous, slot, new CategoryMap(_app.Saved.CategoryRules), CategoryNames(),
            entry => Editor.CalendarViewSaveFailure(entry, previous));
    }

    private void MoveCalendarViewEvent(CalendarDisplayEvent item, CalendarSlot slot)
    {
        if (TourActive || _app.ScreenPrivacy || !CalendarTimeGrid.CanAdjust(item) || item.LocalId is not Guid id) return;
        if (item.IsTask) { MoveTaskSchedule(id, slot, item); return; }
        var adjustment = CalendarLocalAdjustment.Create(_personal.FirstOrDefault(x => x.Id == id), item, slot);
        if (adjustment == null || !Editor.SaveCalendarViewEntry(adjustment.After, adjustment.Before))
        {
            CalendarViews.ShowChangeStatus("CalView.AdjustRejected", _lastCalendarAdjustment != null);
            return;
        }
        _lastCalendarAdjustment = adjustment;
        CalendarViews.ShowChangeStatus("CalView.AdjustSaved", true);
        CalendarViews.TimeGrid.FocusTimeline();
    }

    private void UndoCalendarViewAdjustment()
    {
        if (TourActive || _lastCalendarAdjustment is not { } latest) return;
        // SaveCalendarViewEntry checks the exact current revision, so Undo never overwrites later edits.
        _lastCalendarAdjustment = null;
        bool restored = latest.Before.IsTask
            ? Editor.SaveTaskSchedules([latest.After], [latest.Before])
            : Editor.SaveCalendarViewEntry(latest.Before, latest.After);
        CalendarViews.ShowChangeStatus(restored ? "CalView.AdjustUndone" : "CalView.UndoRejected", false);
    }

    private void CalendarSaveError() =>
        MessageBox.Show(this, L.T("CalView.SaveError"), L.T("CalView.Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
}

internal partial class PlanEditor
{
    internal bool SaveCalendarViewEntry(PlanEntry? entry, PlanEntry? previous) =>
        CalendarViewSaveFailure(entry, previous) == null;

    internal string? CalendarViewSaveFailure(PlanEntry? entry, PlanEntry? previous)
    {
        if (TourPracticeActive || (previous != null && _editing == previous.Id) ||
            entry?.IsTask == true || previous?.IsTask == true) return "CalView.SaveError";
        if (_store?.Writable != true) return "Intro.ReadOnly";
        if (previous != null && _store.Snapshot.FirstOrDefault(x => x.Id == previous.Id) != previous)
            return "CalView.SaveError";
        try
        {
            if (entry != null) _store.Put(entry);
            else if (previous != null) _store.Remove(previous.Id);
            else return "CalView.SaveError";
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            return _store.Writable ? "Intro.SaveFailed" : "Intro.ReadOnly";
        }
        Publish();
        return null;
    }
}

