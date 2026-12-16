// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dayperch.Core;

namespace Dayperch.App;

public partial class AgendaCard : UserControl
{
    private DateTime _now = DateTime.Now;
    private int _expanded = -1;
    private LoadedSource[] _sources = [];
    private Options _style = new();
    private PlanEntry[] _plans = [];
    private bool _sample, _showDone;
    private CategoryMap _categories = new();
    private readonly Dictionary<DateTime, string?[]> _markers = [];
    private bool Sample => _sample && _sources.Length == 0 && _plans.Length == 0;
    internal event Action<Guid>? ToggleTask;
    internal event Action? RequestedPlans;
    private void OpenPlans(object sender, RoutedEventArgs e) => RequestedPlans?.Invoke();
    private const int PageSize = 40;
    private int _shown = PageSize;
    public DateTime Selected { get; private set; } = DateTime.Today;
    public event Action<DateTime>? SelectedChanged;
    internal event Action<bool>? ViewChanged;
    internal bool IsMonth { get; private set; }
    public event Action? RequestedSettings;
    public event Action? RequestedDrag;

    public AgendaCard()
    {
        InitializeComponent();
        SizeChanged += (_, _) => SizeMonth();
        RefreshLanguage();
    }

    internal void RefreshLanguage()
    {
        DrawHead();
        SetPageLabels();
        UpdateSourceName();
        Refresh();
    }

    private string Weekday(int index)
    {
        var day = (DayOfWeek)(((int)_style.FirstDay + index) % 7);
        return L.Chinese ? L.Culture.DateTimeFormat.GetShortestDayName(day)
            : L.Culture.DateTimeFormat.GetAbbreviatedDayName(day);
    }

    private static string DescribeDay(DateTime day, bool today, bool selected, bool scheduled) =>
        day.ToString("D", L.Culture) + (today ? L.T("Card.DateToday") : "") +
        (selected ? L.T("Card.DateSelected") : "") + (scheduled ? L.T("Card.DateScheduled") : "");
    private DateTime WeekStart(DateTime day)
    {
        // At most six earlier dates can belong to the same displayed week.
        DateTime first = day.Date;
        for (int n = 0; n < 6 && first.DayOfWeek != _style.FirstDay; n++)
            first = first.AddDays(-1);
        return first;
    }

    private void DrawHead()
    {
        MonthHead.Children.Clear();
        for (int i = 0; i < 7; i++)
        {
            var day = Label(Weekday(i), "Muted", 12);
            day.HorizontalAlignment = HorizontalAlignment.Center;
            MonthHead.Children.Add(day);
        }
    }

    internal void Configure(Options options, bool movable)
    {
        var old = _style;
        bool filtersChanged = old.CategoryRules != options.CategoryRules || old.ShowCompleted != options.ShowCompleted;
        if (filtersChanged)
        {
            _categories = new(options.CategoryRules);
            _markers.Clear();
            ResetRows();
        }
        _style = options;
        PanelBase.Opacity = options.Opacity;
        PanelBase.CornerRadius = Frame.CornerRadius = new CornerRadius(options.Radius);
        Viewport.Visibility = FootBar.Visibility = options.Compact ? Visibility.Collapsed : Visibility.Visible;
        if (old.Compact != options.Compact) SizeMonth();
        HandleArea.Cursor = movable ? Cursors.SizeAll : Cursors.Arrow;
        ToolTipService.SetIsEnabled(HandleArea, movable);
        if (filtersChanged || old.FirstDay != options.FirstDay || old.Compact != options.Compact) { DrawHead(); Refresh(); }
        else if (old.TextSize != options.TextSize || old.LineGap != options.LineGap ||
            old.ShowLocations != options.ShowLocations || old.ShowProgress != options.ShowProgress) ShowEvents();
    }

    public void SetClock(DateTime now)
    {
        if (_now.Date != now.Date && Selected == _now.Date)
        {
            Selected = now.Date;
            ResetRows();
            SelectedChanged?.Invoke(Selected);
        }
        _now = now;
        Refresh();
    }

    internal void SetPlans(PlanEntry[] plans)
    {
        _plans = plans;
        SetCalendars(_sources);
    }

    internal void UseSamples(bool enable)
    {
        _sample = enable;
        SetCalendars(_sources);
    }

    internal void SetCalendars(LoadedSource[] sources)
    {
        _sources = sources;
        _markers.Clear();
        UpdateSourceName();
        ResetRows();
        Refresh();
    }

