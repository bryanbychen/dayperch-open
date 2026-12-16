// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Dayperch.Core;

namespace Dayperch.App;

public sealed partial class CalendarViewsPane
{
    internal const string InboxFormat = "Dayperch.TaskInbox.LiveDrop.v1";
    private readonly Expander _inbox = new() { IsExpanded = true, Margin = new(0, 4, 0, 0) };
    private readonly ListBox _inboxList = new() { MinWidth = 150, MaxHeight = 94, MaxWidth = 420 };
    private readonly Button _inboxEdit = new() { MinHeight = 34, Margin = new(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _inboxHint = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 3, 0, 5) };
    private Point? _inboxStart;
    private PlanEntry? _inboxStartTask;
    private Guid? _inboxDragId;
    private string? _inboxToken;
    internal event Action<Guid>? TaskOpenRequested;
    internal event Action<Guid, CalendarSlot>? TaskDropRequested;
    internal ListBox TaskInboxList => _inboxList;
    internal Button TaskInboxSchedule => _inboxEdit;
    private readonly Button _practiceSecond = new() { Visibility = Visibility.Collapsed, MinHeight = 34, Margin = new(0, 4, 0, 3) };
    private PlanEntry? _inboxPractice;
    private bool? _originalInboxExpansion;
    internal Button PracticeSecondButton => _practiceSecond;
    internal int PracticeBlockCount => _inboxPractice == null ? 0 : TaskSchedule.Blocks(_inboxPractice).Length;
    internal event Action<int>? PracticeScheduled;

    internal void BeginInboxPractice(bool startWithBlock)
    {
        if (_inboxPractice == null || !startWithBlock)
        {
            _originalInboxExpansion ??= _inbox.IsExpanded;
            _inboxPractice = new(Guid.NewGuid(), FocusedDay.AddDays(1), L.T("Tour.SandboxTask"),
                TimeSpan.FromHours(17), true, false);
        }
        _inbox.IsExpanded = true;
        _calendar.Visibility = _category.Visibility = Visibility.Collapsed;
        foreach (var control in new UIElement[] { _before, _today, _after, _date, _view, _new, _undo, _calendar, _category })
            control.IsHitTestVisible = false;
        if (startWithBlock && PracticeBlockCount == 0)
            _inboxPractice = TaskSchedule.AddBlock(_inboxPractice, TaskScheduleDefaults.At(_inboxPractice, FocusedDay.AddHours(9)));
        Switch(CalendarViewMode.Week, FocusedDay, persist: false);
    }

    internal void EndInboxPractice()
    {
        if (_inboxPractice == null) return;
        _inboxPractice = null;
        if (_originalInboxExpansion is bool expanded) _inbox.IsExpanded = expanded;
        _originalInboxExpansion = null;
        _calendar.Visibility = _category.Visibility = Visibility.Visible;
        _time.ClearInboxPreview();
        foreach (var control in new UIElement[] { _before, _today, _after, _date, _view, _new, _undo, _calendar, _category })
            control.IsHitTestVisible = true;
        Draw();
    }

    internal bool PickPracticeBlock(CalendarDisplayEvent item)
    {
        if (_inboxPractice == null || item.LocalId != _inboxPractice.Id) return false;
        AddPracticeBlock();
        return true;
    }

    private void AddPracticeBlock(CalendarSlot? slot = null)
    {
        if (_inboxPractice is not { } practice || PracticeBlockCount >= 2) return;
        var first = TaskSchedule.Blocks(practice).FirstOrDefault();
        var defaultStart = first == null ? FocusedDay.AddHours(9) : first.End.AddMinutes(30);
        var next = TaskSchedule.AddBlock(practice, slot ?? TaskScheduleDefaults.At(practice, defaultStart));
        if (next == null) return;
        _inboxPractice = next;
        Draw();
        PracticeScheduled?.Invoke(PracticeBlockCount);
    }

