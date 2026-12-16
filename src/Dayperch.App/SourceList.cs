// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Dayperch.Core;

namespace Dayperch.App;

// No calendar names or paths in visibility markers. The A2 encrypted document stays compatible.
internal sealed class SourceFilters(string folder)
{
    private string Marker(Guid id) => Path.Combine(folder, "filters", id.ToString("N") + ".hidden");
    public bool Visible(Guid id) => !File.Exists(Marker(id));

    public bool Set(Guid id, bool visible)
    {
        try
        {
            var path = Marker(id);
            if (visible)
            {
                if (File.Exists(path)) File.Delete(path);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var marker = File.Open(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
            }
            return Visible(id) == visible;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return false; }
    }
}

public partial class ControlCenter
{
    private SourceFilters? _filters;
    private readonly HashSet<Guid> _hidden = [];
    private IEnumerable<LoadedSource> ActiveSources => _googleOverlay is { } google ?
        _loaded.Where(s => !_hidden.Contains(s.Source.Id)).Append(google) : _loaded.Where(s => !_hidden.Contains(s.Source.Id));

    private void UpdateCalendars()
    {
        var shown = ActiveSources.ToArray();
        UpdateSourceTitle();
        _app.Widget.Card.SetCalendars(shown);
        Preview.UseSamples(DesignTab.IsChecked == true && _loaded.Length == 0);
        Preview.SetCalendars(shown);
        ShowImported(Preview.Selected);
        NotifySourceView();
        RefreshCalendarViews();
    }

    private void UpdateSourceTitle()
    {
        var title = L.T("Import.Local");
        LibraryTitle.Text = _loaded.Length == 0 ? title : $"{title}   {_loaded.Length - _hidden.Count} / {_loaded.Length}";
    }

    private void BuildSources(LoadedSource[] sources, bool reloadVisibility = true, StackPanel? destination = null)
    {
        var target = destination ?? SourceTools;
        target.Children.Clear();
        if (reloadVisibility) _hidden.Clear();
        foreach (var source in sources)
        {
            var id = source.Source.Id;
            bool visible = reloadVisibility ? _filters?.Visible(id) ?? true : !_hidden.Contains(id);
            if (!visible) _hidden.Add(id);
            var box = new DockPanel { Margin = new Thickness(0, 1, 0, 4) };
            Button Command(string name, string description, Action handler)
            {
                var button = new Button { Content = name, Padding = new Thickness(5,4,5,4), ToolTip = description, FontSize = 13 };
                button.Click += (_, _) => handler();
                AutomationProperties.SetName(button, name + " " + source.Source.Name);
                DockPanel.SetDock(button, Dock.Right);
                box.Children.Add(button);
                return button;
            }
            Command(L.T("Import.Remove"), L.T("Import.RemoveHint"), () => RemoveFile(source)).IsEnabled = _library is not { FailedCount: > 0 };
            if (source.Source.Feed != null)
            {
                Command(L.T("Sync.Edit"), L.T("Sync.EditHint"), () => EditSubscription(source));
                bool running = _downloads.ContainsKey(id);
                Command(L.T(running ? "Sync.Stop" : "Import.Refresh"), L.T(running ? "Sync.Stop" : "Sync.RefreshHint"),
                    () => RefreshSubscription(source, true));
            }
            if (source.Source.Path != null) Command(L.T("Import.Refresh"), L.T("Import.RefreshHint"), () => RefreshFile(source));
            var locate = Command(L.T("Import.Locate"), L.T("Import.LocateHint"), () => Locate(source));
            locate.IsEnabled = visible;
            var toggle = new CheckBox { IsChecked = visible, ToolTip = L.T("Import.VisibleHint"), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(toggle, L.T("Import.Show", source.Source.Name));
            box.Children.Add(toggle);
            var title = new TextBlock { Text = source.Caption, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center, ToolTip = source.Caption };
            box.Children.Add(title);
            toggle.Click += (_, _) =>
            {
                bool next = toggle.IsChecked == true;
                if (_filters?.Set(id, next) == false)
                {
                    SetImportStatus("Import.VisibilityFailed");
                    toggle.IsChecked = !next;
                    return;
                }
                if (next) _hidden.Remove(id);
                else _hidden.Add(id);
                locate.IsEnabled = next;
                if (destination != null) BuildSources(_loaded, false);
                UpdateCalendars();
            };
            if (source.Source.Feed != null)
            {
                box.Children.Remove(title);
                box.Children.Remove(toggle);
                var caption = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
                caption.Children.Add(toggle);
                title.FontWeight = FontWeights.SemiBold;
                var status = new TextBlock { Text = !_downloads.ContainsKey(id) && _failures.TryGetValue(id, out var failure) ? L.T(failure.Key) : FeedStatus(source.Source), VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, Margin = new Thickness(8, 0, 0, 0),
                    ToolTip = FeedStatus(source.Source), MaxWidth = 204 };
                status.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                DockPanel.SetDock(status, Dock.Right);
                caption.Children.Add(status);
                title.Text = source.Source.Name;
                caption.Children.Add(title);
                var row = new StackPanel { Margin = new Thickness(0, 5, 0, 8) };
                row.Children.Add(caption);
                box.HorizontalAlignment = HorizontalAlignment.Right;
                row.Children.Add(box);
                if (CategoryMap.Swatch(source.Source.ColorHex) is { } color)
                    caption.Children.Insert(1, Dot(color));
                if (destination != null)
                {
                    var provider = new TextBlock { Text = source.Source.Provider == "Other" ? "iCal" : source.Source.Provider,
                        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,10,0) };
                    provider.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                    caption.Children.Insert(1, provider);
                }
                target.Children.Add(row);
            }
            else
            {
                if (CategoryMap.Swatch(source.Source.ColorHex) is { } color)
                    box.Children.Insert(box.Children.Count - 1, Dot(color));
                target.Children.Add(box);
                if (destination != null)
                {
                    var swatches = new ColorPicker { ColorHex = source.Source.ColorHex, HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(21,0,0,10) };
                    swatches.ColorChanged += (_, _) => SetFileColor(id, swatches.ColorHex);
                    target.Children.Add(swatches);
                }
            }
        }
    }

