// SPDX-License-Identifier: Apache-2.0
using System;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Input;
using Dayperch.Core;

namespace Dayperch.App;

internal partial class PlanEditor : UserControl
{
    private sealed record Line(PlanEntry Entry, string When);
    private const string ReadOnlyNotice = "Intro.ReadOnly";
    private PlanStore? _store;
    private DateTime _day = DateTime.SpecifyKind(DateTime.Today, DateTimeKind.Unspecified);
    private Guid? _editing, _undo;
    private bool _filling = true, _customEnd, _expanded, _showCompleted;
    private int _duration;
    private CategoryMap? _categories;
    private bool TaskSelected => AsTask.IsChecked == true;
    private bool DayOnly => AllDay.IsChecked == true;
    private DateTime FirstDay => StartDate.SelectedDate?.Date ?? _day;
    private DateTime LastDay => EndDate.SelectedDate?.Date ?? _day;
    internal event Action<PlanEntry[]>? Updated;

    public PlanEditor() : this(() => DateTime.Today, Stopwatch.GetTimestamp) { }

    internal PlanEditor(Func<DateTime> timerDate, Func<long> timerTimestamp)
    {
        _timerDate = timerDate;
        _timerTimestamp = timerTimestamp;
        InitializeComponent();
        PlanTitle.MaxLength = PlanStore.MaxTitle;
        Category.MaxLength = PlanStore.MaxCategory;
        StartDate.DisplayDateStart = EndDate.DisplayDateStart = new DateTime(2, 1, 1);
        StartDate.DisplayDateEnd = EndDate.DisplayDateEnd = new DateTime(9998, 12, 31);
        RefreshTaskRepeatOptions();
        ResetForm();
        Render();
    }

    internal void Initialize(string folder)
    {
        PauseTaskTiming();
        _timerNotice = null;
        _store = new PlanStore(folder);
        _undo = null;
        _expanded = _showCompleted;
        ResetForm();
        try { _store.Load(); }
        catch (Exception ex) when (IsStorageError(ex)) { Report(ReadOnlyNotice); }
        Publish();
    }

    internal void SelectDay(DateTime day)
    {
        if (TourPracticeActive || day.Date == _day) return;
        PauseTaskTiming();
        _day = DateTime.SpecifyKind(day.Date, DateTimeKind.Unspecified);
        _undo = null;
        _expanded = _showCompleted;
        ResetForm();
        Render();
    }

    internal void Toggle(Guid id)
    {
        if (TourPracticeActive || _store?.Writable != true) return;
        if (_workClock?.Task == id) PauseTaskTiming();
        try { if (!_store.Toggle(id)) return; }
        catch (Exception ex) when (IsStorageError(ex)) { SaveFailed(); return; }
        var changed = _store.Snapshot.Single(x => x.Id == id);
        _undo = changed.Done ? id : null;
        Problem.Visibility = Visibility.Collapsed;
        Publish();
    }

    private static bool IsStorageError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or SecurityException or CryptographicException;

    private void Publish()
    {
        Render();
        Updated?.Invoke(_store!.Snapshot);
    }

    private static string TimeText(TimeSpan? time) =>
        time?.ToString(@"hh\:mm", CultureInfo.InvariantCulture) ?? "";

    // Preserve the selected entry, task type, title, time and caret while refreshing view labels.
    internal void RefreshLanguage() { RefreshTaskRepeatOptions(); Render(); }

    private TaskRepeatRule ChosenTaskRepeat => (TaskRepeatChoice.SelectedItem as CalendarViewChoice<TaskRepeatRule>)?.Value
        ?? TaskRepeatRule.None;

    private void RefreshTaskRepeatOptions()
    {
        var selection = ChosenTaskRepeat;
        TaskRepeatChoice.ItemsSource = Enum.GetValues<TaskRepeatRule>().Select(rule =>
            new CalendarViewChoice<TaskRepeatRule>(rule, L.T("TaskBlocks." + rule))).ToArray();
        SetTaskRepeat(selection);
    }

