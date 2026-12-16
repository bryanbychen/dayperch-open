// SPDX-License-Identifier: Apache-2.0
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using Dayperch.Core;
using Forms = System.Windows.Forms;

namespace Dayperch.App;

public partial class App
{
    internal bool ScreenPrivacy { get; private set; }
    private Forms.ToolStripMenuItem? _presentationTray, _planningTray;

    private void RefreshPlanningTray()
    {
        if (_planningTray != null) _planningTray.Text = L.T("Planning.Entry");
        if (_presentationTray != null) _presentationTray.Text = L.T("Planning.Privacy");
    }

    internal void SetScreenPrivacy(bool enabled)
    {
        if (ScreenPrivacy == enabled) return;
        ScreenPrivacy = enabled;
        if (_presentationTray != null) _presentationTray.Checked = enabled;
        Widget?.Card.RefreshScreenPrivacy();
        Center?.UpdatePresentationCover();
        ScreenPrivacyChanged?.Invoke();
    }
    internal event Action? ScreenPrivacyChanged;
    internal static string PlanningText(string en, string zh) => en switch
    {
        "Working hours and free time" => L.T("Planning.Entry"),
        "Presentation privacy" => L.T("Planning.Privacy"),
        "Show Dayperch again" => L.T("Planning.Unmask"),
        "Dayperch main content is hidden and desktop agenda details are masked. Other windows and screenshots are not protected." => L.T("Planning.MaskHint"),
        "Based on locally available calendars. Missing or stale sources may make these suggestions incomplete." => L.T("Planning.LocalHint"),
        "Leave 15 minutes before and after timed events" => L.T("Planning.Buffer"),
        "Work starts (HH:mm)" => L.T("Planning.WorkStart"),
        "Work ends (HH:mm)" => L.T("Planning.WorkEnd"),
        "Not before (HH:mm)" => L.T("Planning.NotBefore"),
        "Minimum free minutes" => L.T("Planning.Minimum"),
        "Calculate suggestions" => L.T("Planning.Calculate"),
        "Choose a valid date, working interval and minimum duration." => L.T("Planning.Invalid"),
        "No free time found." => L.T("Planning.Empty"),
        "Working days (this session)" => L.T("Planning.Weekdays"),
        "Preview rescheduling unfinished work" => L.T("Planning.PreviewCarry"),
        "Move selected blocks" => L.T("Planning.ApplyCarry"),
        "No eligible work fits the next working day." => L.T("Planning.NoCarry"),
        "Deadlines stay unchanged. Blocks that conflict or fall outside working hours are omitted." => L.T("Planning.CarryHint"),
        "Private item" => L.T("Planning.Private"),
        "Private calendars" => L.T("Planning.PrivateSources"),
        "Nothing moved: plans changed or could not be saved. Preview again." => L.T("Planning.CarryFailed"),
        "Selected blocks moved; deadlines unchanged." => L.T("Planning.CarrySaved"),
        "Working hours" => L.T("Planning.Entry"),
        "Date" => L.T("CalView.Date"),
        _ => L.Chinese ? zh : en
    };

    private void AddPlanningTrayItems()
    {
        if (_menu == null) return;
        _planningTray = new Forms.ToolStripMenuItem(L.T("Planning.Entry"));
        _planningTray.Click += (_, _) => { Open(); Center.OpenWorkingHours(); };
        _menu.Items.Add(_planningTray);
        var privacy = _presentationTray = new Forms.ToolStripMenuItem(PlanningText("Presentation privacy", "投屏隐私模式"))
        { CheckOnClick = true, Checked = ScreenPrivacy };
        privacy.CheckedChanged += (_, _) =>
        {
            SetScreenPrivacy(privacy.Checked);
        };
        _menu.Items.Add(privacy);
    }
}

public partial class ControlCenter
{
    internal Func<PlanEntry[], PlanEntry[], bool>? SavePlanningSchedules { get; set; }
    private void LoadPresentationEntry(object sender, RoutedEventArgs e) => RefreshPresentationCopy();
    private void TogglePresentationPrivacy(object sender, RoutedEventArgs e) => _app.SetScreenPrivacy(!_app.ScreenPrivacy);
    private void OpenWorkingHoursEntry(object sender, RoutedEventArgs e) => OpenWorkingHours();

