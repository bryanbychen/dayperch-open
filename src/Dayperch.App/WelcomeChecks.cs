// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Dayperch.Core;

namespace Dayperch.App;

internal static class WelcomeChecks
{
    internal static void Run(string root, Action<bool, string> require)
    {
        string folder = Path.Combine(Path.GetFullPath(root), $"welcome-{Guid.NewGuid():N}");
        string marker = Path.Combine(folder, "welcome.dismissed");
        string preferences = Path.Combine(folder, "preferences.json");

        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        try
        {
            require(WelcomeWindow.ShouldShow(folder) && !Directory.Exists(folder),
                "checking a fresh install does not write to disk");

            var guide = new WelcomeWindow(folder);
            require(guide.LanguagePicker.SelectedIndex == (L.English ? 0 : 1) &&
                guide.Heading.Text == L.T("Intro.CalendarTitle") && Equals(guide.NextButton.Content, L.T("Intro.Next")),
                "guide starts in the selected language");
            require(guide.Dismiss.IsChecked == true && guide.BackButton.Visibility == Visibility.Hidden &&
                guide.SkipButton.Visibility == Visibility.Visible && guide.StepNumber.Text == "1 / 3",
                "the guide starts on the first step with dismissal selected");
            guide.Dismiss.IsChecked = false;
            Click(guide.NextButton);
            string second = guide.Heading.Text;
            require(guide.StepNumber.Text == "2 / 3" && guide.BackButton.Visibility == Visibility.Visible &&
                guide.Illustrations.Children[0].Visibility == Visibility.Collapsed &&
                guide.Illustrations.Children[1].Visibility == Visibility.Visible,
                "next switches both progress and illustration");
            Click(guide.NextButton);
            require(guide.StepNumber.Text == "3 / 3" && Equals(guide.NextButton.Content, L.T("Intro.Finish")) &&
                guide.SkipButton.Visibility == Visibility.Hidden && guide.Heading.Text != second,
                "the last step offers completion");
            Click(guide.BackButton);
            require(guide.Heading.Text == second && guide.Dismiss.IsChecked == false,
                "back preserves the user's dismissal choice");
            guide.Dismiss.IsChecked = true;
            Click(guide.NextButton);
            Click(guide.NextButton);
            require(!Directory.Exists(folder), "closing an offline preview never dismisses the live guide");

            WelcomeWindow.Remember(folder, false);
            require(!Directory.Exists(folder), "opting in needs no marker or directory");
            Directory.CreateDirectory(folder);
            File.WriteAllText(preferences, """{"Version":1}""");
            require(WelcomeWindow.ShouldShow(folder), "an existing settings file does not suppress the new guide");
            WelcomeWindow.Remember(folder, true);
            WelcomeWindow.Remember(folder, true);
            require(!WelcomeWindow.ShouldShow(folder) && new FileInfo(marker).Length == 0,
                "repeated dismissals leave one empty marker");

            var review = new WelcomeWindow(folder);
            review.Dismiss.IsChecked = false;
            Click(review.SkipButton);
            require(!WelcomeWindow.ShouldShow(folder), "a detached review cannot remove a dismissal");
            WelcomeWindow.Remember(folder, false);
            require(WelcomeWindow.ShouldShow(folder) && File.ReadAllText(preferences) == """{"Version":1}""" &&
                Directory.GetFileSystemEntries(folder).Length == 1,
                "opting in again restores startup without changing preferences");
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                File.Delete(marker);
                File.Delete(preferences);
                Directory.Delete(folder);
            }
        }
    }
}