    private void UpdateSourceName()
    {
        SourceName.Text = ScreenPrivate ? App.PlanningText("Private calendars", "私人日历") : Sample ? L.T("Card.Sample") : _sources.Length switch
        {
            0 => L.T("Card.Personal"),
            1 when _plans.Length == 0 => _sources[0].Source.Name,
            _ => L.T("Card.Local", _sources.Length + (_plans.Length > 0 ? 1 : 0))
        };
        SourceName.ToolTip = SourceName.Text;
    }

    private void ResetRows()
    {
        _expanded = -1;
        _showDone = false;
        _shown = PageSize;
        Viewport.ScrollToTop();
    }

    private string?[] Markers(DateTime day)
    {
        if (Sample) return SampleAgenda.ForDay(day, _now).Count == 0 ? [] : [null];
        if (_markers.TryGetValue(day, out var cached)) return cached;
        if (_markers.Count > 500) _markers.Clear();
        var colors = new List<string?>(3);
        void Add(string? hex) { if (!colors.Contains(hex)) colors.Add(hex); }
        foreach (var p in _plans)
        {
            if ((p.Done && !_style.ShowCompleted) ||
                !(p.IsTask ? TaskScheduleDefaults.HasTaskOnDay(p, day) : PersonalAgenda.Includes(p, day)) || !_categories.Visible(p.Category)) continue;
            Add(_categories.Color(p.Category));
            if (colors.Count == 3) break;
        }
        if (colors.Count < 3 && _sources.Length > 0)
        {
            if (_sources.Length == 1 || _style.CategoryRules.Length == 0)
            {
                foreach (var source in _sources)
                {
                    foreach (var item in source.Calendar.ForDay(day))
                    {
                        if (!_categories.Visible(item)) continue;
                        Add(_categories.Color(item) ?? source.Source.ColorHex);
                        if (colors.Count == 3 || _style.CategoryRules.Length == 0) break;
                    }
                    if (colors.Count == 3) break;
                }
            }
            else foreach (var eventRow in Occurrences.ForDay(_sources, day, _categories))
            {
                Add(_categories.Color(eventRow.Item));
                if (colors.Count == 3) break;
            }
        }
        return _markers[day] = colors.ToArray();
    }

