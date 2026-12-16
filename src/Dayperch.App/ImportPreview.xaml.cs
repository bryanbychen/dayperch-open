// SPDX-License-Identifier: Apache-2.0
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dayperch.Core;

namespace Dayperch.App;

internal partial class ImportPreview : Window
{
    public bool FollowFile => Track.IsChecked == true;

    public ImportPreview(LoadedSource source, DateTime today, bool replace = false)
    {
        InitializeComponent();
        TitleBar.Attach(this, ChromeRoot);
        var area = SystemParameters.WorkArea;
        MaxWidth = Math.Min(Width, area.Width);
        MaxHeight = Math.Min(MaxHeight, area.Height);
        Loaded += (_, _) => Confirm.Focus();
        var cal = source.Calendar;
        Heading.Text = source.Source.Name;
        Heading.ToolTip = Heading.Text;
        if (source.Source.Feed != null || source.Source.ColorHex != null) Stripe.Visibility = Visibility.Visible;
        if (source.Source.ColorHex is { } color)
            Stripe.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        Summary.Text = L.T("Import.Summary", cal.UpcomingCount(today), cal.Count);
        void AddLine(string value)
        {
            Samples.Children.Add(new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0,6,0,6), ToolTip = value });
        }
        foreach (var item in cal.Preview(today))
        {
            string time = item.AllDay ? L.T("Import.AllDay") : item.Start.ToString("HH:mm", L.Culture);
            AddLine(L.T("Import.Sample", item.Start, time, item.Title));
        }
        if (Samples.Children.Count == 0) AddLine(cal.LastDate is { } last
            ? L.T("Import.LastEvent", last) : L.T("Import.Empty"));
        Range.ToolTip = L.T("Import.Range", cal.From, cal.Until.AddDays(-1));
        if (source.Source.Feed is { } feed)
        {
            Track.Visibility = Visibility.Collapsed;
            ModeHint.Visibility = Visibility.Collapsed;
            ((StackPanel)Track.Parent).Children.Add(new TextBlock {
                Text = L.T("Sync.Host", FeedClient.Normalize(feed.Address).IdnHost),
                MaxWidth = 396, TextTrimming = TextTrimming.CharacterEllipsis
            });
            Confirm.Content = L.T(replace ? "Sync.Save" : "Sync.Subscribe");
        }
        else UpdateMode();
    }

    private void TrackingChanged(object sender, RoutedEventArgs e) => UpdateMode();
    private void UpdateMode()
    {
        ModeHint.ToolTip = FollowFile ? L.T("Import.TrackHint")
            : L.T("Import.CopyHint");
        Confirm.Content = FollowFile ? L.T("Import.TrackAction") : L.T("Import.CopyAction");
    }
    private void Accept(object sender, RoutedEventArgs e) => DialogResult = true;
}
