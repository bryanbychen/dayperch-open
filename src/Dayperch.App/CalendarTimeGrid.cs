// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Dayperch.Core;

namespace Dayperch.App;

internal sealed class CalendarTimeGrid : UserControl
{
    private const double Gutter = 53;
    private const int MinutesPerDay = 1440;
    private readonly Grid _headers = new();
    private readonly Grid _allDay = new();
    private readonly Canvas _timeline = new() { ClipToBounds = true, SnapsToDevicePixels = true };
    private readonly ScrollViewer _viewer;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMinutes(1) };
    private DateTime _first;
    private int _days = 1;
    internal const int DefaultHourHeight = 68;
    private const int MinimumHourHeight = 32, MaximumHourHeight = 112, ZoomStep = 8;
    private int _hourHeight = DefaultHourHeight;
    internal int HourHeight => _hourHeight;
    internal static bool IsValidZoom(int height) => height is >= MinimumHourHeight and <= MaximumHourHeight;

    // Called before drawing a restored profile; restoring is not a user edit.
    internal void RestoreZoom(int height)
    {
        if (IsValidZoom(height)) ResizeHour(height, 0);
    }
    private bool _initialScroll;
    private IReadOnlyList<CalendarDisplayEvent> _events = [];
    private FrameworkElement? _nowMarker;
    private Drag? _drag;
    private Drag? _inboxPreview;
    internal Func<IDataObject, PlanEntry?>? GetInboxTask { get; set; }
    internal event Action<Guid, CalendarSlot>? InboxDropRequested;
    internal event Action<LocalClockIssue>? InvalidLocalTime;

    private sealed record Drag(CalendarDisplayEvent Item, Button Button, Point Origin, int Day, int Mode)
    {
        internal CalendarSlot? Candidate { get; set; }
        internal List<Border> Previews { get; } = [];
        internal Border? TimeLabel { get; set; }
        internal bool Started { get; set; }
    }

    internal event Action<CalendarDisplayEvent>? EventInvoked;
    internal event Action<CalendarSlot>? CreateRequested;
    internal event Action<CalendarDisplayEvent, CalendarSlot>? ChangeRequested;
    internal event Action<int>? ZoomChanged;

    internal CalendarTimeGrid()
    {
        ClipToBounds = true;
        _timeline.SetResourceReference(BackgroundProperty, "Surface");
        _timeline.Height = _hourHeight * 24;
        _timeline.SizeChanged += (_, e) => { if (e.WidthChanged) BuildTime(); };
        _timeline.MouseLeftButtonDown += CreateInBlank;
        _timeline.Focusable = true;
        AutomationProperties.SetName(_timeline, L.T("Locales.TimeGrid"));
        _timeline.PreviewKeyDown += GridKey;
        _timeline.AllowDrop = true;
        _timeline.PreviewDragEnter += InboxDragOver;
        _timeline.PreviewDragOver += InboxDragOver;
        _timeline.PreviewDragLeave += (_, _) => ClearInboxPreview();
        _timeline.PreviewDrop += (_, e) =>
        {
            if (GetInboxTask?.Invoke(e.Data) is not { } task) return;
            ClearInboxPreview();
            var slot = InboxSlot(task, e.GetPosition(_timeline));
            e.Effects = slot != null ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
            if (slot != null)
            {
                var issue = LocalClockSafety.Check(slot);
                if (issue == LocalClockIssue.None) InboxDropRequested?.Invoke(task.Id, slot);
                else { e.Effects = DragDropEffects.None; InvalidLocalTime?.Invoke(issue); }
            }
        };
        _viewer = new ScrollViewer { Content = _timeline, VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        _viewer.PreviewMouseWheel += Zoom;
        var root = new DockPanel();
        DockPanel.SetDock(_headers, Dock.Top);
        root.Children.Add(_headers);
        var allDay = new ScrollViewer { Content = _allDay, MaxHeight = 96, VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        DockPanel.SetDock(allDay, Dock.Top);
        root.Children.Add(allDay);
        root.Children.Add(_viewer);
        _headers.Margin = new Thickness(0, 0, SystemParameters.VerticalScrollBarWidth, 0);
        _headers.SnapsToDevicePixels = _allDay.SnapsToDevicePixels = true;
        Content = root;
        _clock.Tick += (_, _) => UpdateClock();
        Loaded += (_, _) => { UpdateClock(); _clock.Start(); };
        Unloaded += (_, _) => { _clock.Stop(); CancelGesture(); ClearInboxPreview(); };
    }

    internal void Render(DateTime startDay, int days, IReadOnlyList<CalendarDisplayEvent> events)
    {
        if (days is not (1 or 7)) throw new ArgumentOutOfRangeException(nameof(days));
        bool sameHeaders = _first == startDay.Date && _days == days;
        _first = startDay.Date;
        _days = days;
        _events = events;
        AutomationProperties.SetName(_timeline, L.T("Locales.TimeGrid"));
        if (!sameHeaders)
        {
            Columns(_headers);
            Columns(_allDay);
        }
        BuildHeader();
        BuildAllDay();
        BuildTime();
        if (!_initialScroll)
        {
            _initialScroll = true;
            Dispatcher.InvokeAsync(() => _viewer.ScrollToVerticalOffset(7 * _hourHeight), DispatcherPriority.Loaded);
        }
    }

    internal void ClearPresentationItems()
    {
        _events = [];
        CancelGesture();
        ClearInboxPreview();
        _allDay.Children.Clear();
        _timeline.Children.Clear();
    }

    private void Columns(Grid grid)
    {
        grid.ColumnDefinitions.Clear();
        grid.ColumnDefinitions.Add(new() { Width = new(Gutter) });
        for (int i = 0; i < _days; ++i) grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
    }

    private void BuildHeader()
    {
        _headers.Children.Clear();
        for (int i = 0; i < _days; ++i)
        {
            var day = _first.AddDays(i);
            var caption = new StackPanel();
            caption.Children.Add(new TextBlock
            {
                Text = L.Culture.DateTimeFormat.GetAbbreviatedDayName(day.DayOfWeek),
                TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap
            });
            caption.Children.Add(new TextBlock
            {
                Text = CalendarDateLabels.ShortDay(day, L.Culture),
                TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                FontWeight = FontWeights.SemiBold
            });
            caption.Children.Add(new TextBlock { Text = "+", TextAlignment = TextAlignment.Center });
            var button = new Button
            {
                Content = caption, Padding = new Thickness(1, 4, 1, 4), MinWidth = 0,
                ToolTip = day.ToString("D", L.Culture),
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(button, L.T("Locales.AddAllDay", day.ToString("D", L.Culture)));
            button.Click += (_, _) => CreateRequested?.Invoke(new(day, day.AddDays(1), true));
            Grid.SetColumn(button, i + 1);
            _headers.Children.Add(button);
        }
        AddGridRightEdge(_headers);
    }

    private void BuildAllDay()
    {
        _allDay.Children.Clear();
        var label = Caption(L.T("Card.AllDay"));
        label.Margin = new Thickness(4);
        _allDay.Children.Add(label);
        for (int i = 0; i < _days; ++i)
        {
            DateTime day = _first.AddDays(i);
            var list = new StackPanel();
            list.SetResourceReference(Panel.BackgroundProperty, "Background");
            list.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount != 2) return;
                e.Handled = true;
                CreateRequested?.Invoke(new(day, day.AddDays(1), true));
            };
            foreach (var item in _events.Where(x => x.AllDay && x.Start.Date <= day && x.End > day)
                         .OrderBy(x => x.Start).ThenBy(x => x.Title, StringComparer.CurrentCulture))
            {
                var button = EventButton(item, compact: true);
                button.Margin = new Thickness(2, 1, 2, 1);
                list.Children.Add(button);
            }
            Grid.SetColumn(list, i + 1);
            _allDay.Children.Add(list);
        }
        AddGridRightEdge(_allDay);
    }

    private void BuildTime()
    {
        CancelGesture();
        ClearInboxPreview();
        if (_first == default || _timeline.ActualWidth <= Gutter) return;
        _timeline.Children.Clear();
        _nowMarker = null;
        double dayWidth = DayWidth;
        for (int hour = 0; hour <= 24; ++hour)
        {
            double y = hour * _hourHeight;
            var guide = GuideLine();
            Put(guide, Gutter, y, dayWidth * _days, 1);
            if (hour < 24)
            {
                var text = Caption(hour.ToString("00", L.Culture) + ":00");
                text.FontSize = 11;
                TypographyPolicy.UseAlignedNumbers(text);
                Put(text, 5, y + 1, Gutter - 6, 17);
            }
        }
        var (right, lineWidth) = RightEdge(_timeline.ActualWidth, VisualTreeHelper.GetDpi(_timeline).DpiScaleX);
        for (int i = 0; i < _days; ++i)
            Put(GuideLine(), Gutter + i * dayWidth, 0, lineWidth, 24 * _hourHeight);
        var endEdge = MakeRightEdge();
        Put(endEdge, right, 0, lineWidth, 24 * _hourHeight);
        for (int dayIndex = 0; dayIndex < _days; ++dayIndex)
        {
            DateTime day = _first.AddDays(dayIndex);
            var pieces = new List<CalendarTimeGridLayout.Span<CalendarDisplayEvent>>();
            foreach (var item in _events.Where(x => !x.AllDay))
                if (CalendarTimeGridLayout.Clip(item.Start, item.End, day) is { } part)
                    pieces.Add(new(item, part.StartMinute, part.EndMinute));
            foreach (var entry in CalendarTimeGridLayout.AssignLanes(pieces))
            {
                var piece = entry.Segment;
                double laneWidth = dayWidth / entry.Count;
                var button = EventButton(piece.Item, compact: false);
                double top = piece.StartMinute / 60 * _hourHeight;
                double height = Math.Max(10, (piece.EndMinute - piece.StartMinute) / 60 * _hourHeight - 1);
                height = Math.Min(height, 24 * _hourHeight - top);
                Put(button, Gutter + dayIndex * dayWidth + entry.Index * laneWidth + 2, top,
                    Math.Max(1, laneWidth - 3), height);
                if (CanAdjust(piece.Item))
                    EnableDrag(button, piece.Item, dayIndex, day, height);
            }
        }
        UpdateClock();
    }

    private Button EventButton(CalendarDisplayEvent item, bool compact)
    {
        string title = item.IsTask ? (item.TaskDone ? "✓ " : "□ ") + item.Title : item.Title;
        var display = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Top, FontWeight = FontWeights.SemiBold };
        TypographyPolicy.UseReadingFont(display);
        var note = item.LocalNote;
        var labels = new StackPanel { ClipToBounds = true };
        labels.Children.Add(display);
        TextBlock? excerpt = null;
        if (!compact && !string.IsNullOrWhiteSpace(note))
        {
            string line = note.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
            excerpt = new TextBlock { Text = line, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0), Visibility = Visibility.Collapsed };
            // Both lines inherit the same verified glass contrast; the note is secondary by size and weight.
            TypographyPolicy.UseReadingFont(excerpt);
            AutomationProperties.SetAutomationId(excerpt, "CalendarLocalNoteExcerpt");
            labels.Children.Add(excerpt);
        }
        var button = new CalendarGlassButton(item.ColorHex,
            compact ? CalendarGlassDensity.AllDay : CalendarGlassDensity.Timed, compact ? "Background" : "Surface")
        {
            Content = labels, Padding = new Thickness(4, compact ? 2 : 1, 3, 1),
            MinHeight = compact ? 29 : 0,
            VerticalContentAlignment = VerticalAlignment.Top, HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        var details = item.AllDay ? item.Title : $"{item.Start.ToString("g", L.Culture)} – {item.End.ToString("g", L.Culture)}  {item.Title}";
        if (item.IsTask) details += " · " + L.T(item.TaskDone ? "TaskSchedule.Completed" : "TaskSchedule.Incomplete");
        if (!compact)
        {
            void FitContent(double width, double height)
            {
                // Keep the one title line inside a real quarter-hour slot without enlarging the hitbox.
                // Very short slots still expose the full title through tooltip/UIA.
                bool tight = height < 23;
                display.FontSize = tight ? Math.Clamp((height - 2) * .69, 6.0, 11.5) : 14.0;
                button.Padding = new Thickness(4, tight ? 0 : 1, 3, tight ? 0 : 1);
                if (excerpt != null) excerpt.Visibility = CanShowRemark(width, height) ? Visibility.Visible : Visibility.Collapsed;
            }
            button.SizeChanged += (_, e) => FitContent(e.NewSize.Width, e.NewSize.Height);
        }
        string noteText = string.IsNullOrWhiteSpace(note) ? "" : L.T("CalendarNote.Label") + ": " + note;
        button.ToolTip = details + (string.IsNullOrWhiteSpace(item.Calendar) ? "" : "\n" + item.Calendar) +
            (noteText.Length == 0 ? "" : "\n\n" + noteText);
        AutomationProperties.SetName(button, details);
        string help = CanAdjust(item) ? L.T("LocalClock.AdjustHint") : "";
        if (noteText.Length > 0) help = help.Length == 0 ? noteText : help + "\n" + noteText;
        if (help.Length > 0) AutomationProperties.SetHelpText(button, help);
        button.Click += (_, _) => EventInvoked?.Invoke(item);
        return button;
    }

    internal static bool CanShowRemark(double width, double height) => width >= 112 && height >= 44;

    // The previous x == ActualWidth draw was entirely outside the clipped Canvas.
    internal static (double X, double Width) RightEdge(double available, double dpi)
    {
        double width = 1 / Math.Max(dpi, 1);
        return (Math.Max(0, available - width), width);
    }

    private static Border MakeRightEdge()
    {
        var line = new Border { IsHitTestVisible = false, SnapsToDevicePixels = true };
        AutomationProperties.SetAutomationId(line, "CalendarRightEdge");
        line.SetResourceReference(BackgroundProperty, SystemParameters.HighContrast ? SystemColors.WindowTextBrushKey : "Border");
        return line;
    }

    private void AddGridRightEdge(Grid grid)
    {
        var edge = MakeRightEdge();
        edge.Width = RightEdge(0, VisualTreeHelper.GetDpi(grid).DpiScaleX).Width;
        edge.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(edge, _days);
        grid.Children.Add(edge);
    }

    private static TextBlock Caption(string caption)
    {
        var label = new TextBlock { Text = caption, IsHitTestVisible = false, TextTrimming = TextTrimming.CharacterEllipsis };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return label;
    }

    private static Border GuideLine()
    {
        var line = new Border { IsHitTestVisible = false };
        line.SetResourceReference(BackgroundProperty, "Border");
        return line;
    }

    private void UpdateClock()
    {
        if (_nowMarker != null) { _timeline.Children.Remove(_nowMarker); _nowMarker = null; }
        var now = DateTime.Now;
        int day = (now.Date - _first).Days;
        if (day < 0 || day >= _days || DayWidth <= 0) return;
        var line = new Border { IsHitTestVisible = false };
        line.SetResourceReference(BackgroundProperty, SystemParameters.HighContrast ? SystemColors.HighlightBrushKey : "Accent");
        _nowMarker = line;
        Put(line, Gutter + day * DayWidth, now.TimeOfDay.TotalHours * _hourHeight, DayWidth, 2);
    }

    private void Put(FrameworkElement element, double left, double top, double width, double height)
    {
        element.Width = width;
        element.Height = height;
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        _timeline.Children.Add(element);
    }

    private double DayWidth => Math.Max(0, (_timeline.ActualWidth - Gutter) / _days);
    private int DayAt(double x) => Math.Clamp((int)Math.Floor((x - Gutter) / Math.Max(1, DayWidth)), 0, _days - 1);

    private void Zoom(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || _drag != null) return;
        ChangeZoom(e.Delta, e.GetPosition(_viewer).Y);
        e.Handled = true;
    }

    internal void ChangeZoom(int wheelDelta, double pointerY)
    {
        if (wheelDelta == 0) return;
        int next = Math.Clamp(_hourHeight + Math.Sign(wheelDelta) * ZoomStep, MinimumHourHeight, MaximumHourHeight);
        if (ResizeHour(next, pointerY)) ZoomChanged?.Invoke(next);
    }

    private bool ResizeHour(int height, double pointerY)
    {
        if (_hourHeight == height) return false;
        double anchor = (pointerY + _viewer.VerticalOffset) / _hourHeight;
        _hourHeight = height;
        _timeline.Height = 24 * _hourHeight;
        BuildTime();
        _viewer.ScrollToVerticalOffset(Math.Max(0, anchor * _hourHeight - pointerY));
        return true;
    }

    private void CreateInBlank(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || e.OriginalSource != _timeline || _first == default) return;
        var p = e.GetPosition(_timeline);
        if (p.X < Gutter) return;
        int start = Math.Clamp(CalendarTimeGridLayout.Snap(p.Y / _hourHeight * 60), 0, MinutesPerDay - CalendarTimeGridLayout.SnapMinutes);
        var day = _first.AddDays(DayAt(p.X));
        CreateRequested?.Invoke(new(day.AddMinutes(start), day.AddMinutes(Math.Min(MinutesPerDay, start + 30))));
        e.Handled = true;
    }

    private void InboxDragOver(object sender, DragEventArgs e)
    {
        if (GetInboxTask?.Invoke(e.Data) is not { } task) return;
        var pointer = e.GetPosition(_timeline);
        var slot = InboxSlot(task, pointer);
        e.Effects = slot != null && LocalClockSafety.Check(slot) == LocalClockIssue.None ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
        if (slot is not { } next) { ClearInboxPreview(); return; }
        var fake = new CalendarDisplayEvent("", task.Title, next.Start, next.End, false, "", "", "", true, LocalId: task.Id, IsTask: true);
        _inboxPreview ??= new(fake, new Button(), default, 0, 0);
        PreviewDrag(_inboxPreview, next, DayAt(pointer.X), pointer.Y);
    }

    internal void ClearInboxPreview()
    {
        if (_inboxPreview != null) ClearPreviews(_inboxPreview);
        _inboxPreview = null;
    }

    internal CalendarSlot? InboxSlot(PlanEntry task, Point pointer)
    {
        if (!task.IsTask || task.Done || TaskSchedule.Slot(task) != null || _first == default ||
            pointer.X < Gutter || pointer.X >= _timeline.ActualWidth || pointer.Y < 0 || pointer.Y >= _timeline.Height)
            return null;
        int start = Math.Clamp(CalendarTimeGridLayout.Snap(pointer.Y / _hourHeight * 60), 0, MinutesPerDay - CalendarTimeGridLayout.SnapMinutes);
        return TaskScheduleDefaults.At(task, _first.AddDays(DayAt(pointer.X)).AddMinutes(start));
    }

    private void EnableDrag(Button button, CalendarDisplayEvent item, int day, DateTime shownDay, double height)
    {
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 1) return;
            Point origin = e.GetPosition(_timeline);
            double at = e.GetPosition(button).Y;
            int mode = height >= 20 && at <= 5 && item.Start.Date == shownDay ? -1 :
                height >= 20 && at >= height - 5 && item.End > shownDay && item.End <= shownDay.AddDays(1) ? 1 : 0;
            BeginGesture(item, button, origin, day, mode);
        };
        button.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || _drag is not { } drag || !ReferenceEquals(drag.Button, button)) return;
            e.Handled = UpdateGesture(e.GetPosition(_timeline));
        };
        button.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (_drag is not { } drag || !ReferenceEquals(drag.Button, button)) return;
            if (drag.Started) UpdateGesture(e.GetPosition(_timeline));
            e.Handled = CompleteGesture();
        };
        button.LostMouseCapture += (_, _) =>
        {
            if (ReferenceEquals(_drag?.Button, button)) CancelGesture();
        };
        button.PreviewKeyDown += (_, e) =>
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is not (Key.Up or Key.Down) ||
                (Keyboard.Modifiers != ModifierKeys.Alt && Keyboard.Modifiers != (ModifierKeys.Alt | ModifierKeys.Shift))) return;
            int delta = key == Key.Down ? 15 : -15;
            var shifted = Shift(item, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 1 : 0, delta);
            if (shifted != null) SubmitAdjusted(item, shifted);
            e.Handled = true;
        };
    }

    internal static bool CanAdjust(CalendarDisplayEvent item) =>
        item.Editable && !item.Repeating && !item.AllDay && item.LocalId.HasValue && item.End > item.Start;

    internal bool BeginGesture(CalendarDisplayEvent item, Button button, Point origin, int day, int mode)
    {
        CancelGesture();
        if (!CanAdjust(item) || day < 0 || day >= _days || mode is < -1 or > 1) return false;
        _drag = new(item, button, origin, day, mode);
        return true;
    }

    internal bool UpdateGesture(Point pointer)
    {
        if (_drag is not { } drag) return false;
        if (!drag.Started && Math.Abs(pointer.X - drag.Origin.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pointer.Y - drag.Origin.Y) < SystemParameters.MinimumVerticalDragDistance) return false;
        drag.Started = true;
        int pointerDay = DayAt(pointer.X);
        double y = Math.Clamp(pointer.Y, 0, 24 * _hourHeight);
        // Snap the movement, never the original date/time or its duration.
        int delta = (pointerDay - drag.Day) * MinutesPerDay +
            CalendarTimeGridLayout.Snap((y - drag.Origin.Y) / _hourHeight * 60);
        drag.Candidate = Shift(drag.Item, drag.Mode, delta);
        PreviewDrag(drag, drag.Candidate, pointerDay, y);
        return true;
    }

    internal bool CompleteGesture()
    {
        if (_drag is not { } drag) return false;
        var candidate = drag.Candidate;
        CancelGesture();
        if (drag.Started && candidate is { } slot && (slot.Start != drag.Item.Start || slot.End != drag.Item.End))
            SubmitAdjusted(drag.Item, slot);
        return drag.Started;
    }

    private void SubmitAdjusted(CalendarDisplayEvent item, CalendarSlot slot)
    {
        var issue = LocalClockSafety.Check(slot);
        if (issue == LocalClockIssue.None) ChangeRequested?.Invoke(item, slot);
        else InvalidLocalTime?.Invoke(issue);
    }

    internal void FocusTimeline() => _timeline.Focus();

    internal static CalendarSlot? Shift(CalendarDisplayEvent item, int mode, int delta)
    {
        if (!CanAdjust(item) || mode is < -1 or > 1) return null;
        try
        {
            var start = mode <= 0 ? item.Start.AddMinutes(delta) : item.Start;
            var end = mode >= 0 ? item.End.AddMinutes(delta) : item.End;
            if (end <= start || (item.IsTask && end - start > TimeSpan.FromDays(1))) return null;
            return new(start, end);
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private void PreviewDrag(Drag drag, CalendarSlot? slot, int dayIndex, double pointerY)
    {
        ClearPreviews(drag);
        if (slot is { } range)
        {
            for (int i = 0; i < _days; i++)
            {
                if (CalendarTimeGridLayout.Clip(range.Start, range.End, _first.AddDays(i)) is not { } part) continue;
                var ghost = new Border { Opacity = .50, IsHitTestVisible = false, BorderThickness = new Thickness(2) };
                ghost.SetResourceReference(BackgroundProperty, SystemParameters.HighContrast ? SystemColors.HighlightBrushKey : "Tint");
                ghost.SetResourceReference(BorderBrushProperty, SystemParameters.HighContrast ? SystemColors.HighlightBrushKey : "Accent");
                drag.Previews.Add(ghost);
                Put(ghost, Gutter + i * DayWidth + 2, part.StartMinute / 60 * _hourHeight,
                    Math.Max(0, DayWidth - 4), Math.Max(0, (part.EndMinute - part.StartMinute) / 60 * _hourHeight));
            }
        }
        var text = new TextBlock { Text = SlotLabel(slot), FontSize = 12, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        text.SetResourceReference(TextBlock.ForegroundProperty, SystemParameters.HighContrast ? SystemColors.WindowTextBrushKey : "Text");
        var badge = new Border { Child = text, Padding = new Thickness(7, 0, 7, 0), CornerRadius = new(6),
            BorderThickness = new(1), IsHitTestVisible = false };
        badge.SetResourceReference(BackgroundProperty, SystemParameters.HighContrast ? SystemColors.WindowBrushKey : "Surface");
        badge.SetResourceReference(BorderBrushProperty, SystemParameters.HighContrast ? SystemColors.WindowTextBrushKey : "Accent");
        drag.TimeLabel = badge;
        double width = Math.Min(238, Math.Max(1, _timeline.ActualWidth - Gutter - 6));
        const double height = 25;
        double top = Math.Clamp(pointerY + 12, _viewer.VerticalOffset + 2,
            Math.Max(_viewer.VerticalOffset + 2, _viewer.VerticalOffset + _viewer.ViewportHeight - height - 2));
        Put(badge, Math.Clamp(Gutter + dayIndex * DayWidth + 6, Gutter, Math.Max(Gutter, _timeline.ActualWidth - width - 2)), top, width, height);
    }

    internal static string SlotLabel(CalendarSlot? slot)
    {
        if (slot is not { } span) return L.T("CalView.DropInvalid");
        var issue = LocalClockSafety.Check(span);
        if (issue != LocalClockIssue.None) return L.T("LocalClock." + issue);
        string Clock(DateTime when) => when.ToString("HH:mm", L.Culture);
        string start = L.T("Plans.Day", span.Start) + " " + Clock(span.Start);
        string end = span.Start.Date == span.End.Date ? Clock(span.End) : L.T("Plans.Day", span.End) + " " + Clock(span.End);
        return L.T("CalView.DropRange", start, end);
    }

    internal string? GestureLabel => (_drag?.TimeLabel?.Child as TextBlock)?.Text;

    private void GridKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.OriginalSource == _timeline && Keyboard.Modifiers == ModifierKeys.Control && _first != default)
        {
            var day = _first <= DateTime.Today && DateTime.Today < _first.AddDays(_days) ? DateTime.Today : _first;
            CreateRequested?.Invoke(new(day.AddHours(9), day.AddHours(9.5)));
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && CancelGesture()) e.Handled = true;
    }

    internal bool CancelGesture()
    {
        if (_drag is not { } drag) return false;
        _drag = null;
        ClearPreviews(drag);
        if (drag.Started && drag.Button.IsMouseCaptured) drag.Button.ReleaseMouseCapture();
        return drag.Started;
    }

    private void ClearPreviews(Drag drag)
    {
        foreach (var ghost in drag.Previews) _timeline.Children.Remove(ghost);
        drag.Previews.Clear();
        if (drag.TimeLabel != null) _timeline.Children.Remove(drag.TimeLabel);
        drag.TimeLabel = null;
    }
}
