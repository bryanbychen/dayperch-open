// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Dayperch.Core;

namespace Dayperch.App;

internal sealed record CalendarViewChoice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class CalendarViewsPane : UserControl
{
    private readonly Grid _layout = new();
    private readonly CalendarTimeGrid _time = new();
    private readonly CalendarMonthGrid _month = new();
    private readonly TextBlock _title = new() { FontSize = 25, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _range = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new(5, 6, 3, 6) };
    private readonly Button _before = new() { Content = "\u2039", MinWidth = 34 };
    private readonly Button _after = new() { Content = "\u203a", MinWidth = 34 };
    private readonly Button _today = new(), _new = new(), _undo = new() { IsEnabled = false };
    private readonly TextBlock _changeStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new(5, 3, 0, 0), Visibility = Visibility.Collapsed };
    private string? _changeStatusKey;
    private LocalClockIssue _clockIssue;
    private readonly ComboBox _view = new() { MinWidth = 96, MinHeight = 36, Padding = new Thickness(10, 4, 10, 4) };
    private readonly ComboBox _calendar = new() { Width = 168, MinHeight = 36, Padding = new Thickness(12, 4, 12, 4), FontSize = 13 };
    private readonly ComboBox _category = new() { Width = 168, MinHeight = 36, Padding = new Thickness(12, 4, 12, 4), FontSize = 13 };
    private readonly DatePicker _date = new() { Width = 140, MinHeight = 36 };
    private bool _updating;
    private DayOfWeek _weekStart;
    internal const string ZoomFileName = "calendar-time-zoom.txt";
    private string? _stateFolder;
    private IReadOnlyList<LoadedSource> _sources = [];
    private IReadOnlyList<PlanEntry> _plans = [];
    private CategoryMap _categories = new();
    internal DateTime FocusedDay { get; private set; } = DateTime.Today;
    internal CalendarViewMode Mode { get; private set; } = CalendarViewMode.Week;
    internal CalendarDisplayEvent[] VisibleEvents { get; private set; } = [];
    internal CalendarTimeGrid TimeGrid => _time;
    internal CalendarMonthGrid MonthGrid => _month;
    internal ComboBox ViewSelector => _view;
    internal Button TourNewEventButton => _new;
    internal ComboBox CalendarSelector => _calendar;
    internal ComboBox CategorySelector => _category;
    internal bool GuideNavigation { get; set; }
    internal event Action? ViewChosen;
    internal event Action<CalendarDisplayEvent>? EventInvoked;
    internal event Action<CalendarSlot>? CreateRequested;
    internal event Action<CalendarDisplayEvent, CalendarSlot>? ChangeRequested;
    internal event Action? UndoRequested;

    internal void ShowChangeStatus(string key, bool canUndo)
    {
        _clockIssue = LocalClockIssue.None;
        _changeStatusKey = key;
        _changeStatus.Text = L.T(key);
        _changeStatus.Visibility = Visibility.Visible;
        _undo.IsEnabled = canUndo;
    }

    internal void ShowClockIssue(LocalClockIssue issue)
    {
        _clockIssue = issue;
        _changeStatusKey = null;
        _changeStatus.Text = L.T("LocalClock.Rejected", L.T("LocalClock." + issue));
        _changeStatus.Visibility = Visibility.Visible;
    }

    public CalendarViewsPane()
    {
        _layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _layout.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var top = new StackPanel { Margin = new(0, 0, 0, 9) };
        top.Children.Add(_title);
        var navigation = new WrapPanel { Margin = new(0, 9, 0, 0) };
        foreach (FrameworkElement control in new FrameworkElement[] { _before, _today, _after, _date, _view, _new, _range })
        {
            control.Margin = new(0, 0, 8, 8);
            if (control is Button button) button.MinHeight = 36;
            navigation.Children.Add(control);
        }
        top.Children.Add(navigation);
        var filters = new WrapPanel();
        filters.Children.Add(_calendar);
        filters.Children.Add(_category);
        _undo.Margin = new(0, 0, 8, 4);
        _undo.MinHeight = 36;
        filters.Children.Add(_undo);
        _undo.Click += (_, _) => UndoRequested?.Invoke();
        _changeStatus.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        AutomationProperties.SetLiveSetting(_changeStatus, AutomationLiveSetting.Polite);
        top.Children.Add(_changeStatus);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _time.CancelGesture()) { e.Handled = true; return; }
            if (e.Key != Key.Z || Keyboard.Modifiers != ModifierKeys.Control || !_undo.IsEnabled ||
                e.OriginalSource is TextBoxBase or PasswordBox) return;
            UndoRequested?.Invoke();
            e.Handled = true;
        };
        _calendar.Margin = new(0, 0, 8, 4);
        _category.Margin = new(0, 0, 8, 4);
        top.Children.Add(filters);
        SetUpTaskInbox(top);
        SetUpMonthNotice(top);
        _layout.Children.Add(top);
        Grid.SetRow(_time, 1);
        Grid.SetRow(_month, 1);
        _layout.Children.Add(_time);
        _layout.Children.Add(_month);
        Content = _layout;
        _layout.SetResourceReference(Panel.BackgroundProperty, "Surface");
        _title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        _range.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        SetResourceReference(ForegroundProperty, "Text");
        SetResourceReference(FontFamilyProperty, "UiFamily");
        _new.SetResourceReference(StyleProperty, "Primary");
        AutomationProperties.SetLiveSetting(_range, AutomationLiveSetting.Polite);
        _before.Click += (_, _) => Move(-1);
        _after.Click += (_, _) => Move(1);
        _today.Click += (_, _) => Switch(Mode, DateTime.Today);
        _date.SelectedDateChanged += (_, _) =>
        {
            if (!_updating && _date.SelectedDate is DateTime day) Switch(Mode, day);
        };
        _date.DisplayDateStart = new DateTime(1901, 1, 1);
        _date.DisplayDateEnd = new DateTime(2099, 12, 31);
        _view.SelectionChanged += (_, _) =>
        {
            if (!_updating && _view.SelectedItem is CalendarViewChoice<CalendarViewMode> mode)
            {
                Switch(mode.Value, FocusedDay);
                ViewChosen?.Invoke();
            }
        };
        _calendar.SelectionChanged += (_, _) => { if (!_updating) Draw(); };
        _category.SelectionChanged += (_, _) => { if (!_updating) Draw(); };
        _new.Click += (_, _) =>
        {
            var start = FocusedDay.AddHours(9);
            CreateRequested?.Invoke(new(start, start.AddHours(1)));
        };
        _time.EventInvoked += item => EventInvoked?.Invoke(item);
        _time.CreateRequested += slot => CreateRequested?.Invoke(slot);
        _time.ChangeRequested += (item, slot) => ChangeRequested?.Invoke(item, slot);
        _time.ZoomChanged += RememberZoom;
        _time.InvalidLocalTime += ShowClockIssue;
        _month.EventInvoked += item => EventInvoked?.Invoke(item);
        _month.DateInvoked += day => Switch(CalendarViewMode.Day, day);
        RefreshLabels();
    }

    internal void Restore(string folder)
    {
        _stateFolder = folder;
        var file = Path.Combine(folder, "calendar-view.txt");
        try
        {
            var info = new FileInfo(file);
            if (info is { Exists: true, Length: > 0 and <= 64 })
            {
                string[] values = File.ReadAllText(file).Split('\n');
                if (values.Length == 2 && Enum.TryParse<CalendarViewMode>(values[0], out var mode) && Enum.IsDefined(mode) &&
                    DateTime.TryParseExact(values[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime day) &&
                    day.Year is >= 1901 and <= 2099) Switch(mode, day, persist: false);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }

        // Keep zoom separate: older releases and profiles still read the untouched two-line view/date format.
        try
        {
            var zoom = new FileInfo(Path.Combine(folder, ZoomFileName));
            if (zoom is { Exists: true, Length: > 0 and <= 16 } &&
                int.TryParse(File.ReadAllText(zoom.FullName).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int height))
                _time.RestoreZoom(height);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    private void RememberZoom(int height)
    {
        if (_stateFolder == null || GuideNavigation || !CalendarTimeGrid.IsValidZoom(height)) return;
        try
        {
            Directory.CreateDirectory(_stateFolder);
            string file = Path.Combine(_stateFolder, ZoomFileName);
            string temporary = file + ".tmp";
            File.WriteAllText(temporary, height.ToString(CultureInfo.InvariantCulture));
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    private void Remember()
    {
        if (_stateFolder == null || GuideNavigation) return;
        try
        {
            Directory.CreateDirectory(_stateFolder);
            string file = Path.Combine(_stateFolder, "calendar-view.txt");
            string temporary = file + ".tmp";
            File.WriteAllText(temporary, Mode + "\n" + FocusedDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    private void Move(int direction)
    {
        var day = Mode switch
        {
            CalendarViewMode.Day => FocusedDay.AddDays(direction),
            CalendarViewMode.Week => FocusedDay.AddDays(7 * direction),
            _ => FocusedDay.AddMonths(direction)
        };
        Switch(Mode, day);
    }

    internal void Switch(CalendarViewMode mode, DateTime day, bool persist = true)
    {
        if (day.Year is < 1901 or > 2099) return;
        bool changed = mode != Mode || day.Date != FocusedDay;
        Mode = mode;
        FocusedDay = day.Date;
        _updating = true;
        _date.SelectedDate = FocusedDay;
        _view.SelectedItem = _view.Items.OfType<CalendarViewChoice<CalendarViewMode>>().First(x => x.Value == Mode);
        _updating = false;
        if (persist && changed) Remember();
        Draw();
    }

    internal void SetSources(IReadOnlyList<LoadedSource> sources, IReadOnlyList<PlanEntry> plans, CategoryMap map, DayOfWeek weekStart)
    {
        _sources = sources;
        _plans = plans;
        _categories = map;
        _weekStart = weekStart;
        RefreshFilters();
        Draw();
    }

    private void RefreshFilters()
    {
        Guid? calendar = (_calendar.SelectedItem as CalendarViewChoice<Guid?>)?.Value;
        string? category = (_category.SelectedItem as CalendarViewChoice<string?>)?.Value;
        var calendars = new List<CalendarViewChoice<Guid?>>
        {
            new(null, L.T("CalView.AllCalendars")), new(CalendarProjection.PersonalKey, L.T("Card.Personal"))
        };
        calendars.AddRange(_sources.Select(source => new CalendarViewChoice<Guid?>(source.Source.Id, source.Source.Name)));
        var groups = new List<CalendarViewChoice<string?>>
        {
            new(null, L.T("CalView.AllCategories")), new("", L.T("CalView.Unfiled"))
        };
        var known = _plans.Select(p => p.Category).Concat(_sources.SelectMany(s => s.Calendar.Categories));
        groups.AddRange(_categories.Keys(known).Where(key => key.Length > 0 && !_categories.IsArchived(key)).Select(key =>
            new CalendarViewChoice<string?>(key, _categories.DisplayName(key))));
        _updating = true;
        _calendar.ItemsSource = calendars;
        _category.ItemsSource = groups;
        _calendar.SelectedItem = calendars.FirstOrDefault(x => x.Value == calendar) ?? calendars[0];
        _category.SelectedItem = groups.FirstOrDefault(x => x.Value == category) ?? groups[0];
        _updating = false;
    }

    internal void RefreshLabels()
    {
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag);
        _title.Text = L.T("CalView.Title");
        _today.Content = L.T("Card.Today");
        _new.Content = L.T("CalView.New");
        _undo.Content = L.T("CalView.UndoMove");
        _undo.ToolTip = L.T("CalView.UndoMoveHint");
        _changeStatus.Text = _clockIssue != LocalClockIssue.None
            ? L.T("LocalClock.Rejected", L.T("LocalClock." + _clockIssue))
            : _changeStatusKey == null ? "" : L.T(_changeStatusKey);
        SetInboxLabels();
        AutomationProperties.SetName(_before, L.T("CalView.Previous"));
        AutomationProperties.SetName(_after, L.T("CalView.Next"));
        AutomationProperties.SetName(_date, L.T("CalView.Date"));
        AutomationProperties.SetName(_view, L.T("CalView.View"));
        AutomationProperties.SetName(_calendar, L.T("CalView.AllCalendars"));
        AutomationProperties.SetName(_category, L.T("CalView.AllCategories"));
        _updating = true;
        _view.ItemsSource = Enum.GetValues<CalendarViewMode>().Select(mode =>
            new CalendarViewChoice<CalendarViewMode>(mode, L.T("CalView." + mode))).ToArray();
        _view.SelectedItem = _view.Items.OfType<CalendarViewChoice<CalendarViewMode>>().First(x => x.Value == Mode);
        _date.SelectedDate = FocusedDay;
        _updating = false;
        RefreshFilters();
        Draw();
    }

    private bool _concealPresentation;
    internal void SetPresentationPrivacy(bool enabled)
    {
        if (_concealPresentation == enabled) return;
        _concealPresentation = enabled;
        Draw();
        if (enabled)
        {
            // Clear the inactive view too; its collapsed state must not cache note tooltips or UIA strings.
            _time.ClearPresentationItems();
            _month.Render(FocusedDay, _weekStart, []);
        }
    }

    private void Draw()
    {
        var (first, until) = CalendarProjection.Range(Mode, FocusedDay, _weekStart);
        string? category = (_category.SelectedItem as CalendarViewChoice<string?>)?.Value;
        var calendar = (_calendar.SelectedItem as CalendarViewChoice<Guid?>)?.Value;
        VisibleEvents = _concealPresentation ? [] : _inboxPractice is { } example
            ? CalendarProjection.Build([], [example with { Title = L.T("Tour.SandboxTask") }], new CategoryMap(), first, until)
            : CalendarProjection.Build(_sources, _plans, _categories, first, until, calendar,
                category is { Length: > 0 } ? category : null, unfiled: category == "");
        RefreshTaskInbox();
        var last = until.AddDays(-1);
        _range.Text = Mode switch
        {
            CalendarViewMode.Day => CalendarDateLabels.ShortDay(FocusedDay, L.Culture, year: true),
            CalendarViewMode.Month => CalendarDateLabels.ShortMonth(FocusedDay, L.Culture),
            _ => CalendarDateLabels.Week(first, last, L.Culture)
        };
        string longRange = Mode switch
        {
            CalendarViewMode.Day => FocusedDay.ToString("D", L.Culture),
            CalendarViewMode.Month => FocusedDay.ToString("Y", L.Culture),
            _ => L.T("CalView.WeekRange", first.ToString("D", L.Culture), last.ToString("D", L.Culture))
        };
        _range.ToolTip = longRange;
        AutomationProperties.SetName(_range, longRange);
        _month.Visibility = Mode == CalendarViewMode.Month ? Visibility.Visible : Visibility.Collapsed;
        _time.Visibility = Mode != CalendarViewMode.Month ? Visibility.Visible : Visibility.Collapsed;

        UpdateMonthNotice();
        if (Mode == CalendarViewMode.Month) _month.Render(FocusedDay, _weekStart, VisibleEvents);
        else _time.Render(first, Mode == CalendarViewMode.Week ? 7 : 1, VisibleEvents);
    }
}

