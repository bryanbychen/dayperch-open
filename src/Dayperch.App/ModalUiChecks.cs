// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Dayperch.Core;

namespace Dayperch.App;

internal static class ModalUiChecks
{
    internal static void Run(App app, string run, Action<bool, string> require)
    {
        string prior = L.Code;
        var saved = app.Saved;
        string folder = Path.Combine(run, "new-chrome-fictional");
        Directory.CreateDirectory(folder);
        const string ical = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Modal QA//EN\r\n" +
            "BEGIN:VEVENT\r\nUID:modal-smoke@example.invalid\r\nDTSTAMP:20261214T000000Z\r\n" +
            "DTSTART:20261216T103017\r\nDTEND:20261216T110019\r\nSUMMARY:Fictional preview\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var mock = new LoadedSource(new CalendarSource(Guid.NewGuid(),
            "Fictional long calendar – preview only – no personal data", null, ical),
            LocalCalendar.Parse(ical, new DateTime(2026, 12, 16)));
        using var feed = new FeedClient();
        try
        {
            foreach (var lang in L.Languages.Select(x => x.Code))
            {
                app.SetLanguage(lang);
                app.Preview(saved with { Choice = lang is "fr-FR" or "ja-JP" or "en" or "en-US" ? ThemeChoice.Light : ThemeChoice.Dark,
                    Colors = ColorSet.Rust });
                var examples = new (Window Window, bool Resize, string? Footer)[]
                {
                    (app.Center.CreateWorkingHours(), true, "PlanningFooter"),
                    (new AgendaWindow((_, _) => []), true, null),
                    (new SubscriptionDialog(feed, null), false, "DialogActions"),
                    (new ImportPreview(mock, new DateTime(2026, 12, 16)), false, "DialogActions"),
                    (new WelcomeWindow(folder), false, "DialogActions"),
                    (new FeedbackWindow(), false, "DialogActions"),
                    (new BackupWindow(app.Center, folder), false, "DialogActions")
                };
                foreach (var (window, resizable, footer) in examples)
                {
                    try
                    {
                        window.Owner = app.Center;
                        window.ShowActivated = false;
                        window.Opacity = 0;
                        var max = new Size(Math.Min(window.Width, 472), Math.Min(window.MaxHeight, 435));
                        window.Width = max.Width;
                        window.MaxHeight = max.Height;
                        if (window.SizeToContent == SizeToContent.Manual) window.Height = max.Height;
                        window.Show();
                        window.UpdateLayout();
                        var caption = Descendants(window).OfType<WindowCaption>().Single();
                        require(new WindowInteropHelper(window).Handle != 0 &&
                            WindowChrome.GetWindowChrome(window) is { CaptionHeight: 38 } chrome &&
                            chrome.ResizeBorderThickness.Left == (resizable ? 6 : 0) &&
                            window.ResizeMode == (resizable ? ResizeMode.CanResize : ResizeMode.NoResize) &&
                            caption.MaximizeButton.IsVisible == resizable && caption.MinimizeButton.IsVisible == resizable &&
                            caption.CloseButton.IsVisible && caption.CloseButton.Focusable &&
                            AutomationProperties.GetName(caption.CloseButton) == L.T("Chrome.Close"),
                            $"{lang} {window.GetType().Name}: localized close and matching fixed or resizable native caption");
                        if (footer != null)
                        {
                            var actionArea = Descendants(window).OfType<Border>().FirstOrDefault(x => x.Name == footer ||
                                AutomationProperties.GetAutomationId(x) == footer);
                            var frame = (FrameworkElement)window.Content;
                            bool IsInFrame(FrameworkElement e)
                            {
                                var p = e.TranslatePoint(new Point(0, 0), frame);
                                return e.IsVisible && e.ActualHeight > 5 && p.Y >= 0 && p.Y + e.ActualHeight <= frame.ActualHeight + 1;
                            }
                            require(actionArea != null && IsInFrame(actionArea) &&
                                Descendants(actionArea).OfType<Button>().Where(b => b.IsVisible).All(IsInFrame) &&
                                Descendants(actionArea).OfType<Button>().Any(b => b.IsVisible && b.Focusable),
                                $"{lang} {window.GetType().Name}: fixed footer and keyboard-able commands fit the 472×435 DIP test window");
                        }
                    }
                    finally { window.Close(); }
                }
            }
        }
        finally
        {
            app.SetLanguage(prior);
            app.Preview(saved);
        }
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        if (root is not Visual) yield break;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
}
