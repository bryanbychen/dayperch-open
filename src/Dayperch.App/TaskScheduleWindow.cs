// SPDX-License-Identifier: Apache-2.0
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dayperch.Core;

namespace Dayperch.App;

internal static class TaskScheduleWindow
{
    internal sealed record Result(CalendarSlot? Slot, bool ToggleCompletion = false, bool AddAnother = false);

    internal static CalendarSlot? ParseSlot(DateTime? startDay, string startText, DateTime? endDay, string endText)
    {
        if (startDay is null || endDay is null ||
            !ClockInput.TryReadClock(startText, out var startTime) || !ClockInput.TryReadClock(endText, out var endTime))
            return null;
        var start = DateTime.SpecifyKind(startDay.Value.Date + startTime, DateTimeKind.Unspecified);
        var end = DateTime.SpecifyKind(endDay.Value.Date + endTime, DateTimeKind.Unspecified);
        return end > start && end - start <= TimeSpan.FromDays(1) ? new(start, end) : null;
    }

    internal static Result? Edit(Window owner, PlanEntry task, CalendarSlot initial, Guid? existingBlock, Func<CalendarSlot?, bool> persist)
    {
        if (!task.IsTask) return null;
        Result? result = null;
        var window = CreateEditor(owner, task, initial, existingBlock, persist, (dialog, value) =>
        { result = value; dialog.DialogResult = true; });
        window.ShowDialog();
        return result;
    }

    internal static Window CreateEditor(Window owner, PlanEntry task, CalendarSlot initial, Guid? existingBlock,
        Func<CalendarSlot?, bool> persist, Action<Window, Result> accepted)
    {
        var panel = new StackPanel { Margin = new(20) };
        var caption = new WindowCaption();
        var chrome = new Grid();
        chrome.RowDefinitions.Add(new() { Height = GridLength.Auto });
        chrome.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        chrome.Children.Add(caption);
        Grid.SetRow(scroll, 1);
        chrome.Children.Add(scroll);
        var win = new Window
        {
            Owner = owner, Title = L.T("TaskSchedule.DialogTitle"),
            Width = Math.Min(470, SystemParameters.WorkArea.Width), SizeToContent = SizeToContent.Height,
            MaxHeight = Math.Max(180, SystemParameters.WorkArea.Height - 24),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = chrome, ShowInTaskbar = false
        };
        win.SetResourceReference(Control.BackgroundProperty, "Surface");
        win.SetResourceReference(Control.ForegroundProperty, "Text");
        win.SetResourceReference(Control.FontFamilyProperty, "UiFamily");
        caption.Attach(win, chrome);

        var taskName = new TextBlock { Text = task.Title, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        TypographyPolicy.UseReadingFont(taskName);
        panel.Children.Add(taskName);
        var due = TaskScheduleDefaults.Due(task);
        panel.Children.Add(new TextBlock
        {
            Text = L.T("TaskSchedule.DialogDeadline", due), TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 14)
        });
        var count = TaskSchedule.Blocks(task).Length;
        if (count > 0)
            panel.Children.Add(new TextBlock { Text = L.T("TaskBlocks.Count", count), TextWrapping = TextWrapping.Wrap });
        var startDate = new DatePicker { SelectedDate = initial.Start.Date };
        var endDate = new DatePicker { SelectedDate = initial.End.Date };
        bool dateInvalid = false;
        startDate.DateValidationError += (_, _) => dateInvalid = true;
        endDate.DateValidationError += (_, _) => dateInvalid = true;
        var startTime = Clock(initial.Start);
        var endTime = Clock(initial.End);

        AddField("TaskSchedule.DialogStartDate", startDate);
        AddField("TaskSchedule.DialogStartTime", startTime);
        AddField("TaskSchedule.DialogEndDate", endDate);
        AddField("TaskSchedule.DialogEndTime", endTime);

        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(status, "TaskSchedule.WriteStatus");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Assertive);
        panel.Children.Add(status);
        var actions = new WrapPanel { Margin = new(0, 12, 0, 0) };
        panel.Children.Add(actions);
        var save = AddButton("TaskSchedule.DialogSave", () =>
        {
            // Moving focus commits typed DatePicker text before checking its parsed date.
            var slot = !dateInvalid &&
                DateTime.TryParse(startDate.Text, L.Culture, DateTimeStyles.None, out var start) &&
                DateTime.TryParse(endDate.Text, L.Culture, DateTimeStyles.None, out var end)
                ? ParseSlot(start, startTime.Text, end, endTime.Text) : null;
            dateInvalid = false;
            if (slot is null)
            {
                status.Text = L.T("TaskSchedule.DialogInvalid");
                return;
            }
            var clockIssue = LocalClockSafety.Check(slot);
            if (clockIssue != LocalClockIssue.None) { status.Text = L.T("LocalClock." + clockIssue); return; }
            if ((existingBlock is Guid id ? TaskSchedule.ChangeBlock(task, id, slot) : TaskSchedule.AddBlock(task, slot)) == null)
            { status.Text = L.T("TaskBlocks.Conflict"); return; }
            SaveBlock(slot);
        });
        save.IsDefault = true;
        AddButton(task.Done ? "TaskSchedule.DialogReopen" : "TaskSchedule.DialogComplete", () => Finish(new(null, true)));
        if (existingBlock.HasValue)
        {
            AddButton("TaskBlocks.Remove", () => SaveBlock(null));
            if (!task.Done && count < 64) AddButton("TaskBlocks.Add", () => Finish(new(null, AddAnother: true)));
        }
        var cancel = AddButton("TaskSchedule.DialogCancel", () => win.DialogResult = false);
        cancel.IsCancel = true;
        win.Loaded += (_, _) => startDate.Focus();
        return win;

        void SaveBlock(CalendarSlot? slot)
        {
            if (persist(slot)) { Finish(new(slot)); return; }
            status.Text = L.T("TaskInbox.SaveFailed");
            status.BringIntoView();
        }
        void Finish(Result value) => accepted(win, value);
        Button AddButton(string key, Action invoke)
        {
            var button = new Button { Content = L.T(key), MinHeight = 34, Padding = new(10, 4, 10, 4), Margin = new(0, 0, 8, 8) };
            AutomationProperties.SetAutomationId(button, key);
            button.Click += (_, _) => invoke();
            actions.Children.Add(button);
            return button;
        }
        void AddField(string key, Control field)
        {
            field.Language = System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag);
            field.MinHeight = 32;
            var label = new Label { Content = L.T(key), Target = field };
            label.SetResourceReference(Control.ForegroundProperty, "Text");
            AutomationProperties.SetName(field, L.T(key));
            AutomationProperties.SetAutomationId(field, key);
            panel.Children.Add(label); panel.Children.Add(field);
        }
    }

    private static ClockInput Clock(DateTime time) =>
        new() { Text = time.ToString("HH:mm", CultureInfo.InvariantCulture), MaxLength = 5 };
}