    private void RefreshPresentationCopy()
    {
        void Label(Button button, string value)
        {
            button.Content = value;
            button.ToolTip = value;
            AutomationProperties.SetName(button, value);
        }
        Label(ScreenPrivacyEnable, L.T("Planning.Privacy"));
        Label(WorkingHoursEntry, L.T("Planning.Entry"));
        ScreenPrivacyDisable.Content = App.PlanningText("Show Dayperch again", "恢复显示 Dayperch");
        PresentationExplanation.Text = App.PlanningText(
            "Dayperch main content is hidden and desktop agenda details are masked. Other windows and screenshots are not protected.",
            "Dayperch 主窗内容暂时隐藏，桌面议程详情已脱敏。此模式不保护其他窗口，也不阻止系统截屏。");
    }

    internal void UpdatePresentationCover()
    {
        RefreshPresentationCopy();
        var enabled = _app.ScreenPrivacy;
        CalendarViews.SetPresentationPrivacy(enabled);
        Scene.Visibility = enabled ? Visibility.Hidden : Visibility.Visible;
        PresentationCover.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (enabled) ScreenPrivacyDisable.Focus();
        else ScreenPrivacyEnable.Focus();
    }

    internal void OpenWorkingHours()
    {
        if (_app.ScreenPrivacy) return;
        var window = CreateWorkingHours();
        window.Owner = this;
        void ClearSensitivePreview() { if (_app.ScreenPrivacy) window.Close(); }
        _app.ScreenPrivacyChanged += ClearSensitivePreview;
        try { window.ShowDialog(); }
        finally { _app.ScreenPrivacyChanged -= ClearSensitivePreview; }
    }

