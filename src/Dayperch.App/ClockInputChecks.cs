// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Dayperch.Core;

namespace Dayperch.App;

internal static class ClockInputChecks
{
    internal static void Run(App app, string root, Action<bool, string> require, Action<FrameworkElement, int, int, string> capture)
    {
        var owner = app.Center;
        var seed = new DateTime(2030, 7, 3);
        var control = new ClockInput { Text = "15:32" };
        control.ApplyTemplate();
        control.Measure(new Size(150, 40));
        control.Arrange(new Rect(0, 0, 150, 40));
        require(!control.IsReadOnly && control.Template.FindName("PART_ContentHost", control) is ScrollViewer &&
            control.Template.FindName("PART_ClockButton", control) is Button { Focusable: true } open &&
            AutomationProperties.GetName(open) == L.T("ClockPicker.Open") &&
            ClockInput.TryReadClock("１５：３２", out var digits) && digits.TotalMinutes == 15 * 60 + 32 &&
            !ClockInput.TryReadClock("24:00", out _) && !ClockInput.TryReadClock("16:60", out _),
            "actual WPF clock keeps its editable text host, keyboard-accessible adjacent button and precise full-width text parsing");

        var popup = (Popup)control.Template.FindName("PART_ClockPopup", control);
        var hour = (ComboBox)control.Template.FindName("PART_Hours", control);
        var minute = (ComboBox)control.Template.FindName("PART_Minutes", control);
        var apply = (Button)control.Template.FindName("PART_ClockApply", control);
        var cancel = (Button)control.Template.FindName("PART_ClockCancel", control);
        control.LoadChoices();
        require(hour.Items.Count == 24 && minute.Items.Count == 13 && Equals(minute.SelectedValue, 32) &&
            ClockInput.MinuteChoices(32).SequenceEqual(new[] { 0, 5, 10, 15, 20, 25, 30, 32, 35, 40, 45, 50, 55 }) &&
            ClockInput.QuickMinuteStep == CalendarTimeGridLayout.SnapMinutes &&
            AutomationProperties.GetName(hour) == L.T("ClockPicker.Hour") && AutomationProperties.GetName(minute) == L.T("ClockPicker.Minute"),
            "native quick lists include 24 hours and five-minute choices plus the current exact non-rounded minute");
        Click(apply);
        require(control.Text == "15:32", "accepting the quick list unchanged preserves the exact typed minute");
        hour.SelectedValue = 16;
        minute.SelectedValue = 45;
        Click(cancel);
        require(control.Text == "15:32", "cancelling changed quick choices does not mutate the editable text");
        Click(apply);
        require(control.Text == "16:45", "the real Apply button puts the explicitly selected hour and minute into the input");
        control.Text = "15:32";
        control.LoadChoices();
        capture((FrameworkElement)popup.Child, 260, 196, "exact-time-picker.png");

        string folder = Path.Combine(root, "exact-clock-fixture");
        var local = new PlanEditor();
        local.Initialize(folder);
        int accepted = 0;
        var slot = new CalendarSlot(seed.AddHours(15), seed.AddHours(17));
        var eventForm = CalendarEditWindow.CreateEditor(owner, null, slot, new CategoryMap(), [],
            row => local.CalendarViewSaveFailure(row, null), _ => accepted++);
        try
        {
            var clocks = Logical(eventForm).OfType<ClockInput>().ToArray();
            var title = Find<TextBox>(eventForm, "CalendarEntryTitle");
            title.Text = "Fictional exact event";
            clocks[0].Text = "15:32";
            clocks[1].Text = "16:47";
            Click(Find<Button>(eventForm, "CalendarEntrySave"));
        }
        finally { eventForm.Close(); }

        var inspect = new PlanStore(folder);
        inspect.Load();
        var original = inspect.Snapshot.Single();
        require(accepted == 1 && original.Time == new TimeSpan(15, 32, 0) && original.End == seed.AddHours(16).AddMinutes(47),
            "Calendar Views Save writes off-step start and end unchanged to the encrypted local file");
        var reopen = CalendarEditWindow.CreateEditor(owner, original,
            new(seed.Add(original.Time!.Value), original.End!.Value), new CategoryMap(), [],
            row => local.CalendarViewSaveFailure(row, original), _ => accepted++);
        try
        {
            require(Logical(reopen).OfType<ClockInput>().Select(c => c.Text).SequenceEqual(["15:32","16:47"]),
                "reopening a real calendar event editor shows both previously saved exact minutes");
            Find<TextBox>(reopen, "CalendarEntryTitle").Text = "Fictional renamed only";
            Click(Find<Button>(reopen, "CalendarEntrySave"));
        }
        finally { reopen.Close(); }
        inspect.Load();
        var renamed = inspect.Snapshot.Single();
        require(accepted == 2 && renamed.Id == original.Id && renamed.Time == original.Time && renamed.End == original.End,
            "editing a calendar event title does not change its exact times or identity");

        local.SelectDay(seed);
        local.Edit(renamed);
        local.PlanTitle.Text = "Fictional renamed from homepage";
        Click(local.SavePlan);
        inspect.Load();
        var homepage = inspect.Snapshot.Single();
        require(local.PlanTime is ClockInput && local.PlanEnd is ClockInput && homepage.Id == original.Id &&
            homepage.Title == "Fictional renamed from homepage" && homepage.Time == original.Time && homepage.End == original.End,
            "homepage Calendar & tasks shares the editable picker and preserves exact minutes during a title-only save");

        var task = new PlanEntry(Guid.NewGuid(), seed.AddDays(2), "Fictional task", TimeSpan.FromHours(17), true, false);
        inspect.Put(task);
        local.Initialize(folder);
        var taskForm = TaskScheduleWindow.CreateEditor(owner, task,
            new(seed.AddHours(23), seed.AddDays(1).AddHours(1)), null,
            chosen => chosen is { } span && TaskSchedule.AddBlock(task, span) is { } addition &&
                local.SaveTaskSchedules([task], [addition]), (_, _) => accepted++);
        try
        {
            Find<DatePicker>(taskForm, "TaskSchedule.DialogStartDate").Text = seed.ToString("d", L.Culture);
            Find<DatePicker>(taskForm, "TaskSchedule.DialogEndDate").Text = seed.AddDays(1).ToString("d", L.Culture);
            Find<ClockInput>(taskForm, "TaskSchedule.DialogStartTime").Text = "23:57";
            Find<ClockInput>(taskForm, "TaskSchedule.DialogEndTime").Text = "00:32";
            Click(Find<Button>(taskForm, "TaskSchedule.DialogSave"));
        }
        finally { taskForm.Close(); }
        inspect.Load();
        var loadedTask = inspect.Snapshot.Single(x => x.Id == task.Id);
        var work = TaskSchedule.Blocks(loadedTask).Single();
        require(accepted == 3 && work.Start == seed.AddHours(23).AddMinutes(57) && work.End == seed.AddDays(1).AddMinutes(32) &&
            loadedTask.Day == task.Day && loadedTask.Time == task.Time,
            "work-block form keeps exact cross-midnight time and original task deadline after disk reload");

        require(L.Languages.All(lang => L.HasNativeKey(lang.Code, "ClockPicker.Open") && L.HasNativeKey(lang.Code, "ClockPicker.Hour") &&
            L.HasNativeKey(lang.Code, "ClockPicker.Minute") && L.HasNativeKey(lang.Code, "ClockPicker.Apply") &&
            L.HasNativeKey(lang.Code, "ClockPicker.Hint")), "time picker has native text for all eight shipped languages");
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static T Find<T>(DependencyObject root, string key) where T : DependencyObject =>
        Logical(root).OfType<T>().Single(element => AutomationProperties.GetAutomationId(element) == key);
    private static IEnumerable<DependencyObject> Logical(DependencyObject node)
    {
        yield return node;
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            foreach (var next in Logical(child)) yield return next;
    }
}
