// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace Dayperch.App;

internal static class HelpAccordionChecks
{
    internal static void Run(ControlCenter center, Action<bool, string> require)
    {
        var topics = center.ManualPage.Children.OfType<ManualTopic>().ToArray();
        require(topics.Length >= 10 && topics.All(t => !t.IsExpanded && t.Content is StackPanel { Children.Count: > 0 }),
            "manual groups all help paragraphs under individually collapsed topics");
        require(center.ManualPage.Children.OfType<Button>().Any(b => b.Name == "OpenFeedbackButton" && b.IsTabStop),
            "Help exposes the keyboard-accessible local feedback entry");
        var language = Dayperch.Core.L.Code;
        try
        {
            foreach (var code in new[] { "en", "zh-CN" })
            {
                Dayperch.Core.L.Select(code);
                var feedback = new FeedbackWindow();
                try
                {
                    feedback.ShowActivated = false;
                    feedback.Show();
                    feedback.UpdateLayout();
                    var defaultReport = feedback.Preview.Text;
                    require(feedback.IsLoaded && feedback.Preview.IsReadOnly && feedback.Copy.IsTabStop &&
                        defaultReport.Contains(FeedbackWindow.Version, StringComparison.Ordinal) &&
                        defaultReport.Contains("Windows ", StringComparison.Ordinal) &&
                        defaultReport.Split('\n').Length == 3,
                        "feedback renders a copy-only default report with strictly version and coarse platform metadata");
                    feedback.Kind.SelectedIndex = 1;
                    feedback.Details.Text = "Synthetic feedback details";
                    require(feedback.Preview.Text.Contains(Dayperch.Core.L.T("Feedback.Suggestion"), StringComparison.Ordinal) &&
                        feedback.Preview.Text.EndsWith(feedback.Details.Text, StringComparison.Ordinal),
                        "changing report type and explicitly entered details updates the preview in both languages");
                    feedback.Details.Clear();
                    require(!feedback.Preview.Text.Contains("Synthetic feedback details", StringComparison.Ordinal),
                        "feedback does not retain text after it has been cleared");
                }
                finally { feedback.Close(); }
            }
        }
        finally { Dayperch.Core.L.Select(language); }
        using var reader = new StreamReader(ControlCenter.OpenManual(language));
        var sourceLines = new System.Collections.Generic.List<string>();
        while (reader.ReadLine() is { } sourceLine)
        {
            if (string.IsNullOrWhiteSpace(sourceLine) || sourceLine.StartsWith("# ")) continue;
            sourceLines.Add(sourceLine.StartsWith("### ") ? sourceLine[4..] :
                sourceLine.StartsWith("## ") ? sourceLine[3..] : sourceLine);
        }
        var renderedLines = topics.SelectMany(topic => new[] { (string)topic.Header }
            .Concat(((StackPanel)topic.Content).Children.OfType<TextBlock>().Select(block => block.Text)));
        require(topics.Length == 10 && sourceLines.SequenceEqual(renderedLines),
            "Help reading layout preserves all ten headings and every original paragraph in order");
        require(center.ManualPage.MaxWidth == 740 && topics.All(t => t.HeaderTemplate != null &&
            t.Content is StackPanel { MaxWidth: 680 } body && body.Children.OfType<TextBlock>().All(block =>
                block.TextWrapping == TextWrapping.Wrap && block.LineHeight >= 24)),
            "Help constrains wide lines and wraps headings and paragraphs in narrow windows");
        var first = topics[0];
        var second = topics[1];
        var peer = new ExpanderAutomationPeer(first);
        var pattern = (IExpandCollapseProvider)peer.GetPattern(PatternInterface.ExpandCollapse)!;
        pattern.Expand();
        require(pattern.ExpandCollapseState == ExpandCollapseState.Expanded && !second.IsExpanded,
            "automation expands one manual topic without changing its neighbor");
        pattern.Collapse();

        var source = HwndSource.FromHwnd(new WindowInteropHelper(center).EnsureHandle());
        bool Press(Key key)
        {
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            first.RaiseEvent(e);
            return e.Handled;
        }
        require(Press(Key.Space) && first.IsExpanded && Press(Key.Enter) && !first.IsExpanded,
            "Space and Enter toggle a manual topic using routed keyboard events");

        first.ApplyTemplate();
        var header = first.Template.FindName("HeaderSite", first) as System.Windows.Controls.Primitives.ToggleButton;
        require(header is { Focusable: true, IsTabStop: true }, "manual topic headers are keyboard tab stops");
    }
}
