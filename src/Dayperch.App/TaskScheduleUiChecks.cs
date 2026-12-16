// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dayperch.App;

internal static class TaskScheduleUiChecks
{
    internal static void CheckWindow(Window owner, string directory, Action<bool, string> require)
    {
        var folder = Path.Combine(directory, "schedule-write-draft");
        var day = new DateTime(2030, 7, 3);
        var due = day.AddDays(1);
        var chosen = new CalendarSlot(day.AddHours(10), day.AddHours(11));
        var task = new PlanEntry(Guid.NewGuid(), due, "Fictional task schedule draft", TimeSpan.FromHours(17), true, false);
        var store = new PlanStore(folder);
        store.Load();
        store.Put(task);
        var editor = new PlanEditor();
        editor.Initialize(folder);
        editor.Edit(task);
        int close = 0;
        var now = TaskScheduleWindow.CreateEditor(owner, task, chosen, null, slot => slot != null &&
            TaskSchedule.AddBlock(task, slot) is { } updated && editor.SaveTaskSchedules([task], [updated]),
            (_, _) => close++);
        Prepare(now);
        var time = Find<TextBox>(now, "TaskSchedule.DialogStartTime");
        time.Text = "10:15";
        Click(now, "TaskSchedule.DialogSave");
        require(close == 0 && time.Text == "10:15" && Find<TextBlock>(now, "TaskSchedule.WriteStatus").Text != "",
            "task schedule Save preserves the typed form when the same task has a main editor draft");
        editor.Initialize(folder);
        var other = new PlanStore(folder);
        other.Load();
        var withBlock = TaskSchedule.AddBlock(TaskSchedule.AddBlock(task, chosen)!,
            new CalendarSlot(day.AddHours(13), day.AddHours(14)))!;
        other.Put(withBlock);
        Click(now, "TaskSchedule.DialogSave");
        require(close == 0 && time.Text == "10:15", "actual Save retains draft after the local file revision changes");
        now.Close();

        // A genuine sharing violation denies writing the existing encrypted fixture.
        PlanEntry[] visible = [];
        editor.Updated += items => visible = items;
        editor.Initialize(folder);
        // Use the authoritative entry published by this editor, like ControlCenter does.
        var currentTask = visible.Single();
        var blocks = TaskSchedule.Blocks(currentTask);
        var current = blocks.First();
        var remainingBlock = blocks.Last();
        var remove = TaskScheduleWindow.CreateEditor(owner, currentTask, chosen, current.Id, slot => slot == null &&
            TaskSchedule.RemoveBlock(currentTask, current.Id) is { } updated && editor.SaveTaskSchedules([currentTask], [updated]),
            (_, _) => close++);
        using (var locked = new FileStream(Path.Combine(folder,"plans.dpapi"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Click(remove, "TaskBlocks.Remove");
            require(close == 0 && Find<TextBlock>(remove, "TaskSchedule.WriteStatus").Text != "",
                "cancelling a single task block leaves the actual form open on file I/O refusal");
        }
        Click(remove, "TaskBlocks.Remove");
        store.Load();
        var remaining = store.Snapshot.Single();
        require(close == 1 && remaining.Id == task.Id && remaining.Day == due && remaining.Time == task.Time &&
            TaskSchedule.Blocks(remaining).SequenceEqual([remainingBlock]), "retry closes after deleting only the selected block, retaining task identity and deadline");
        remove.Close();

        void Prepare(Window window)
        {
            string value = day.ToString("d", Dayperch.Core.L.Culture);
            Find<DatePicker>(window, "TaskSchedule.DialogStartDate").Text = value;
            Find<DatePicker>(window, "TaskSchedule.DialogEndDate").Text = value;
        }
        static T Find<T>(DependencyObject window, string key) where T : DependencyObject =>
            Walk(window).OfType<T>().Single(element => System.Windows.Automation.AutomationProperties.GetAutomationId(element) == key);
        static void Click(Window window, string key) => Find<Button>(window, key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static System.Collections.Generic.IEnumerable<DependencyObject> Walk(DependencyObject node)
        {
            yield return node;
            foreach(var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
                foreach(var item in Walk(child)) yield return item;
        }
    }


    internal static void Run(string directory, Action<bool, string> require)
    {
        var enclosingWindowPayload = new DataObject();
        enclosingWindowPayload.SetData(CalendarViewsPane.InboxFormat, "fixture-nonce", false);
        var externalFile = new DataObject(DataFormats.FileDrop, new[] { "fixture.ics" }, false);
        var nonCalendar = new DataObject(DataFormats.FileDrop, new[] { "fixture.txt" }, false);
        require(!ControlCenter.IsFileImportDrag(enclosingWindowPayload) && ControlCenter.IsFileImportDrag(externalFile) &&
            ControlCenter.DroppedImportPath(externalFile) == "fixture.ics" && ControlCenter.DroppedImportPath(nonCalendar) == null,
            "the outer import route leaves private task drags unhandled and recognizes only explicitly dropped ICS files");
        var thursday = new DateTime(2026, 12, 17);
        var friday = thursday.AddDays(1);
        string dropFolder = Path.Combine(directory, "synthetic-ics-drop");
        Directory.CreateDirectory(dropFolder);
        string fakeIcs = Path.Combine(dropFolder, "fictional.ics");
        File.WriteAllText(fakeIcs, "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Drop fixture//EN\r\n" +
            "BEGIN:VEVENT\r\nUID:drop-fixture@example.invalid\r\nDTSTAMP:20261201T000000Z\r\n" +
            "DTSTART:20261217T110000\r\nDTEND:20261217T120000\r\nSUMMARY:Fictional dropped event\r\n" +
            "END:VEVENT\r\nEND:VCALENDAR\r\n");
        var stagedDrop = new DataObject(DataFormats.FileDrop, new[] { fakeIcs }, false);
        var dropLibrary = new CalendarLibrary(new Vault(Path.Combine(dropFolder, "profile")));
        dropLibrary.Load(thursday);
        var verifiedPath = ControlCenter.DroppedImportPath(stagedDrop) ?? throw new InvalidDataException("Expected synthetic ICS drop.");
        dropLibrary.Add(CalendarLibrary.Prepare(verifiedPath, thursday), track: false);
        dropLibrary.Load(thursday);
        require(ControlCenter.IsFileImportDrag(stagedDrop) && dropLibrary.Snapshot.Single().Source.Path == null &&
            dropLibrary.Snapshot.Single().Calendar.ForDay(thursday).Any(entry => entry.Title == "Fictional dropped event"),
            "a genuine file-drop payload still proceeds through the production ICS parser and an isolated encrypted calendar library");
        var weekly = new PlanEntry(Guid.NewGuid(), friday, "Synthetic weekly report", TimeSpan.FromHours(17), true, false, Category: "Work");
        var editor = new PlanEditor();
        var folder = Path.Combine(directory, "schedule-inbox-ui");
        editor.Initialize(folder);
        PlanEntry[] snapshot = [];
        var view = new CalendarViewsPane();
        editor.Updated += items => { snapshot = items; view.SetSources([], items, new CategoryMap(), DayOfWeek.Monday); };
        require(editor.SaveTaskSchedules([], []) == false, "task schedule UI cannot write an empty batch");
        var fixture = new PlanStore(folder);
        fixture.Load();
        fixture.Put(weekly);
        editor.Initialize(folder);
        view.Switch(CalendarViewMode.Day, thursday, persist: false);
        view.Measure(new Size(925, 598));
        view.Arrange(new Rect(0, 0, 925, 598));
        view.UpdateLayout();
        var row = view.TaskInboxList.Items.OfType<CalendarViewChoice<PlanEntry>>().Single();
        require(row.Value.Id == weekly.Id && !view.VisibleEvents.Any() && row.Label.Contains(TaskScheduleDefaults.Due(weekly), StringComparison.Ordinal),
            "unfinished task appears in the inbox with the due date and no phantom calendar event");
        Guid? edit = null;
        view.TaskOpenRequested += id => edit = id;
        view.TaskInboxList.SelectedItem = row;
        view.TaskInboxSchedule.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        require(edit == weekly.Id, "task scheduling button uses the same accessible action as Enter on the inbox row");
        var slot = view.TimeGrid.InboxSlot(weekly, new Point(200, 14 * view.TimeGrid.HourHeight));
        require(slot == new CalendarSlot(thursday.AddHours(14), thursday.AddHours(14.5)) &&
            view.TimeGrid.InboxSlot(weekly, new Point(4, 400)) == null &&
            view.TimeGrid.InboxSlot(weekly with { Done = true }, new Point(200, 450)) == null,
            "task drop uses the actual grid position and rejects the gutter and completed tasks");
        var scheduled = TaskSchedule.Change(weekly, slot)!;
        require(editor.SaveTaskSchedules([weekly], [scheduled]) && view.TaskInboxList.Items.Count == 0 &&
            view.VisibleEvents.Single() is { IsTask: true, TaskDone: false, LocalId: var id } && id == weekly.Id,
            "saving a task block removes it from the inbox and projects one editable calendar item");
        var block = view.VisibleEvents.Single();
        var shifted = CalendarTimeGrid.Shift(block, 0, 15);
        var adjusted = TaskSchedule.Change(scheduled, shifted)!;
        require(editor.SaveTaskSchedules([scheduled], [adjusted]) &&
            view.VisibleEvents.Single().Start == thursday.AddHours(14.25) && snapshot.Single().Day == friday &&
            editor.SaveTaskSchedules([adjusted], [scheduled]), "moving and undoing a task block retain the task ID and Friday deadline");
        var agenda = AgendaOverview.List([], snapshot, new CategoryMap(), thursday, 7);
        require(agenda is [{ Task: true, Start: var begins, End: var ends, Source: var due }] && begins == slot!.Start &&
            ends == slot.End && due.Contains(TaskScheduleDefaults.Due(weekly), StringComparison.Ordinal) &&
            TaskScheduleDefaults.HasTaskOnDay(scheduled, thursday) && TaskScheduleDefaults.HasTaskOnDay(scheduled, friday),
            "future agenda shows one scheduled task with its due time; desktop can reflect work day and deadline");
        editor.Toggle(weekly.Id);
        require(view.VisibleEvents.Single().TaskDone && snapshot.Single().Done &&
            AgendaOverview.List([], snapshot, new CategoryMap(), thursday, 7).Length == 0 &&
            !editor.SaveTaskSchedules([scheduled], [weekly]), "completion reflects across views and a stale undo cannot revert it");
        var completed = snapshot.Single();
        require(editor.SaveTaskSchedules([completed], [TaskSchedule.Change(completed, null)!]),
            "removing the block preserves the completed task");
        var reopened = new PlanStore(folder);
        reopened.Load();
        require(reopened.Snapshot is [{ Done: true, Day: var dueDay, Time: var dueTime, ScheduledStart: null }] &&
            dueDay == friday && dueTime == TimeSpan.FromHours(17) && reopened.Snapshot[0].Id == weekly.Id,
            "after closing and reopening, only the one original task, independent deadline and completion survive");
        require(TaskScheduleWindow.ParseSlot(thursday, "23:30", friday, "01:00") ==
            new CalendarSlot(thursday.AddHours(23.5), friday.AddHours(1)) &&
            TaskScheduleWindow.ParseSlot(thursday, "24:00", friday, "01:00") == null &&
            TaskScheduleWindow.ParseSlot(thursday, "12:00", friday, "12:05") == null,
            "keyboard task date and clock editor validates cross-day, invalid clock and overlong duration");

        var draftStore = new PlanStore(Path.Combine(directory, "repeat-editor"));
        var repeatFolder = Path.Combine(directory, "repeat-editor");
        editor.Initialize(repeatFolder);
        editor.SelectDay(friday);
        editor.AsTask.IsChecked = true;
        editor.PlanTitle.Text = "Fictional daily task";
        editor.TaskRepeatChoice.SelectedIndex = 1;
        editor.SavePlan.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var recurring = snapshot.Single();
        require(recurring.TaskRepeat == TaskRepeatRule.Daily &&
            recurring.Day == friday && editor.TaskRepeatChoice.SelectedIndex == 0 &&
            Dayperch.Core.L.T("TaskBlocks.Repeat") == System.Windows.Automation.AutomationProperties.GetName(editor.TaskRepeatChoice),
            "daily repeat selector saves through the real task editor and has a keyboard-accessible name");
        var early = new CalendarSlot(thursday.AddHours(9), thursday.AddHours(10));
        var late = new CalendarSlot(thursday.AddHours(14), thursday.AddHours(15));
        var two = TaskSchedule.AddBlock(TaskSchedule.AddBlock(recurring, early)!, late)!;
        require(editor.SaveTaskSchedules([recurring], [two]) &&
            view.VisibleEvents.Length == 2 && view.VisibleEvents.All(e => e.LocalId == recurring.Id) &&
            view.VisibleEvents.Select(e => e.WorkBlockId).Distinct().Count() == 2 && view.TaskInboxList.Items.Count == 0,
            "two distinct calendar time blocks remain linked to one task ID and do not duplicate the inbox task");
        var second = TaskSchedule.Blocks(two).Last();
        var edited = TaskSchedule.ChangeBlock(two, second.Id, late with { End = late.End.AddMinutes(15) })!;
        require(editor.SaveTaskSchedules([two], [edited]) &&
            TaskSchedule.Blocks(snapshot.Single()).First().Start == early.Start && snapshot.Single().Day == friday,
            "editing only the second work block preserves the first one and the original deadline");
        require(editor.SaveTaskSchedules([edited], [TaskSchedule.RemoveBlock(edited, second.Id)!]) &&
            view.VisibleEvents.Single().WorkBlockId == TaskSchedule.Blocks(two).First().Id,
            "removing the selected second work block leaves the first visible without deleting the task");
        editor.Toggle(recurring.Id);
        draftStore.Load();
        require(draftStore.Snapshot.Length == 2 && draftStore.Snapshot.Any(x => x.Id == recurring.Id && x.Done) &&
            draftStore.Snapshot.Any(x => x.Id != recurring.Id && x.Day == friday.AddDays(1) && !x.Done && TaskSchedule.Blocks(x).Length == 0),
            "daily completion adds only one next task with no copied work blocks after reopening the fixture");
        editor.Toggle(recurring.Id);
        editor.Toggle(recurring.Id);
        draftStore.Load();
        require(draftStore.Snapshot.Length == 2, "reopening and completing the same recurring task again never creates a second follower");
    }
}