    internal Window CreateWorkingHours()
    {
        string T(string en, string zh) => App.PlanningText(en, zh);
        var saveSchedules = SavePlanningSchedules;
        var title = T("Working hours and free time", "工时与空档");
        var workArea = SystemParameters.WorkArea;
        var window = new Window { Title = title,
            Width = Math.Min(520, workArea.Width), Height = Math.Min(620, workArea.Height),
            MinWidth = Math.Min(350, workArea.Width), ResizeMode = ResizeMode.CanResize,
            MinHeight = Math.Min(320, workArea.Height), ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        window.SetResourceReference(Window.BackgroundProperty, "Surface");
        window.SetResourceReference(Window.ForegroundProperty, "Text");
        window.SetResourceReference(Window.FontFamilyProperty, "UiFamily");
        var panel = new StackPanel { Margin = new(24,18,24,16) };
        var layout = new DockPanel();
        var footer = new Border();
        footer.SetResourceReference(FrameworkElement.StyleProperty, "DialogFooter");
        AutomationProperties.SetAutomationId(footer, "PlanningFooter");
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        footer.Child = actions;
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        layout.Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        WindowCaption.Decorate(window, layout);
        panel.Children.Add(new TextBlock { Text = T("Based on locally available calendars. Missing or stale sources may make these suggestions incomplete.",
            "仅根据本机可用的日历估算。来源缺失或未更新时，建议可能不完整。"), TextWrapping = TextWrapping.Wrap, Margin = new(0,0,0,10) });
        void Add(string label, Control field)
        {
            AutomationProperties.SetName(field, label);
            panel.Children.Add(new Label { Content = label, Target = field });
            panel.Children.Add(field);
        }
        var date = new DatePicker { SelectedDate = DateTime.Today,
            DisplayDateStart = new(1901, 1, 1), DisplayDateEnd = new(2099, 12, 31) };
        AutomationProperties.SetAutomationId(date, "PlanningDate");
        var opens = new ClockInput { Text = "09:00", MaxLength = 5 };
        var closes = new ClockInput { Text = "18:00", MaxLength = 5 };
        var notBefore = new ClockInput { Text = "09:00", MaxLength = 5 };
        var minimum = new TextBox { Text = "30" };
        var bufferText = T("Leave 15 minutes before and after timed events", "为定时日程前后各预留 15 分钟");
        var buffer = new CheckBox { Content = new TextBlock { Text = bufferText, TextWrapping = TextWrapping.Wrap },
            Margin = new(0,12,0,12) };
        AutomationProperties.SetName(buffer, bufferText);
        Add(T("Date", "日期"), date);
        Add(T("Work starts (HH:mm)", "开始工作（HH:mm）"), opens);
        Add(T("Work ends (HH:mm)", "结束工作（HH:mm）"), closes);
        Add(T("Not before (HH:mm)", "最早时刻（HH:mm）"), notBefore);
        Add(T("Minimum free minutes", "最短空档分钟数"), minimum);
        panel.Children.Add(buffer);
        var update = new Button { Content = T("Calculate suggestions", "计算空档建议"), IsDefault = true };
        update.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
        AutomationProperties.SetAutomationId(update, "PlanningCalculate");
        panel.Children.Add(update);
        var results = new TextBlock { Margin = new(0,12,0,0), TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(results);
        void Calculate()
        {
            bool Parse(string value, out TimeSpan time) => ClockInput.TryReadClock(value, out time);
            if (date.SelectedDate is not { } day || day.Date == DateTime.MaxValue.Date || !Parse(opens.Text, out var start) ||
                !Parse(closes.Text, out var end) || start >= end || !Parse(notBefore.Text, out var after) ||
                !int.TryParse(minimum.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int duration) || duration is < 1 or > 1440)
            { results.Text = T("Choose a valid date, working interval and minimum duration.", "请检查日期、工时及最短空档分钟数。"); return; }
            var snapshot = ReminderSnapshot();
            var events = CalendarProjection.Build(snapshot.Sources, snapshot.Plans, new CategoryMap(""),
                day.Date.AddDays(day.Date == DateTime.MinValue ? 0 : -1), day.Date.AddDays(1));
            var free = PlanningRules.Free(day, start, end, events.Select(item =>
                new PlanningRules.Busy(item.Start, item.End, item.AllDay, AllowBuffer: !item.IsTask)),
                TimeSpan.FromMinutes(buffer.IsChecked == true ? 15 : 0));
            free = PlanningRules.Fitting(free, day.Date + after, TimeSpan.FromMinutes(duration));
            results.Text = free.Length == 0 ? T("No free time found.", "未找到空档。") :
                string.Join(Environment.NewLine, free.Select(slot => $"{slot.Start:HH:mm} – {slot.End:HH:mm}"));
        }
        var workDays = new WrapPanel();
        var weekdays = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
            DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };
        foreach (var weekday in weekdays)
            workDays.Children.Add(new CheckBox { Content = L.Culture.DateTimeFormat.GetAbbreviatedDayName(weekday),
                Tag = weekday, IsChecked = weekday is not (DayOfWeek.Saturday or DayOfWeek.Sunday), Margin = new(0,4,10,4) });
        panel.Children.Add(new TextBlock { Text = T("Working days (this session)", "工作日（本次窗口有效）") });
        panel.Children.Add(workDays);
        var carryPanel = new StackPanel { Margin = new(0,14,0,0) };
        var carryStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var review = new Button { Content = T("Preview rescheduling unfinished work", "预览未完成工作顺延"), Margin = new(0,12,0,6) };
        var apply = new Button { Content = T("Move selected blocks", "顺延所选时间块"), IsEnabled = false };
        AutomationProperties.SetAutomationId(review, "PreviewCarry");
        AutomationProperties.SetAutomationId(apply, "ApplyCarry");
        AutomationProperties.SetAutomationId(carryStatus, "CarryStatus");
        AutomationProperties.SetLiveSetting(carryStatus, AutomationLiveSetting.Polite);
        panel.Children.Add(review);
        panel.Children.Add(carryStatus);
        panel.Children.Add(carryPanel);
        var close = new Button { Content = L.T("Chrome.Close"), IsCancel = true, Margin = new(0,3,8,3) };
        apply.Margin = new Thickness(0,3,0,3);
        apply.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
        actions.Children.Add(close);
        actions.Children.Add(apply);
        window.Loaded += (_, _) => date.Focus();
        HashSet<DayOfWeek> WorkingDays() => workDays.Children.OfType<CheckBox>()
            .Where(x => x.IsChecked == true).Select(x => (DayOfWeek)x.Tag).ToHashSet();
        (PlanEntry Task, TaskWorkBlock Block, CalendarSlot Destination)[] Proposals(DateTime day)
        {
            var selectedDays = WorkingDays();
            if (!selectedDays.Contains(day.DayOfWeek)) return [];
            var snapshot = ReminderSnapshot();
            var blocks = snapshot.Plans.Where(task => task.IsTask && !task.Done)
                .SelectMany(task => TaskSchedule.Blocks(task).Where(block => block.Start.Date == day.Date)
                    .Select(block => (Task: task, Block: block)))
                .ToDictionary(x => x.Block.Id);
            var proposals = PlanningRules.ProposeCarry(day,
                blocks.Values.Select(x => new PlanningRules.Carry(x.Block.Id, x.Task.Done, x.Block.Start,
                    x.Block.End, x.Task.Day.Date + x.Task.Time.GetValueOrDefault())), selectedDays);
            if (proposals.Length == 0) return [];
            var target = proposals[0].Start.Date;
            if (!ClockInput.TryReadClock(opens.Text, out var start) ||
                !ClockInput.TryReadClock(closes.Text, out var end) ||
                start >= end || target >= DateTime.MaxValue.Date.AddDays(-1)) return [];
            var occupied = CalendarProjection.Build(snapshot.Sources, snapshot.Plans, new CategoryMap(""),
                    target.AddDays(-1), target.AddDays(2))
                .Select(x => new PlanningRules.Busy(x.Start, x.End, x.AllDay, AllowBuffer: !x.IsTask));
            var free = PlanningRules.Free(target, start, end, occupied,
                TimeSpan.FromMinutes(buffer.IsChecked == true ? 15 : 0));
            return PlanningRules.NonConflicting(proposals, free)
                .Select(x => (blocks[x.Id].Task, blocks[x.Id].Block,
                    Destination: new CalendarSlot(DateTime.SpecifyKind(x.Start, DateTimeKind.Unspecified),
                        DateTime.SpecifyKind(x.End, DateTimeKind.Unspecified))))
                .Where(x => LocalClockSafety.Check(x.Destination) == LocalClockIssue.None).ToArray();
        }
        review.Click += (_, _) =>
        {
            carryPanel.Children.Clear();
            var choices = date.SelectedDate is { } day ? Proposals(day) : [];
            carryStatus.Text = choices.Length == 0 ? T("No eligible work fits the next working day.",
                "下一工作日没有可安全顺延的待办。") : T("Deadlines stay unchanged. Blocks that conflict or fall outside working hours are omitted.",
                "截止时间不变。冲突或超出工时的时间块不出现在清单里。");
            foreach (var choice in choices)
            {
                var name = _app.ScreenPrivacy ? T("Private item", "私人事项") : choice.Task.Title;
                var oldTime = choice.Block.Start.ToString("g", L.Culture);
                var newTime = choice.Destination.Start.ToString("g", L.Culture);
                var select = new CheckBox { Content = new TextBlock { Text = $"{name}: {oldTime} → {newTime}",
                    TextWrapping = TextWrapping.Wrap }, Tag = choice, Margin = new(0,3,0,3) };
                AutomationProperties.SetAutomationId(select, "CarryChoice");
                select.Checked += (_, _) => apply.IsEnabled = saveSchedules != null;
                select.Unchecked += (_, _) => apply.IsEnabled = saveSchedules != null &&
                    carryPanel.Children.OfType<CheckBox>().Any(x => x.IsChecked == true);
                carryPanel.Children.Add(select);
            }
            apply.IsEnabled = false;
        };
        apply.Click += (_, _) =>
        {
            if (_app.ScreenPrivacy || saveSchedules == null || date.SelectedDate is not { } day) return;
            var selected = carryPanel.Children.OfType<CheckBox>().Where(x => x.IsChecked == true)
                .Select(x => ((PlanEntry Task, TaskWorkBlock Block, CalendarSlot Destination))x.Tag).ToArray();
            if (selected.Length == 0) return;
            var current = Proposals(day);
            var batches = selected.GroupBy(x => x.Task.Id).Select(group =>
            {
                PlanEntry before = group.First().Task;
                PlanEntry? next = before;
                foreach (var choice in group)
                    if (next != null) next = TaskSchedule.ChangeBlock(next, choice.Block.Id, choice.Destination);
                return (Before: before, After: next);
            }).ToArray();
            if (!PlanningRules.SelectionCurrent(selected, current) || batches.Any(x => x.After == null) ||
                !saveSchedules(batches.Select(x => x.Before).ToArray(), batches.Select(x => x.After!).ToArray()))
                carryStatus.Text = T("Nothing moved: plans changed or could not be saved. Preview again.",
                    "未移动任何事项：安排已变化或无法保存，请重新预览。");
            else
            {
                carryStatus.Text = T("Selected blocks moved; deadlines unchanged.", "所选时间块已顺延，截止时间不变。");
                Calculate();
            }
            carryPanel.Children.Clear();
            apply.IsEnabled = false;
        };

        update.Click += (_, _) => Calculate();
        Calculate();
        return window;
    }
}