    private void SetUpTaskInbox(Panel parent)
    {
        var layout = new StackPanel();
        _inbox.SetResourceReference(ForegroundProperty, SystemParameters.HighContrast ? SystemColors.WindowTextBrushKey : "Text");
        _inboxHint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        layout.Children.Add(_inboxHint);
        layout.Children.Add(_practiceSecond);
        _practiceSecond.Click += (_, _) => AddPracticeBlock();
        var controls = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_inboxEdit, Dock.Right);
        controls.Children.Add(_inboxEdit);
        controls.Children.Add(_inboxList);
        layout.Children.Add(controls);
        _inbox.Content = layout;
        parent.Children.Add(_inbox);
        _inboxList.SetResourceReference(BackgroundProperty, "Surface");
        _inboxList.SetResourceReference(ForegroundProperty, "Text");
        TypographyPolicy.UseReadingFont(_inboxList);
        ScrollViewer.SetHorizontalScrollBarVisibility(_inboxList, ScrollBarVisibility.Disabled);
        _inboxList.SelectionChanged += (_, _) => _inboxEdit.IsEnabled = _inboxList.SelectedItem != null;
        _inboxEdit.Click += (_, _) => OpenSelectedInboxTask();
        _inboxList.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            OpenSelectedInboxTask();
            e.Handled = true;
        };
        _inboxList.MouseDoubleClick += (_, _) => OpenSelectedInboxTask();
        _inboxList.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is not DependencyObject source ||
                ItemsControl.ContainerFromElement(_inboxList, source) is not ListBoxItem row ||
                row.Content is not CalendarViewChoice<PlanEntry> choice || e.ClickCount != 1)
                return;
            _inboxStart = e.GetPosition(_inboxList);
            _inboxStartTask = choice.Value;
        };
        _inboxList.PreviewMouseLeftButtonUp += (_, _) => { _inboxStart = null; _inboxStartTask = null; };
        _inboxList.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || _inboxStart is not Point start || _inboxStartTask is not { } task) return;
            Point now = e.GetPosition(_inboxList);
            if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _inboxStart = null;
            _inboxStartTask = null;
            if (GuideNavigation && _inboxPractice == null) return;
            _inboxDragId = task.Id;
            _inboxToken = Guid.NewGuid().ToString("N");
            var data = new DataObject();
            data.SetData(InboxFormat, _inboxToken, autoConvert: false);
            try { _ = DragDrop.DoDragDrop(_inboxList, data, DragDropEffects.Move); }
            finally { _inboxToken = null; _inboxDragId = null; _time.ClearInboxPreview(); }
            e.Handled = true;
        };
        _time.GetInboxTask = data =>
        {
            if ((GuideNavigation && _inboxPractice == null) || _inboxToken == null || _inboxDragId is not Guid active ||
                !data.GetDataPresent(InboxFormat, false) || data.GetData(InboxFormat, false) as string != _inboxToken)
                return null;
            if (_inboxPractice is { } example) return example.Id == active && PracticeBlockCount == 0 ? example : null;
            return _plans.FirstOrDefault(task => task.Id == active && task.IsTask && !task.Done && TaskSchedule.Slot(task) == null);
        };
        _time.InboxDropRequested += (id, slot) =>
        {
            if (_inboxPractice is { } example)
            {
                if (id == example.Id && PracticeBlockCount == 0) AddPracticeBlock(slot);
                return;
            }
            if (!GuideNavigation) TaskDropRequested?.Invoke(id, slot);
        };
    }

    private void OpenSelectedInboxTask()
    {
        if (_inboxList.SelectedItem is not CalendarViewChoice<PlanEntry> choice) return;
        if (_inboxPractice is { } example)
        {
            if (example.Id == choice.Value.Id && PracticeBlockCount == 0) AddPracticeBlock();
            return;
        }
        if (!GuideNavigation) TaskOpenRequested?.Invoke(choice.Value.Id);
    }

    private void SetInboxLabels()
    {
        _inboxEdit.Content = L.T("TaskInbox.Schedule");
        _practiceSecond.Content = L.T("Tour.AddPracticeBlock");
        AutomationProperties.SetName(_inboxList, L.T("TaskInbox.Title"));
    }

    private void RefreshTaskInbox()
    {
        var source = (_calendar.SelectedItem as CalendarViewChoice<Guid?>)?.Value;
        _inbox.Visibility = _concealPresentation || Mode == CalendarViewMode.Month || (GuideNavigation && _inboxPractice == null) ||
            (_inboxPractice == null && source != null && source != CalendarProjection.PersonalKey) ? Visibility.Collapsed : Visibility.Visible;
        _practiceSecond.Visibility = !_concealPresentation && _inboxPractice != null && PracticeBlockCount == 1 ? Visibility.Visible : Visibility.Collapsed;
        Guid? selected = (_inboxList.SelectedItem as CalendarViewChoice<PlanEntry>)?.Value.Id;
        string? category = (_category.SelectedItem as CalendarViewChoice<string?>)?.Value;
        var inboxTasks = _concealPresentation ? [] : _inboxPractice is { } example ? new[] { example with { Title = L.T("Tour.SandboxTask") } }
            : _plans.Where(task => _categories.Visible(task.Category) &&
                (category == null || string.Equals(category, task.Category, StringComparison.OrdinalIgnoreCase)));
        var choices = inboxTasks.Where(task => task.IsTask && !task.Done && TaskSchedule.Slot(task) == null)
            .OrderBy(task => task.Day).ThenBy(task => task.Time).ThenBy(task => task.Title, StringComparer.CurrentCulture)
            .Select(task => new CalendarViewChoice<PlanEntry>(task,
                L.T("TaskInbox.Row", task.Title, TaskScheduleDefaults.Due(task)))).ToArray();
        _inbox.Header = L.T("TaskInbox.Count", choices.Length);
        _inboxList.ItemsSource = choices;
        _inboxList.SelectedItem = _inboxPractice != null ? choices.FirstOrDefault() :
            choices.FirstOrDefault(choice => choice.Value.Id == selected);
        _inboxList.Visibility = choices.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _inboxEdit.Visibility = _inboxList.Visibility;
        _inboxHint.Text = L.T(_inboxPractice == null ? (choices.Length == 0 ? "TaskInbox.Empty" : "TaskInbox.Hint") :
            PracticeBlockCount == 0 ? "Tour.InboxPractice.Title" : "Tour.BlockPractice.Title");
        _inboxEdit.IsEnabled = _inboxList.SelectedItem != null;
    }
}

internal static class TaskScheduleDefaults
{
    internal static CalendarSlot At(PlanEntry task, DateTime time)
    {
        var local = DateTime.SpecifyKind(time, DateTimeKind.Unspecified);
        int minutes = task.PlannedMinutes <= 0 ? 30 : Math.Clamp(task.PlannedMinutes, 15, 240);
        return new(local, local.AddMinutes(minutes));
    }

    internal static TaskWorkBlock[] WorkBlocksOn(PlanEntry task, DateTime day) =>
        TaskSchedule.Blocks(task).Where(span => span.Start < day.Date.AddDays(1) && span.End > day.Date).ToArray();

    internal static bool WorkOnDay(PlanEntry task, DateTime day) => WorkBlocksOn(task, day).Length > 0;

    internal static bool HasTaskOnDay(PlanEntry task, DateTime day) =>
        task.IsTask && (task.Day.Date == day.Date || WorkOnDay(task, day));

    internal static string Due(PlanEntry task)
    {
        var due = task.Day.Date + task.Time.GetValueOrDefault();
        return due.ToString(task.Time.HasValue ? "g" : "d", L.Culture);
    }
}