    private static Border Dot(System.Windows.Media.Brush brush) => new() { Background = brush,
        Width = 9, Height = 9, CornerRadius = new(5), Margin = new(0,0,8,0), VerticalAlignment = VerticalAlignment.Center };

    private async void SetFileColor(Guid id, string? color)
    {
        if (_library is not { } library) return;
        await Execute(async () =>
        {
            await System.Threading.Tasks.Task.Run(() => library.SetFileColor(id, color));
            DisplaySources(library.Snapshot);
        });
    }

    private void ShowImported(DateTime day) => RenderImportedEvents(day, ActiveSources);
    internal void RefreshImportedEvents() => ShowImported(Preview.Selected);

    internal void RenderImportedEvents(DateTime day, IEnumerable<LoadedSource> sources)
    {
        ImportedRows.Children.Clear();
        var categories = new CategoryMap(Draft.CategoryRules);
        var events = Occurrences.ForDay(sources, day, categories).ToArray();
        if (events.Length == 0) return;
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,10,0,6) };
        heading.Children.Add(new TextBlock { Text = L.T("Import.EventCount", events.Length), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var info = new Button { Style = (Style)FindResource("Info"), ToolTip = L.T("Import.ReadOnlyHint") };
        AutomationProperties.SetName(info, L.T("Import.AboutEvents"));
        heading.Children.Add(info);
        ImportedRows.Children.Add(heading);
        // Measure the language's actual labels in the chosen interface font, rather
        // than forcing non-English phrases into a 62-DIP column. Long entries wrap
        // inside a bounded column so there is still room for the event title.
        var face = new Typeface(FontFamily, FontStyle, FontWeights.SemiBold, FontStretch);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double width = new[] { L.T("Import.AllDay"), L.T("Import.Overnight"), "00:00" }
            .Max(text => new FormattedText(text, L.Culture, FlowDirection, face, FontSize, Brushes.Black, dpi).Width);
        double clockWidth = Math.Clamp(Math.Ceiling(width) + 10, 70, 138);
        int cursor = 0;
        void Append()
        {
            int end = Math.Min(events.Length, cursor + 30);
            for (; cursor < end; cursor++)
            {
                var (_, names, item) = events[cursor];
                string when = item.AllDay ? L.T("Import.AllDay") : item.Start.Date < day.Date ? L.T("Import.Overnight") : item.Start.ToString("HH:mm", L.Culture);
                var group = new DockPanel { Margin = new Thickness(6,12,6,12) };
                var clock = new TextBlock { Text = when, Width = clockWidth, FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0,0,6,0), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                clock.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                if (CategoryMap.Swatch(categories.Color(item)) is { } color) group.Children.Add(Dot(color));
                group.Children.Add(clock);
                group.Children.Add(new TextBlock { Text = item.Title, ToolTip = names + " · " + item.Title,
                    TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                var line = new Border { BorderThickness = new Thickness(0,1,0,0), Child = group };
                line.SetResourceReference(Border.BorderBrushProperty, "Border");
                ImportedRows.Children.Add(line);
            }
            if (cursor >= events.Length) return;
            var more = new Button { Content = L.T("Import.More", events.Length - cursor) };
            more.Click += (_, _) => { ImportedRows.Children.Remove(more); Append(); };
            ImportedRows.Children.Add(more);
        }
        Append();
    }
}