    private void SetTaskRepeat(TaskRepeatRule rule) => TaskRepeatChoice.SelectedItem =
        TaskRepeatChoice.Items.OfType<CalendarViewChoice<TaskRepeatRule>>().FirstOrDefault(choice => choice.Value == rule);

    internal void ConfigureTasks(bool showCompleted, int defaultDuration, CategoryMap? categories = null)
    {
        if (_showCompleted != showCompleted) _expanded = _showCompleted = showCompleted;
        _categories = categories;
        if (_duration != defaultDuration)
        {
            _duration = defaultDuration;
            SuggestEnd();
        }
        Render();
    }

    private static string When(PlanEntry entry)
    {
        if (entry.Time == null)
            return entry.End is { } through && through.Date > entry.Day.AddDays(1)
                ? L.T("Plans.DayRange", entry.Day, through.AddDays(-1))
                : L.T("Intro.AllDay");
        string start = TimeText(entry.Time);
        if (entry.End is not { } end) return start;
        string finish = TimeText(end.TimeOfDay);
        return end.Date == entry.Day ? $"{start} – {finish}" :
            L.T("Plans.Overnight", start, finish, (end.Date - entry.Day).Days);
    }

    private void ToggleCompleted(object sender, RoutedEventArgs e)
    {
        _expanded = !_expanded;
        RenderCompleted();
    }

    private void RenderCompleted()
    {
        CompletedEntries.Visibility = _expanded ? Visibility.Visible : Visibility.Collapsed;
        CompletedChevron.Data = Geometry.Parse(_expanded ? "M0,2 L4,6 L8,2" : "M1,1 L5,5 L1,9");
        CompletedButton.ToolTip = L.T(_expanded ? "Plans.Close" : "Plans.Open");
        AutomationProperties.SetName(CompletedButton, CompletedLabel.Text + " · " + CompletedButton.ToolTip);
    }

    private void UndoLast(object sender, RoutedEventArgs e)
    {
        if (_undo is Guid id && _store?.Snapshot.Any(e => e.Id == id && e.Done) == true) Toggle(id);
    }

