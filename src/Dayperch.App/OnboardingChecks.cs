// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Dayperch.App;

internal static class OnboardingChecks
{
    internal static void Run(App app, string root, Action<bool, string> require, Action<FrameworkElement, int, int, string> capture)
    {
        var center = app.Center;
        double originalWidth = center.Width, originalHeight = center.Height, originalOpacity = center.Opacity;
        bool wasVisible = center.IsVisible, wasActivated = center.ShowActivated;
        center.ShowActivated = false;
        center.Opacity = 0;
        center.Width = 1080;
        center.Height = 724;
        if (!wasVisible) center.Show();
        var stepMarker = Path.Combine(root, "onboarding-welcome");
        var prefsFile = Path.Combine(root, "settings-write", "preferences.json");
        var priorPrefs = File.ReadAllBytes(prefsFile);
        var priorOptions = app.Saved;
        var plans = Path.Combine(root, "planner");
        string PlanFingerprint() => Directory.Exists(plans) ? string.Join(";", Directory.EnumerateFiles(plans).OrderBy(x => x)
            .Select(file => Path.GetFileName(file) + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file))))) : "";
        center.ShowCalendar();
        center.Preview.SetClock(DateTime.Now);
        var otherDay = DateTime.Today.AddDays(4);
        center.Preview.SelectDay(otherDay);
        center.Preview.SetMonth(false);
        center.Editor.PlanTitle.Text = "The private unsaved plan";
        center.Editor.PlanTitle.Select(4, 7);
        var storeBefore = PlanFingerprint();
        OnboardingTour Tour() => center.CurrentTour ?? throw new InvalidDataException("Tour was not opened");
        void Step(OnboardingTour.Stage wanted, string name)
        {
            center.UpdateLayout();
            require(Tour().Current == wanted, $"tour: {name} (actual {Tour().Current})");
        }
        void Click(ButtonBase button)
        {
            if (button is RadioButton radio) radio.IsChecked = true;
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        void TargetClick() => Click(Tour().Target as ButtonBase ?? throw new InvalidDataException("No actionable target in " + Tour().Current));
        void CoachNext() => Click(Tour().Overlay?.NextControl ?? throw new InvalidDataException("No coach next"));

        static bool Descends(DependencyObject? item, DependencyObject parent)
        {
            while (item != null)
            {
                if (ReferenceEquals(item, parent)) return true;
                item = item is Visual ? VisualTreeHelper.GetParent(item) : LogicalTreeHelper.GetParent(item);
            }
            return false;
        }

        try
        {
            require(WelcomeWindow.ShouldShow(stepMarker), "only an undismissed profile is eligible for automatic tour");
            app.ShowWelcome();
            Step(OnboardingTour.Stage.Start, "application entry opens the spotlight on its real main scene");
            require(center.IsVisible && Tour().Overlay != null && !center.OwnedWindows.OfType<WelcomeWindow>().Any(),
                "the production entry uses a real main window and does not open the old centered welcome dialog");
            CoachNext();
            Step(OnboardingTour.Stage.Today, "starting the tour highlights the real Today command");
            var calendarAction = Tour().Target!;
            var opening = OnboardingTour.VisibleBounds(calendarAction, center.Scene) ?? throw new InvalidDataException("today target clipped");
            var middle = new Point(opening.Left + opening.Width / 2, opening.Top + opening.Height / 2);
            require(Descends(center.Scene.InputHitTest(middle) as DependencyObject, calendarAction),
                "WPF hit testing reaches the real calendar button through the spotlight hole");
            var dimmed = new Point(center.Scene.ActualWidth - 2, center.Scene.ActualHeight - 2);
            require(Descends(center.Scene.InputHitTest(dimmed) as DependencyObject, Tour().Overlay!),
                "WPF hit testing routes outside the hole to the dimming layer");
            capture(center.Scene, 1080, 680, "spotlight-calendar.png");
            Click(center.CalendarTab);
            Step(OnboardingTour.Stage.Today, "unrelated real navigation does not advance the step");
            TargetClick();
            Step(OnboardingTour.Stage.Month, "real Today action advances");
            require(center.Preview.Selected == DateTime.Today && center.Editor.PlanTitle.Text == "The private unsaved plan",
                "the Today walkthrough can navigate without discarding a draft from another day");

            center.Width = 540;
            center.Height = 590;
            center.UpdateLayout();
            require(Tour().Overlay!.CanSeeNavigation(),
                "the documented Skip control stays fully visible in the actual narrow Spotlight window, independently of scrollable text");
            require(ReferenceEquals(Tour().Target, center.InlineView) && TourSpotlight.PlaceCard(new(540, 465),
                new Rect(480, 430, 40, 32), new(330, 210)).Right <= 532,
                "narrow windows switch to real inline calendar controls and place cards within the viewport");
            TargetClick();
            Step(OnboardingTour.Stage.Views, "using the inline calendar view switch advances");
            TargetClick();
            Step(OnboardingTour.Stage.ChooseView, "actual calendar views sidebar entry switches the tutorial module");
            var picker = center.CalendarViews.ViewSelector;
            picker.SelectedIndex = (picker.SelectedIndex + 1) % picker.Items.Count;
            Step(OnboardingTour.Stage.EventDetails, "actual Day, Week or Month selection reveals the New event entry");
            var countBeforeEventDemo = Application.Current.Windows.Count;
            TargetClick();
            require(Application.Current.Windows.Count == countBeforeEventDemo && PlanFingerprint() == storeBefore,
                "showing the event color and note entry opens no real editor and writes no plans");
            Step(OnboardingTour.Stage.Planner, "the event entry advances to planner practice");
            TargetClick();
            Step(OnboardingTour.Stage.Practice, "real open-editor action moves to task practice");
            require(center.Editor.TourPracticeActive && !center.Editor.TourPracticeHasValidTitle,
                "the real editor displays a fresh practice form and holds the prior draft");
            TargetClick();
            Step(OnboardingTour.Stage.Name, "real Task selector opens the naming step");
            CoachNext();
            Step(OnboardingTour.Stage.Name, "blank title cannot advance");
            center.Editor.PlanTitle.Text = "Spotlight fixture";
            Click(center.Editor.SavePlan);
            require(center.Editor.Entries.Items.Count == 0,
                "forcing save from the wrong practice step cannot write even a fake task");
            CoachNext();
            Step(OnboardingTour.Stage.Save, "finished title advances to actual Add action");
            Click(Tour().Overlay!.BackControl);
            Step(OnboardingTour.Stage.Name, "back returns to the previous genuine action");
            require(center.Editor.PlanTitle.Text == "Spotlight fixture", "back keeps the practice title");
            CoachNext();
            TargetClick();
            Step(OnboardingTour.Stage.PracticeResult, "real valid Save advances and shows the practice task");
            require(center.Editor.Entries.Items.Count == 1 && PlanFingerprint() == storeBefore,
                "the sample appears in the real list, never on disk or in normal plans");
            capture(center.Scene, 540, 520, "spotlight-practice-narrow.png");
            CoachNext();
            Step(OnboardingTour.Stage.InboxPractice, "continuing after task entry restores the real form and opens fake inbox practice");
            require(!center.Editor.TourPracticeActive && center.Editor.PlanTitle.Text == "The private unsaved plan" &&
                center.Editor.PlanTitle.SelectionStart == 4 && center.Editor.PlanTitle.SelectionLength == 7,
                "leaving the exercise restores the original draft and selection");
            require(center.CalendarViews.VisibleEvents.Length == 0 && center.CalendarViews.TaskInboxList.Items.Count == 1 &&
                center.CalendarViews.TaskInboxSchedule.IsEnabled, "real inbox renders exactly one fictional task and no private events during spotlight");
            Click(center.CalendarViews.TaskInboxSchedule);
            Step(OnboardingTour.Stage.BlockPractice, "the normal Schedule action makes the first fictional work block and advances");
            require(center.CalendarViews.VisibleEvents is [{ IsTask: true }] &&
                center.CalendarViews.PracticeBlockCount == 1 && PlanFingerprint() == storeBefore,
                "first spotlight block renders on the genuine grid with no disk mutation");
            Click(center.CalendarViews.PracticeSecondButton);
            require(center.CalendarViews.VisibleEvents.Length == 2 &&
                center.CalendarViews.VisibleEvents.Select(evt => evt.LocalId).Distinct().Count() == 1 && PlanFingerprint() == storeBefore,
                "second spotlight block belongs to the same fictional task and is never written");
            CoachNext();
            Step(OnboardingTour.Stage.Settings, "continuing clears fictional inbox state before showing Settings");

            Exception? modalError = null;
            bool taught = false;
            center.Dispatcher.InvokeAsync(() =>
            {
                var settings = center.PrepareSettings();
                try
                {
                    if (!settings.IsVisible) throw new InvalidDataException("No real Settings window opened");
                    settings.UpdateLayout();
                    Step(OnboardingTour.Stage.Appearance, "real Settings opens a new HWND with the same tour");
                    require(OnboardingTour.VisibleBounds(Tour().Target, settings.Sheet).HasValue,
                        "the Settings overlay resolves a visible real target in its own window coordinates");
                    capture(settings.Sheet, 830, 580, "spotlight-settings.png");
                    TargetClick();
                    Step(OnboardingTour.Stage.CloseSettings, "clicking the widget appearance page advances to Cancel");
                    TargetClick();
                    taught = true;
                }
                catch (Exception error) { modalError = error; if (settings.IsVisible) settings.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            TargetClick();
            if (modalError != null) throw new InvalidOperationException("Settings walkthrough failed", modalError);
            require(taught && app.Saved == priorOptions && File.ReadAllBytes(prefsFile).AsSpan().SequenceEqual(priorPrefs),
                "cancel returns to the main window without writing the theme or other preferences");
            Step(OnboardingTour.Stage.Personalization, "Settings closes before the main-window personalization step");
            var draftBeforeTheme = center.Draft;
            TargetClick();
            Step(OnboardingTour.Stage.Theme, "actual Personalization tab opens the theme picker");
            var theme = center.PersonalizationPage.ThemePicker;
            theme.SelectedIndex = (theme.SelectedIndex + 1) % theme.Items.Count;
            Step(OnboardingTour.Stage.UndoTheme, "a new theme previews and advances to Cancel");
            require(center.Draft.Choice != draftBeforeTheme.Choice && app.Saved == priorOptions,
                "the real Personalization theme previews with no saved change");
            TargetClick();
            require(center.Draft == draftBeforeTheme && File.ReadAllBytes(prefsFile).AsSpan().SequenceEqual(priorPrefs),
                "guided Cancel restores the original appearance draft without writing preferences");
            Step(OnboardingTour.Stage.Gallery, "canceling the theme reveals the photo gallery entry");
            bool pickerCalled = false;
            center.PickBackdropPaths = _ => { pickerCalled = true; return null; };
            try { TargetClick(); }
            finally { center.PickBackdropPaths = null; }
            require(!pickerCalled && center.Draft.BackdropGallery == draftBeforeTheme.BackdropGallery,
                "the gallery tour does not open the picker or modify the gallery");
            Step(OnboardingTour.Stage.Help, "the gallery entry resumes at Help");
            TargetClick();
            Step(OnboardingTour.Stage.HelpExpand, "real Help button opens the accordion");
            var topic = Tour().Target as ManualTopic ?? throw new InvalidDataException("accordion target missing");
            topic.IsExpanded = !topic.IsExpanded;
            Step(OnboardingTour.Stage.BackupPractice, "real accordion expand action leads to the backup teaching step");
            TargetClick();
            Step(OnboardingTour.Stage.Finish, "backups spotlight identifies the real entry without opening an archive");
            CoachNext();
            require(!center.TourActive && !WelcomeWindow.ShouldShow(stepMarker) && PlanFingerprint() == storeBefore,
                "completion removes the spotlight and remembers dismissal without touching the plan store");

            var replay = center.PrepareSettings();
            replay.Opacity = 0;
            replay.ShowActivated = false;
            replay.Show();
            replay.BehaviorTab.IsChecked = true;
            Click(replay.ReplayTour);
            center.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Step(OnboardingTour.Stage.Start, "the actual Settings replay button restarts at step one");
            CoachNext();
            Click(Tour().Overlay!.SkipControl);
            Step(OnboardingTour.Stage.Month, "skip advances without acting on the missed control");
            var source = PresentationSource.FromVisual(center) ?? throw new InvalidDataException("No main HWND");
            var esc = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Escape)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            center.RaiseEvent(esc);
            require(esc.Handled && !center.TourActive && center.IsVisible && PlanFingerprint() == storeBefore,
                "Esc always exits the tour without closing the app or changing user plans");
            require(TourSpotlight.PlaceCard(new(510, 410), new Rect(10, 10, 78, 34), new(300, 170)).Left >= 8,
                "spotlight coach placement stays in DIP bounds near a corner");
        }
        finally
        {
            if (center.TourActive) Tour().Exit();
            center.CloseSettings();
            center.Width = originalWidth;
            center.Height = originalHeight;
            center.Opacity = originalOpacity;
            center.ShowActivated = wasActivated;
            if (!wasVisible) center.Hide();
        }
    }
}
