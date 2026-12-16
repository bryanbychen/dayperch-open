// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;

namespace Dayperch.App;

public partial class ControlCenter
{
    private void OpenTaskSchedule(Guid id, Guid? blockId = null)
    {
        if (TourActive || _app.ScreenPrivacy || _personal.FirstOrDefault(x => x.Id == id && x.IsTask) is not { } current) return;
        var blocks = TaskSchedule.Blocks(current);
        var existing = blockId.HasValue ? blocks.FirstOrDefault(x => x.Id == blockId) : blocks.FirstOrDefault();
        if (blockId.HasValue && existing == null) return;
        var suggested = existing == null ? TaskScheduleDefaults.At(current, CalendarViews.FocusedDay.AddHours(9))
            : new CalendarSlot(existing.Start, existing.End);
        var action = TaskScheduleWindow.Edit(this, current, suggested, existing?.Id,
            slot => ChangeTaskSchedule(current, existing?.Id, slot));
        if (action is { AddAnother: true })
        {
            var after = existing!.End;
            var start = after.TimeOfDay < TimeSpan.FromHours(21) ? after : after.Date.AddDays(1).AddHours(9);
            action = TaskScheduleWindow.Edit(this, current, TaskScheduleDefaults.At(current, start), null,
                slot => ChangeTaskSchedule(current, null, slot));
            existing = null;
        }
        if (action == null) return;
        if (action.ToggleCompletion) { Editor.Toggle(id); return; }
        if (action.Slot is { } target)
        {
            CalendarViews.Switch(CalendarViews.Mode, target.Start.Date);
            if (CalendarViews.Mode != CalendarViewMode.Month) CalendarViews.TimeGrid.FocusTimeline();
        }
    }

    private void MoveTaskSchedule(Guid id, CalendarSlot slot, CalendarDisplayEvent? origin)
    {
        if (TourActive || _app.ScreenPrivacy || _personal.FirstOrDefault(x => x.Id == id && x.IsTask) is not { } current) return;
        var blocks = TaskSchedule.Blocks(current);
        Guid? blockId = origin?.WorkBlockId;
        if (origin is { } prior)
        {
            var expected = blocks.FirstOrDefault(x => x.Id == blockId);
            if (!prior.IsTask || expected == null || prior.Start != expected.Start || prior.End != expected.End)
            { CalendarViews.ShowChangeStatus("CalView.AdjustRejected", _lastCalendarAdjustment != null); return; }
        }
        else if (current.Done || blocks.Length != 0) return;
        if (ChangeTaskSchedule(current, blockId, slot)) CalendarViews.TimeGrid.FocusTimeline();
    }

    private bool ChangeTaskSchedule(PlanEntry current, Guid? blockId, CalendarSlot? slot)
    {
        if (slot is { } proposed)
        {
            var issue = LocalClockSafety.Check(proposed);
            if (issue != LocalClockIssue.None) { CalendarViews.ShowClockIssue(issue); return false; }
        }
        var block = blockId.HasValue ? TaskSchedule.Blocks(current).FirstOrDefault(w => w.Id == blockId) : null;
        if (block != null && slot == new CalendarSlot(block.Start, block.End)) return true;
        var replacement = (blockId, slot) switch
        {
            (Guid selected, CalendarSlot next) => TaskSchedule.ChangeBlock(current, selected, next),
            (Guid selected, null) => TaskSchedule.RemoveBlock(current, selected),
            (null, CalendarSlot next) => TaskSchedule.AddBlock(current, next),
            _ => null
        };
        if (replacement == null || !Editor.SaveTaskSchedules([current], [replacement]))
        {
            CalendarViews.ShowChangeStatus(replacement == null ? "TaskBlocks.Conflict" : "TaskInbox.SaveFailed",
                _lastCalendarAdjustment != null);
            return false;
        }
        _lastCalendarAdjustment = new(current, replacement);
        CalendarViews.ShowChangeStatus(slot == null ? "TaskInbox.Removed" : "TaskInbox.Saved", true);
        return true;
    }
}

internal partial class PlanEditor
{
    internal bool SaveTaskSchedules(PlanEntry[] expected, PlanEntry[] replacements)
    {
        if (TourPracticeActive || _store?.Writable != true || expected.Any(item => item.Id == _editing)) return false;
        try { if (!_store.TryReplace(expected, replacements)) return false; }
        catch (Exception ex) when (IsStorageError(ex)) { return false; }
        Publish();
        return true;
    }
}
