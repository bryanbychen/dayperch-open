// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;

namespace Dayperch.App;

internal static class TaskScheduleChecks
{
    internal static void Run(string path, Action<bool, string> require)
    {
        string folder = Path.Combine(path, "synthetic-task-schedule");
        var day = new DateTime(2026, 12, 18);
        var task = new PlanEntry(Guid.NewGuid(), day, "Synthetic deadline", TimeSpan.FromHours(16), true, false);
        var slot = new CalendarSlot(day.AddDays(-1).AddHours(23), day.AddMinutes(15));
        var store = new PlanStore(folder);
        store.Load();
        store.Put(task);
        var next = TaskSchedule.Change(task, slot)!;
        require(store.TryReplace([task], [next]), "task schedule updates the original task in one write");
        var reopened = new PlanStore(folder);
        reopened.Load();
        require((reopened.Snapshot.Single() with { WorkBlocks = next.WorkBlocks }) == next &&
            TaskSchedule.Blocks(reopened.Snapshot.Single()).SequenceEqual(TaskSchedule.Blocks(next)) &&
            next.Day == task.Day && next.Time == task.Time &&
            TaskSchedule.Slot(next) == slot, "one overnight scheduled task survives disk reload and retains its deadline");
        require(!reopened.TryReplace([task], [next]) && !reopened.TryReplace([next], [next with { Id = Guid.NewGuid() }]) &&
            !reopened.TryReplace([next, next], [task, task]), "schedule batch rejects stale, mismatched and duplicate entries");
        require(TaskSchedule.Change(task, slot with { AllDay = true }) == null &&
            TaskSchedule.Change(task, slot with { End = slot.Start }) == null &&
            TaskSchedule.Change(task, slot with { Start = DateTime.SpecifyKind(slot.Start, DateTimeKind.Utc) }) == null &&
            TaskSchedule.Change(task with { IsTask = false }, slot) == null &&
            !TaskSchedule.Valid(task with { ScheduledStart = slot.Start }) &&
            TaskSchedule.Change(task, slot with { End = slot.Start.AddHours(25) }) == null,
            "schedule rejects all-day, invalid duration, UTC, partial and non-task ranges");
        require(reopened.Toggle(task.Id) && TaskSchedule.Slot(reopened.Snapshot.Single()) == slot,
            "completing a scheduled task preserves the same time block");
        var done = reopened.Snapshot.Single();
        require(reopened.TryReplace([done], [TaskSchedule.Change(done, null)!]), "unscheduling clears only the time block");
        store.Load();
        require(store.Snapshot.Single() == (task with { Done = true }), "unscheduling survives reload retaining the same complete task and deadline");
        var legacy = task with { ScheduledStart = slot.Start, ScheduledEnd = slot.End };
        var extra = new CalendarSlot(day.AddHours(12), day.AddHours(13));
        var multiple = TaskSchedule.AddBlock(legacy, extra)!;
        require(TaskSchedule.Blocks(multiple).Length == 2 && TaskSchedule.Blocks(multiple)[0].Id == task.Id &&
            TaskSchedule.AddBlock(multiple, extra) == null, "multiple work blocks preserve legacy identity and reject overlap");
        require(TaskSchedule.Change(multiple, null) is { } remaining && TaskSchedule.Slot(remaining) == extra,
            "legacy remove clears only the first work block");
        var recurring = multiple with { TaskRepeat = TaskRepeatRule.Weekly, LoggedMinutes = 0 };
        store.Put(recurring);
        require(store.Toggle(task.Id) && store.Snapshot.Length == 2, "weekly completion writes one next occurrence atomically");
        store.Load();
        var follower = store.Snapshot.Single(x => x.Id != task.Id);
        require(follower.Day == day.AddDays(7) && follower.Time == task.Time && !follower.Done &&
            TaskSchedule.Blocks(follower).Length == 0 && TaskSchedule.Blocks(store.Snapshot.Single(x => x.Id == task.Id)).Length == 2,
            "next occurrence retains due time and starts without old work blocks");
        store.Remove(follower.Id);
        require(store.Toggle(task.Id) && store.Toggle(task.Id) && store.Snapshot.Length == 1,
            "re-completion after undo and removal never recreates a generated occurrence");
    }
}
