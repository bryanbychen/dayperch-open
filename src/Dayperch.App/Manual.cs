// SPDX-License-Identifier: Apache-2.0
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Dayperch.Core;

namespace Dayperch.App;

internal sealed class ManualTopic : Expander
{
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || e.Key is not (Key.Space or Key.Enter) || Keyboard.Modifiers != ModifierKeys.None ||
            (e.OriginalSource != this && e.OriginalSource is not ToggleButton { TemplatedParent: ManualTopic }))
            return;
        e.Handled = true;
        if (!e.IsRepeat) IsExpanded = !IsExpanded;
    }
}

public partial class ControlCenter
{
    internal void OpenFeedback() => new FeedbackWindow { Owner = this }.ShowDialog();

    internal static Stream OpenManual(string code)
    {
        var assembly = typeof(ControlCenter).Assembly;
        return assembly.GetManifestResourceStream(code == "en" || code == "zh-CN" ? "Dayperch.Manual." + code : "Dayperch.Manual.manual." + code) ??
            assembly.GetManifestResourceStream("Dayperch.Manual.en")!;
    }

    private void BuildManual()
    {
        ManualPage.Children.Clear();
        var wrappingLabel = (DataTemplate)FindResource("HelpWrappingLabel");
        var feedback = new Button
        {
            Name = "OpenFeedbackButton", Content = L.T("Feedback.Open"),
            ContentTemplate = wrappingLabel, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 10), MinHeight = 34, Padding = new Thickness(10, 7, 10, 7)
        };
        feedback.Click += (_, _) => OpenFeedback();
        ManualPage.Children.Add(feedback);
        var backup = new Button
        {
            Name = "LocalBackupButton", Content = L.T("Backup.Open"),
            ContentTemplate = wrappingLabel, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 10), MinHeight = 34, Padding = new Thickness(10, 7, 10, 7)
        };
        backup.Click += (_, _) => { if (!TourActive) new BackupWindow(this, _app.BackupSource).ShowDialog(); };
        ManualPage.Children.Add(backup);
        using var reader = new StreamReader(OpenManual(L.Code));
        StackPanel? body = null;
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("# ")) continue;
            if (line.StartsWith("## "))
            {
                body = new StackPanel
                {
                    Margin = new Thickness(14, 10, 14, 8), MaxWidth = 680,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                var topic = new ManualTopic
                {
                    Header = line[3..], HeaderTemplate = wrappingLabel, Content = body, IsExpanded = false,
                    FontWeight = FontWeights.SemiBold, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(10, 7, 10, 7)
                };
                topic.SetResourceReference(Control.FontSizeProperty, "UiHelpHeadingSize");
                topic.SetResourceReference(Control.ForegroundProperty, "Text");
                topic.SetResourceReference(Control.BackgroundProperty, "Background");
                topic.SetResourceReference(Control.BorderBrushProperty, "Border");
                topic.BorderThickness = new Thickness(1);
                AutomationProperties.SetHeadingLevel(topic, AutomationHeadingLevel.Level2);
                ManualPage.Children.Add(topic);
                continue;
            }
            bool subheading = line.StartsWith("### ");
            var text = new TextBlock
            {
                Text = subheading ? line[4..] : line,
                FontWeight = subheading ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap,
                LineStackingStrategy = LineStackingStrategy.MaxHeight,
                Margin = subheading ? new Thickness(0, (body?.Children.Count ?? 0) > 0 ? 8 : 0, 0, 6) : new Thickness(0, 0, 0, 12)
            };
            text.SetResourceReference(TextBlock.FontSizeProperty, subheading ? "UiSectionSize" : "UiHelpBodySize");
            text.SetResourceReference(TextBlock.LineHeightProperty, "UiHelpLineHeight");
            if (subheading) AutomationProperties.SetHeadingLevel(text, AutomationHeadingLevel.Level3);
            (body ?? ManualPage).Children.Add(text);
        }
    }
}