    private void Render()
    {
        Entries.IsEnabled = CompletedGroup.IsEnabled = !TourPracticeActive && _store?.Writable == true;
        Editor.IsEnabled = TourPracticeActive || _store?.Writable == true;
        StartDate.Language = EndDate.Language = XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag);
        UpdateTiming();
        SetDetails(Details.Visibility == Visibility.Visible);
        bool currentYear = _day.Year == DateTime.Today.Year;
        string pattern = L.English ? (currentYear ? "ddd, MMM d" : "MMM d, yyyy") :
            L.Chinese ? (currentYear ? "M 月 d 日  ddd" : "yyyy 年 M 月 d 日") :
            currentYear ? L.Culture.DateTimeFormat.MonthDayPattern : "d";
        DateHeading.Text = _day.ToString(pattern, L.Culture);
        DateHeading.ToolTip = _day.ToString("D", L.Culture);
        PlanEntry[] snapshot = TourPracticeActive
            ? _tourPracticeRow is { } example ? [example] : []
            : _store?.Snapshot ?? [];
        var lines = snapshot.Where(x => PersonalAgenda.Includes(x, _day) &&
            (TourPracticeActive || _categories?.Visible(x.Category) != false))
            .OrderBy(x => x.Day).ThenBy(x => x.Time)
            .Select(x => new Line(x, When(x))).ToArray();
        _visibleProgressRows = TourPracticeActive ? [] : snapshot.Where(x => x.Day == _day).ToArray();
        RenderTaskProgress(_visibleProgressRows);
        RefreshWorkControls();
        Entries.ItemsSource = lines.Where(x => !x.Entry.Done).ToArray();
        var completed = lines.Where(x => x.Entry.Done).ToArray();
        CompletedEntries.ItemsSource = completed;
        CompletedGroup.Visibility = completed.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        CompletedLabel.Text = L.T("Plans.Completed", completed.Length);
        var last = completed.FirstOrDefault(x => x.Entry.Id == _undo);
        Undo.Visibility = last == null ? Visibility.Collapsed : Visibility.Visible;
        Undo.ToolTip = last == null ? null : L.T("Plans.UndoTip", last.Entry.Title);
        RenderCompleted();
        int tasks = lines.Count(x => x.Entry.IsTask);
        Summary.Visibility = lines.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Summary.Text = _store?.Writable != true ? "" : lines.Length switch
        {
            0 => "",
            _ when tasks == 0 => L.T("Intro.EventCount", lines.Length),
            _ => L.T("Intro.TaskCount", lines.Length, lines.Count(x => x.Entry.Done), tasks)
        };
    }

    private void ResetForm()
    {
        _filling = true;
        _editing = null;
        PlanTitle.Clear();
        PlanTime.Clear();
        PlanEnd.Clear();
        StartDate.SelectedDate = EndDate.SelectedDate = _day;
        AllDay.IsChecked = false;
        Category.Clear();
        SetTaskMinutes(0, 0);
        SetTaskRepeat(TaskRepeatRule.None);
        _customEnd = _filling = false;
        SetDetails(false);
        UpdateTiming();
        SavePlan.SetResourceReference(ContentControl.ContentProperty, "Intro.Add");
        CancelPlan.Visibility = Visibility.Collapsed;
        if (_store?.Writable != false) Problem.Visibility = Visibility.Collapsed;
    }

    private void ToggleDetails(object sender, RoutedEventArgs e) => SetDetails(Details.Visibility != Visibility.Visible);

    private void SetDetails(bool show)
    {
        Details.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        MoreChevron.Data = Geometry.Parse(show ? "M1,6 L6,1 L11,6" : "M1,1 L6,6 L11,1");
        AutomationProperties.SetName(DetailsButton, L.T("Plans.More") + " · " + L.T(show ? "Plans.Close" : "Plans.Open"));
    }

    private void TimingChanged(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        UpdateTiming();
        SuggestEnd();
    }

    private void UpdateTiming()
    {
        if (TaskMinutes != null) TaskMinutes.Visibility = TaskSelected ? Visibility.Visible : Visibility.Collapsed;
        if (TaskRepeatControls != null) TaskRepeatControls.Visibility = TourPracticeActive ? Visibility.Collapsed : Visibility.Visible;
        bool task = TaskSelected;
        Arrow.Visibility = PlanEnd.Visibility = EndDays.Visibility = task ? Visibility.Collapsed : Visibility.Visible;
        TimeEndColumn.Width = EndColumn.Width = task ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        PlanTime.Tag = L.T(task ? "Plans.Due" : "Plans.Start");
        AutomationProperties.SetName(PlanTime, (string)PlanTime.Tag);
        StartCaption.Text = L.T(task ? "Plans.DueDate" : "Plans.StartDate");
        EndCaption.Text = L.T(DayOnly ? "Plans.Through" : "Plans.EndDate");
        AutomationProperties.SetName(StartDate, StartCaption.Text);
        AutomationProperties.SetName(EndDate, EndCaption.Text);
        TimeFields.Visibility = DayOnly ? Visibility.Collapsed : Visibility.Visible;
        DayRange.Visibility = DayOnly ? Visibility.Visible : Visibility.Collapsed;
        DayRange.Content = task || FirstDay == LastDay ? L.T("Plans.Day", FirstDay)
            : L.T("Plans.DayRange", FirstDay, LastDay);
    }

    private void DayChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_filling) return;
        if (sender == StartDate && args.RemovedItems.Count > 0 && args.RemovedItems[0] is DateTime old &&
            EndDate.SelectedDate == old) EndDate.SelectedDate = FirstDay;
        UpdateTiming();
        SuggestEnd();
    }

    private void StartInput(object sender, TextChangedEventArgs args) => SuggestEnd();
    private void EndInput(object sender, TextChangedEventArgs args)
    {
        if (!_filling) _customEnd = true;
    }

    private static bool ParseClock(string input, out TimeSpan? clock)
    {
        clock = null;
        input = input.Trim().Replace('：', ':');
        if (input is "" or "全天" || input.Equals("All day", StringComparison.OrdinalIgnoreCase)) return true;
        if (!ClockInput.TryReadClock(input, out var value)) return false;
        clock = value;
        return true;
    }

    private void SuggestEnd()
    {
        if (_filling || _customEnd || _editing.HasValue || TaskSelected || DayOnly) return;
        TimeSpan? proposed = null;
        if (_duration > 0 && FirstDay == LastDay && ParseClock(PlanTime.Text, out var time) && time.HasValue)
        {
            var target = time.Value.Add(TimeSpan.FromMinutes(_duration));
            if (target.TotalDays < 1) proposed = target;
        }
        _filling = true;
        PlanEnd.Text = TimeText(proposed);
        _filling = false;
    }

    private void Report(string resourceKey)
    {
        _problemResourceKey = resourceKey;
        Problem.SetResourceReference(TextBlock.TextProperty, resourceKey);
        Problem.Visibility = Visibility.Visible;
    }

    private void SaveFailed()
    {
        Render();
        Report(_store?.Writable == true ? "Intro.SaveFailed" : ReadOnlyNotice);
    }

    private void InputKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not TextBox) return;
        if (e.Key == Key.Enter) { e.Handled = true; Save(); }
        else if (e.Key == Key.Escape) { e.Handled = true; ResetForm(); }
    }

    private void CancelClicked(object sender, RoutedEventArgs e) => ResetForm();
    private void SaveClicked(object sender, RoutedEventArgs e) => Save();

    private void Save()
    {
        if (TourPracticeActive ? _tourSaved || !_tourTaskChosen || !TourPracticeCanSave : _store?.Writable != true) return;
        string title = PlanTitle.Text.Trim();
        if (!ValidPlanTitle(title))
        {
            Report("Intro.InvalidTitle");
            PlanTitle.Focus();
            return;
        }

        string category = _categories?.ResolveLabel(Category.Text.Trim()) ?? Category.Text.Trim();
        if (category.Any(char.IsControl))
        {
            SetDetails(true);
            Report("Plans.BadCategory");
            Category.Focus();
            return;
        }

        bool task = TourPracticeActive || TaskSelected;
        TimeSpan? time = null;
        DateTime? end = null;
        var day = DateTime.SpecifyKind(FirstDay, DateTimeKind.Unspecified);
        var lastDay = DateTime.SpecifyKind(LastDay, DateTimeKind.Unspecified);
        if (!DayOnly && !ParseClock(PlanTime.Text, out time))
        {
            Report("Intro.InvalidTime");
            PlanTime.Focus();
            PlanTime.SelectAll();
            return;
        }
        if (!task)
        {
            if (lastDay < day)
            {
                SetDetails(true);
                Report("Plans.BadDate");
                return;
            }
            TimeSpan? finish = null;
            if (!DayOnly && !ParseClock(PlanEnd.Text, out finish))
            {
                Report("Plans.EndTime");
                PlanEnd.Focus();
                return;
            }
            if (time == null && finish.HasValue)
            {
                Report("Plans.MissingStart");
                PlanTime.Focus();
                return;
            }
            // All-day dates are inclusive in the form and exclusive in the stored model.
            if (time == null) end = lastDay.AddDays(1);
            else if (finish.HasValue)
            {
                end = lastDay + finish.Value;
                if (end <= day + time.Value)
                {
                    SetDetails(true);
                    Report("Plans.BadEnd");
                    PlanEnd.Focus();
                    PlanEnd.SelectAll();
                    return;
                }
            }
            else if (lastDay != day)
            {
                Report("Plans.MissingEnd");
                PlanEnd.Focus();
                return;
            }
        }
        if (!TryTaskMinutes(task, out int plannedMinutes, out int loggedMinutes)) return;
        if (TourPracticeActive) { CompleteTourPractice(title, time); return; }
        if (!task && time is { } starts)
        {
            var begin = day + starts;
            var issue = LocalClockSafety.Check(new(begin, end ?? begin.AddMinutes(1)));
            if (issue != LocalClockIssue.None) { Report("LocalClock." + issue); return; }
        }
        var previous = _editing is { } id ? _store!.Snapshot.FirstOrDefault(x => x.Id == id) : null;
        if (!task && previous is { IsTask: true } old && (TaskSchedule.Blocks(old).Length != 0 || old.TaskRepeat != TaskRepeatRule.None))
        { Report("TaskBlocks.StopBeforeConvert"); return; }
        if (task && previous?.LocalNote != null) { Report("LocalNote.ConvertBlocked"); return; }
        bool done = task && previous?.Done == true;
        int extra = task && plannedMinutes > 0 && !_manualMinutesEdited && previous?.LoggedMinutes == loggedMinutes
            ? previous.LoggedExtraSeconds : 0;
        var entry = new PlanEntry(_editing ?? Guid.NewGuid(), day, title, time, task, done, end, category, plannedMinutes, loggedMinutes, extra,
            EventColorHex: task ? null : previous?.EventColorHex, Repeat: task ? CalendarRepeat.None : previous?.Repeat ?? CalendarRepeat.None,
            RepeatUntil: task ? null : previous?.RepeatUntil,
            ScheduledStart: task ? previous?.ScheduledStart : null,
            ScheduledEnd: task ? previous?.ScheduledEnd : null,
            WorkBlocks: task ? previous?.WorkBlocks : null,
            LocalNote: task ? null : previous?.LocalNote,
            TaskRepeat: task ? ChosenTaskRepeat : TaskRepeatRule.None,
            RepeatGenerated: task && previous?.RepeatGenerated == true);
        try { _store!.Put(entry); }
        catch (Exception ex) when (IsStorageError(ex)) { SaveFailed(); return; }
        ResetForm();
        Publish();
        PlanTitle.Focus();
    }

    private void TaskClicked(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: Line line }) Toggle(line.Entry.Id);
    }

    private void EditClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Line line }) return;
        Edit(line.Entry);
    }

    internal event Action<PlanEntry>? EditCalendarSeriesRequested;
    internal void Edit(PlanEntry entry)
    {
        if (TourPracticeActive) return;
        if (entry.Repeat != CalendarRepeat.None)
        {
            EditCalendarSeriesRequested?.Invoke(entry);
            return;
        }
        if (_workClock?.Task == entry.Id)
        {
            PauseTaskTiming();
            entry = _store?.Snapshot.FirstOrDefault(x => x.Id == entry.Id) ?? entry;
        }
        _filling = true;
        _editing = entry.Id;
        PlanTitle.Text = entry.Title;
        PlanTime.Text = TimeText(entry.Time);
        PlanEnd.Text = entry.Time.HasValue ? TimeText(entry.End?.TimeOfDay) : "";
        StartDate.SelectedDate = entry.Day;
        EndDate.SelectedDate = entry.End is { } end ? (entry.Time.HasValue ? end.Date : end.AddDays(-1)) : entry.Day;
        Category.Text = _categories?.DisplayName(entry.Category) ?? entry.Category;
        SetTaskMinutes(entry.PlannedMinutes, entry.LoggedMinutes, entry.LoggedExtraSeconds);
        SetTaskRepeat(entry.TaskRepeat);
        if (entry.IsTask) AsTask.IsChecked = true;
        else AsEvent.IsChecked = true;
        AllDay.IsChecked = entry.Time == null;
        _customEnd = true;
        _filling = false;
        UpdateTiming();
        SetDetails(entry.Category.Length > 0 || FirstDay != LastDay);
        CancelPlan.Visibility = Visibility.Visible;
        SavePlan.SetResourceReference(ContentControl.ContentProperty, "Intro.Save");
        Problem.Visibility = Visibility.Collapsed;
        PlanTitle.BringIntoView();
        PlanTitle.Focus();
        PlanTitle.SelectAll();
    }

    private void DeleteClicked(object sender, RoutedEventArgs e)
    {
        if (TourPracticeActive || _store?.Writable != true || sender is not Button { DataContext: Line line }) return;
        var entry = line.Entry;
        if (MessageBox.Show(Window.GetWindow(this), L.T("Intro.DeletePrompt", entry.Title), L.T("Intro.DeleteLabel"),
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (_workClock?.Task == entry.Id) PauseTaskTiming();
        try { _store.Remove(entry.Id); }
        catch (Exception ex) when (IsStorageError(ex)) { SaveFailed(); return; }
        if (_editing == entry.Id) ResetForm();
        Publish();
    }
}