    private static StackPanel Dots(string?[] colors, bool chosen)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom, Height = 5 };
        foreach (string? color in colors)
        {
            var dot = new Border { Width = 5, Height = 5, CornerRadius = new(3), Margin = new(1,0,1,0) };
            if (CategoryMap.Swatch(color) is { } brush)
            {
                dot.Background = brush;
                if (chosen)
                {
                    dot.BorderThickness = new(1);
                    dot.SetResourceReference(Border.BorderBrushProperty, "OnAccent");
                }
            }
            else dot.SetResourceReference(Border.BackgroundProperty, chosen ? "OnAccent" : "Accent");
            strip.Children.Add(dot);
        }
        return strip;
    }

    private IReadOnlyList<AgendaItem> ForDay(DateTime day)
    {
        if (Sample) return SampleAgenda.ForDay(day, _now);
        var personal = PersonalAgenda.ForDay(_plans, day, _categories);
        return Occurrences.ForDay(_sources, day, _categories).Select(row => _sources.Length == 1 ? row.Item : row.Item with {
            Location = row.Item.Location.Length == 0 ? row.Sources : row.Item.Location + "  ·  " + row.Sources
        }).Concat(personal).OrderByDescending(e => e.AllDay).ThenBy(e => e.Start).ToArray();
    }

    public void SelectDay(DateTime day)
    {
        if (day.Date == Selected || day.Year is 1 or 9999) return;
        Selected = day.Date;
        ResetRows();
        Refresh();
        SelectedChanged?.Invoke(Selected);
    }

    public void Move(int days)
    {
        double remaining = days < 0 ? (Selected - DateTime.MinValue).TotalDays : (DateTime.MaxValue - Selected).TotalDays;
        if (remaining >= Math.Abs((double)days) + 7) SelectDay(Selected.AddDays(days));
    }

    private void DragHeader(object sender, MouseButtonEventArgs e) => RequestedDrag?.Invoke();
    private void OpenSettings(object sender, RoutedEventArgs e) => RequestedSettings?.Invoke();
    private void Today(object sender, RoutedEventArgs e) => SelectDay(_now.Date);
    private void Earlier(object sender, RoutedEventArgs e) => Page(-1);
    private void Later(object sender, RoutedEventArgs e) => Page(1);
    private void SwitchView(object sender, RoutedEventArgs e) => SetMonth(sender == ChooseMonth);

    private static TextBlock Label(string text, string role, double size, bool strong = false)
    {
        var element = new TextBlock
        {
            Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal
        };
        element.SetResourceReference(ForegroundProperty, role);
        return element;
    }

    private void Refresh()
    {
        DateTitle.Text = IsMonth ? CalendarDateLabels.ShortMonth(Selected, L.Culture, year: false)
            : CalendarDateLabels.ShortDay(Selected, L.Culture);
        DateTitle.ToolTip = Selected.ToString(IsMonth ? "Y" : "D", L.Culture);
        AutomationProperties.SetName(DateTitle, (string)DateTitle.ToolTip);
        WeekTitle.Text = Selected.ToString(L.T(!IsMonth && Selected.Year == _now.Year ?
            "Card.WeekdayFormat" : "Card.YearFormat"), L.Culture);
        if (IsMonth)
        {
            DrawMonth();
            ShowEvents();
            return;
        }
        WeekStrip.Children.Clear();
        DateTime first = WeekStart(Selected);
        for (int i = 0; i < 7; i++)
        {
            var day = first.AddDays(i);
            bool selected = day == Selected, today = day == _now.Date;
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var weekday = Label(Weekday(i), selected ? "Accent" : "Muted", 12);
            weekday.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(weekday);
            var number = Label(day.Day.ToString(L.Culture), selected || today ? "Accent" : "Text", 15, selected || today);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            number.VerticalAlignment = VerticalAlignment.Center;
            var ring = new Border { Width = 32, Height = 32, CornerRadius = new(16), Child = number,
                Margin = new(0,4,0,3), BorderThickness = new(1.2) };
            if (today) ring.SetResourceReference(Border.BorderBrushProperty, "Accent");
            if (selected) ring.SetResourceReference(Border.BackgroundProperty, "Tint");
            stack.Children.Add(ring);
            var colors = Markers(day);
            bool scheduled = colors.Length != 0;
            stack.Children.Add(Dots(colors, false));
            string description = DescribeDay(day, today, selected, scheduled);
            var button = new Button { Content = stack, Padding = new(0, 3, 0, 3), ToolTip = description };
            AutomationProperties.SetName(button, description);
            button.Click += (_, _) => SelectDay(day);
            WeekStrip.Children.Add(button);
        }
        ShowEvents();
    }

    internal void RefreshScreenPrivacy() { UpdateSourceName(); ShowEvents(); }
    private bool ScreenPrivate => Application.Current is App app && app.ScreenPrivacy;
    private static string HiddenTitle => App.PlanningText("Private item", "私人事项");
    private void ShowEvents()
    {
        Rows.Children.Clear();
        if (_style.Compact)
        {
            Count.Text = $"{Selected.ToString("ddd", L.Culture)} · {CalendarDateLabels.ShortDay(Selected, L.Culture)}";
            return;
        }
        var items = ForDay(Selected);
        var tasks = _plans.Where(p => TaskScheduleDefaults.HasTaskOnDay(p, Selected) && _categories.Visible(p.Category))
            .OrderBy(p => p.Done).ThenBy(p => (TaskScheduleDefaults.WorkBlocksOn(p, Selected).FirstOrDefault()?.Start.TimeOfDay ?? p.Time)).ToArray();
        string heading = IsMonth ? CalendarDateLabels.ShortDay(Selected, L.Culture) :
            L.T(Selected == _now.Date ? "Card.TodayAgenda" : "Card.Agenda");
        int done = tasks.Count(p => p.Done);
        bool collapse = !_style.ShowCompleted && !_showDone;
        int total = items.Count + tasks.Length - (collapse ? done : 0);
        Count.Text = L.T(total == 1 ? "Card.CountOne" : "Card.Count", heading, total);
        if (items.Count + tasks.Length == 0)
        {
            var empty = Label(L.T("Card.Empty"), "Text", 15);
            empty.Margin = IsMonth ? new(0,6,0,4) : new(0,42,0,14);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            Rows.Children.Add(empty);
            var days = _sources.SelectMany(s => s.Calendar.Dates).Distinct()
                .Where(day => _style.CategoryRules.Length == 0 || Markers(day).Length > 0)
                .Concat(_plans.Where(p => (!p.Done || _style.ShowCompleted) && _categories.Visible(p.Category))
                    .SelectMany(p => TaskSchedule.Blocks(p).Select(block => block.Start.Date).Prepend(p.Day))).ToArray();
            var next = days.Where(day => day > Selected).Cast<DateTime?>().Min();
            var previous = days.Cast<DateTime?>().Max();
            if (next == null && previous == null && Selected == _now.Date) return;
            var back = new Button { Content = L.T(next.HasValue ? "Card.NextDate" :
                previous.HasValue ? "Card.LastDate" : "Card.GoToday"), HorizontalAlignment = HorizontalAlignment.Center };
            back.SetResourceReference(ForegroundProperty, "Accent");
            back.Click += (_, _) => SelectDay(next ?? previous ?? _now.Date);
            Rows.Children.Add(back);
        }
        for (int i = 0; i < Math.Min(_shown, items.Count); i++) Rows.Children.Add(EventRow(items[i], i));
        if (items.Count > _shown)
        {
            var more = new Button { Content = L.T("Card.More", items.Count - _shown) };
            more.Click += (_, _) => { _shown += PageSize; ShowEvents(); };
            Rows.Children.Add(more);
        }
        if (tasks.Length > 0)
        {
            var name = Label(L.T("Card.Tasks", tasks.Count(p => p.Done), tasks.Length), "Accent", 13, true);
            name.Margin = new(5,12,0,4);
            Rows.Children.Add(name);
            foreach (var task in tasks)
                if (!task.Done || !collapse) Rows.Children.Add(TaskRow(task));
            if (!_style.ShowCompleted && done > 0)
            {
                var completed = new Button { Content = collapse ? L.T("Plans.Completed", done) : L.T("Plans.Close"),
                    HorizontalAlignment = HorizontalAlignment.Left, FontSize = 13 };
                completed.Click += (_, _) => { _showDone = !_showDone; ShowEvents(); };
                Rows.Children.Add(completed);
            }
        }
    }

    private Button TaskRow(PlanEntry task)
    {
        var row = new DockPanel();
        var mark = new Border { Width = 17, Height = 17, CornerRadius = new(4), BorderThickness = new(1.4),
            Margin = new(0,0,10,0), VerticalAlignment = VerticalAlignment.Center };
        mark.SetResourceReference(Border.BorderBrushProperty, "Accent");
        if (CategoryMap.Swatch(_categories.Color(task.Category)) is { } brush) mark.BorderBrush = brush;
        if (task.Done)
        {
            mark.SetResourceReference(Border.BackgroundProperty, "Accent");
            var check = new System.Windows.Shapes.Path { Data = Geometry.Parse("M2,6 L5,9 L12,2"),
                StrokeThickness = 1.7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            check.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "OnAccent");
            mark.Child = check;
        }
        row.Children.Add(mark);
        var working = TaskScheduleDefaults.WorkBlocksOn(task, Selected);
        var clock = working.FirstOrDefault()?.Start ?? (task.Time is { } dueClock ? task.Day + dueClock : (DateTime?)null);
        if (clock is { } time)
        {
            string display = working.Length > 0 ? L.T("TaskInbox.WorkAt", (time.Date == Selected ? time.ToString("HH:mm", L.Culture) : CalendarDateLabels.ShortDay(time, L.Culture) + " " + time.ToString("HH:mm", L.Culture)))
                : time.ToString("HH:mm", L.Culture);
            if (working.Length > 1) display = L.T("TaskBlocks.MoreToday", display, working.Length - 1);
            var label = Label(display, "Muted", 13);
            DockPanel.SetDock(label, Dock.Right);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new(8,0,0,0);
            row.Children.Add(label);
        }
        var text = Label(ScreenPrivate ? HiddenTitle : task.Title, task.Done ? "Muted" : "Text", _style.TextSize);
        TypographyPolicy.UseReadingFont(text);
        if (task.Done) text.TextDecorations = TextDecorations.Strikethrough;
        text.TextWrapping = TextWrapping.Wrap;
        text.LineHeight = _style.TextSize * 1.3 + _style.LineGap;
        row.Children.Add(text);
        var button = new Button { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new(6, 4, 8, 4), ToolTip = L.T(task.Done ? "Card.UndoTask" : "Card.CompleteTask") };
        AutomationProperties.SetName(button, L.T(task.Done ? "Card.Done" : "Card.Pending", ScreenPrivate ? HiddenTitle : task.Title));
        button.Click += (_, _) => ToggleTask?.Invoke(task.Id);
        return button;
    }

    private Button EventRow(AgendaItem item, int index)
    {
        bool open = _expanded == index;
        bool current = !item.AllDay && item.Start <= _now && _now < item.End && Selected == _now.Date;
        string Clock(DateTime when) => (when.Date == Selected ? "" : CalendarDateLabels.ShortDay(when, L.Culture) + " ") +
            when.ToString("HH:mm", L.Culture);
        var start = item.AllDay ? L.T("Card.AllDay") : item.Start.Date < Selected ? L.T("Card.Ongoing") : Clock(item.Start);
        string location = _style.ShowLocations && !ScreenPrivate ? item.Location : "";
        var end = item.AllDay || item.Start == item.End ? location :
            L.T("Card.Ends", Clock(item.End)) + (location.Length == 0 ? "" : "  ·  " + location);
        var layout = new Grid();
        double clockWidth = !L.Chinese ? Math.Max(68, _style.TextSize * 4.65) : Math.Max(61, _style.TextSize * 3.8);
        layout.ColumnDefinitions.Add(new() { Width = new GridLength(clockWidth) });
        layout.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var time = Label(start, current ? "Accent" : "Muted", _style.TextSize - 1, true);
        TypographyPolicy.UseAlignedNumbers(time);
        time.Margin = new(0, 1, 0, 0);
        layout.Children.Add(time);
        var text = new StackPanel();
        Grid.SetColumn(text, 1);
        var title = Label(ScreenPrivate ? HiddenTitle : item.Title, current ? "Accent" : "Text", _style.TextSize, true);
        TypographyPolicy.UseReadingFont(title);
        if (open) { title.TextWrapping = TextWrapping.Wrap; title.LineHeight = _style.TextSize * 1.3 + _style.LineGap; }
        text.Children.Add(title);
        var line = Label(end, "Muted", Math.Max(12, _style.TextSize - 3));
        if (location.Length > 0)
        {
            // Keep the clock on the UI baseline, and give freeform location text its saved reading family.
            line.Text = "";
            string timing = item.AllDay || item.Start == item.End ? "" : L.T("Card.Ends", Clock(item.End)) + "  ·  ";
            if (timing.Length > 0) line.Inlines.Add(new System.Windows.Documents.Run(timing));
            var place = new System.Windows.Documents.Run(location);
            place.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "ReadingFamily");
            line.Inlines.Add(place);
        }
        line.Margin = new(0,_style.LineGap,0,0);
        if (open) line.TextWrapping = TextWrapping.Wrap;
        if (end.Length > 0) text.Children.Add(line);
        if (current && _style.ShowProgress)
        {
            var progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 3, BorderThickness = new(0),
                Value = (_now - item.Start).TotalSeconds / (item.End - item.Start).TotalSeconds, Margin = new(0,8,0,0) };
            progress.SetResourceReference(BackgroundProperty, "Border");
            progress.SetResourceReference(ForegroundProperty, "Accent");
            text.Children.Add(progress);
        }
        if (open)
        {
            var details = Label(item.AllDay ? L.T("Card.AllDayEvent") : item.Start == item.End ? Clock(item.Start) :
                L.T("Card.Duration", Clock(item.Start), Clock(item.End), (item.End-item.Start).TotalMinutes), "Accent", 12);
            details.TextWrapping = TextWrapping.Wrap;
            details.Margin = new(0,7,0,0);
            text.Children.Add(details);
        }
        layout.Children.Add(text);
        if (CategoryMap.Swatch(_categories.Color(item)) is { } color)
            layout.Children.Add(new Border { Width = 3, Margin = new(-7,2,0,2), HorizontalAlignment = HorizontalAlignment.Left,
                Background = color, CornerRadius = new(1.5) });
        var button = new Button { Content = layout, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = IsMonth ? new(10,7,10,7) : new(10,10,10,10), Margin = new(0,1,0,2), ToolTip = open ? L.T("Card.Collapse") : ScreenPrivate ? HiddenTitle : item.Title };
        AutomationProperties.SetName(button, $"{start} {(ScreenPrivate ? HiddenTitle : item.Title)} {end}");
        if (open || current) button.SetResourceReference(BackgroundProperty, "Tint");
        button.Click += (_, _) =>
        {
            _expanded = open ? -1 : index;
            ShowEvents();
            if (index < Rows.Children.Count) ((FrameworkElement)Rows.Children[index]).BringIntoView();
        };
        return button;
    }
}
