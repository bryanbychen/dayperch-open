// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Dayperch.Core;

namespace Dayperch.App;

internal sealed class AgendaWindow : Window
{
    internal WrapPanel RangeChoices { get; } = new() { Orientation = Orientation.Horizontal };
    private int _days = 7;
    private readonly TextBlock _next = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly ListBox _rows = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly Func<DateTime, int, AgendaOverview.Row[]> _read;
    private DisplayLine[] _shown = [];
    internal sealed record DisplayLine(string Title, string Details = "", string Note = "", bool Heading = false)
    {
        public override string ToString() => string.Join(" ", new[] { Title, Details, Note }.Where(x => x.Length != 0));
    }
    private static readonly int[] Ranges = [7, 14, 31];

    internal AgendaWindow(Func<DateTime, int, AgendaOverview.Row[]> read, Options? typography = null)
    {
        _read = read;
        Title = L.T("Overview.Open");
        Width = Math.Min(690, SystemParameters.WorkArea.Width);
        Height = Math.Min(590, SystemParameters.WorkArea.Height);
        MinWidth = Math.Min(340, Width); MinHeight = Math.Min(260, Height);
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Surface");
        SetResourceReference(ForegroundProperty, "Text");
        SetResourceReference(FontFamilyProperty, "UiFamily");
        AutomationProperties.SetName(RangeChoices, L.T("Overview.Horizon"));
        KeyboardNavigation.SetDirectionalNavigation(RangeChoices, KeyboardNavigationMode.Cycle);
        foreach (int days in Ranges)
        {
            var choice = new RadioButton
            {
                Content = L.T("Overview.Range", days), GroupName = "AgendaHorizon",
                MinHeight = 38, MinWidth = 88, Padding = new(11, 7, 11, 7), Margin = new(0, 0, 8, 8),
                FontWeight = FontWeights.SemiBold, IsChecked = days == _days
            };
            choice.SetResourceReference(StyleProperty, "Segment");
            AutomationProperties.SetName(choice, L.T("Overview.Range", days));
            choice.Checked += (_, _) => { _days = days; Refresh(); };
            RangeChoices.Children.Add(choice);
        }
        AutomationProperties.SetName(_rows, L.T("Overview.Open"));
        _rows.SetResourceReference(BackgroundProperty, "Background");
        _rows.SetResourceReference(ForegroundProperty, "Text");
        var style = typography ?? new Options();
        var stack = new FrameworkElementFactory(typeof(StackPanel));
        stack.SetValue(FrameworkElement.MarginProperty, new Thickness(7, 6, 7, 6));
        FrameworkElementFactory Text(string property, string name, double size, bool authored)
        {
            var part = new FrameworkElementFactory(typeof(TextBlock), name);
            part.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(property));
            part.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            part.SetValue(TextBlock.FontSizeProperty, size);
            part.SetValue(TextBlock.LineHeightProperty, size * 1.3 + style.LineGap);
            part.SetResourceReference(TextBlock.ForegroundProperty, name == "TitleLine" ? "Text" : "Muted");
            if (authored) part.SetResourceReference(TextBlock.FontFamilyProperty, "ReadingFamily");
            stack.AppendChild(part);
            return part;
        }
        Text(nameof(DisplayLine.Title), "TitleLine", style.TextSize, authored: true)
            .SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        Text(nameof(DisplayLine.Details), "TimeLine", Math.Max(11, style.TextSize - 2), authored: false);
        Text(nameof(DisplayLine.Note), "NoteLine", Math.Max(11, style.TextSize - 2), authored: true);
        var template = new DataTemplate { VisualTree = stack };
        void CollapseEmpty(string property, string target)
        {
            var trigger = new DataTrigger { Binding = new System.Windows.Data.Binding(property), Value = "" };
            trigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed, target));
            template.Triggers.Add(trigger);
        }
        CollapseEmpty(nameof(DisplayLine.Details), "TimeLine");
        CollapseEmpty(nameof(DisplayLine.Note), "NoteLine");
        var dayHeader = new DataTrigger { Binding = new System.Windows.Data.Binding(nameof(DisplayLine.Heading)), Value = true };
        dayHeader.Setters.Add(new Setter(TextBlock.FontSizeProperty, (double)Math.Max(11, style.TextSize - 2), "TitleLine"));
        dayHeader.Setters.Add(new Setter(TextBlock.FontFamilyProperty, new DynamicResourceExtension("UiFamily"), "TitleLine"));
        template.Triggers.Add(dayHeader);
        _rows.ItemTemplate = template;
        ScrollViewer.SetVerticalScrollBarVisibility(_rows, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(_rows, ScrollBarVisibility.Disabled);
        var root = new DockPanel { Margin = new(20) };
        var header = new StackPanel { Margin = new(0, 0, 0, 12) };
        var horizon = new TextBlock { Text = L.T("Overview.Horizon"), Margin = new(0, 0, 0, 6) };
        horizon.SetResourceReference(ForegroundProperty, "Muted");
        header.Children.Add(horizon);
        header.Children.Add(RangeChoices);
        header.Children.Add(_next);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(_rows);
        WindowCaption.Decorate(this, root);
        Refresh();
        _timer.Tick += Tick;
        Loaded += (_, _) => { ((RadioButton)RangeChoices.Children[0]).Focus(); _timer.Start(); };
        Closed += (_, _) => { _timer.Stop(); _timer.Tick -= Tick; };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true; Close();
        };
    }

    private void Tick(object? sender, EventArgs args) => Refresh();

    internal void Refresh()
    {
        var now = DateTime.Now;
        var rows = _read(now.Date, _days);
        if (Application.Current is App { ScreenPrivacy: true })
            rows = rows.Select(row => row with { Title = App.PlanningText("Private item", "私人事项"), Source = "", Note = null }).ToArray();
        var next = AgendaOverview.Next(rows, now);
        string Countdown(int minutes) => minutes >= 1440
            ? L.T("Overview.DaysHours", minutes / 1440, (minutes % 1440) / 60)
            : minutes >= 60 ? L.T("Overview.HoursMinutes", minutes / 60, minutes % 60)
            : L.T("Overview.Minutes", minutes);
        _next.Text = next == null ? L.T("Overview.NoNext") : L.T("Overview.Next",
            next.Title, Countdown(AgendaOverview.MinutesRemaining(next.Start, now)));
        var lines = rows.GroupBy(item => item.Day)
            .SelectMany(group => new[] { new DisplayLine(group.Key.ToString("D", L.Culture), Heading: true) }.Concat(group.Select(Format))).ToArray();
        if (lines.Length == 0) lines = [new DisplayLine(L.T("Overview.Empty"), Heading: true)];
        if (_shown.SequenceEqual(lines)) return;
        _shown = lines;
        _rows.ItemsSource = lines;
    }

    private static DisplayLine Format(AgendaOverview.Row item)
    {
        string FormatClock(DateTime clock) => (clock.Date == item.Day ? "" : CalendarDateLabels.ShortDay(clock, L.Culture) + " ") +
            clock.ToString("HH:mm", L.Culture);
        string clock = item.AllDay ? L.T("Card.AllDay") : FormatClock(item.Start);
        if (!item.AllDay && item.End > item.Start) clock += " – " + FormatClock(item.End);
        return new(item.Title, clock + (item.Task ? "  ·  " + L.T("Intro.Task") : "")
            + (item.Source.Length == 0 ? "" : $"  ·  {item.Source}"), item.Note ?? "");
    }
}

public partial class ControlCenter
{
    private void OpenAgendaOverview(object sender, RoutedEventArgs e)
    {
        var window = new AgendaWindow((day, days) => AgendaOverview.List(ActiveSources, _personal,
            new CategoryMap(_app.Saved.CategoryRules), day, days), _app.Saved) { Owner = this };
        _app.ScreenPrivacyChanged += window.Refresh;
        try { window.ShowDialog(); }
        finally { _app.ScreenPrivacyChanged -= window.Refresh; }
    }
}
