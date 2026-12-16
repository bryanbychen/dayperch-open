// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dayperch.Core;

namespace Dayperch.App;

// Uses real WPF resources, routed control events and a hidden HWND, with synthetic data only.
internal static class Verification
{
    private static string? _run;
    private static readonly List<string> Results = [];
    private static void Require(bool ok, string check)
    {
        if (!ok) throw new InvalidOperationException(check);
        Results.Add("PASS " + check);
    }

    public static void Run(App app, string folder)
    {
        var directory = Path.GetFullPath(folder);
        if (Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length != 0)
            throw new ArgumentException("Choose an empty verification folder.");
        Directory.CreateDirectory(directory);
        _run = directory;
        VerifyIsolatedProfile(directory);
        var cfg = app.Center;
        var card = app.Widget.Card;
        void Theme(ThemeChoice choice) => cfg.PersonalizationPage.ThemePicker.SelectedIndex = (int)choice;
        void Accent(ColorSet color) => cfg.PersonalizationPage.AccentPicker.SelectedIndex = (int)color;
        var storage = new LanguageStore(Path.Combine(directory, "locale"));
        Require(L.English && storage.Load() == "en" && cfg.LanguagePicker.SelectedIndex == 0,
            "new profiles and the verification session use English");
        storage.Save("zh-CN");
        Require(new LanguageStore(Path.Combine(directory, "locale")).Load() == "zh-CN", "Chinese selection persists");
        storage.Save("en");
        Require(storage.Load() == "en", "English selection persists after a change");
        foreach (var name in typeof(L).Assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith("Dayperch.Strings.")) continue;
            using var catalog = System.Text.Json.JsonDocument.Parse(typeof(L).Assembly.GetManifestResourceStream(name)!);
            var en = catalog.RootElement.GetProperty("en");
            var zh = catalog.RootElement.GetProperty("zh-CN");
            int keys = 0;
            foreach (var pair in en.EnumerateObject())
            {
                string english = pair.Value.GetString()!;
                string chinese = zh.GetProperty(pair.Name).GetString()!;
                if (string.IsNullOrWhiteSpace(english) || string.IsNullOrWhiteSpace(chinese) ||
                    System.Text.CompositeFormat.Parse(english).MinimumArgumentCount != System.Text.CompositeFormat.Parse(chinese).MinimumArgumentCount)
                    throw new InvalidDataException(pair.Name);
                keys++;
            }
            int translated = 0;
            foreach (var pair in zh.EnumerateObject()) translated++;
            Require(keys > 0 && keys == translated, $"{name} has {keys} matched language keys and compatible placeholders");
        }
        cfg.Editor.Initialize(Path.Combine(directory, "planner"));
        card.UseSamples(true);
        cfg.Preview.UseSamples(true);
        var dt = new DateTime(2026, 12, 14, 9, 45, 0);
        card.SetClock(dt);
        cfg.Preview.SetClock(dt);
        card.SelectDay(dt.Date);
        cfg.Preview.SelectDay(dt.Date);
        var handle = new WindowInteropHelper(app.Widget).EnsureHandle();
        Require(handle != IntPtr.Zero, "hidden native widget handle created");
        var host = app.Widget.Host;
        foreach (var mode in new[] { Placement.Desktop, Placement.Normal, Placement.Topmost, Placement.Desktop })
        {
            foreach (bool pass in new[] { false, true, false })
            {
                host.Apply(mode, pass);
                Require(host.LastError == null && host.Mode == mode && host.IsClickThrough == pass,
                    $"style roundtrip {mode}, pass={pass} {host.LastError}");
            }
        }
        Theme(ThemeChoice.Light);
        cfg.ShowAppearance();
        Save(cfg.Scene, 1094, 732, "dayperch-light.png");
        Save(card, 376, 488, "card.png");
        Require(card.Rows.Children.Count == 3, "sample day");
        ((Button)card.Rows.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Save(card, 376, 488, "detail.png");
        ((Button)card.WeekStrip.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(card.Selected == dt.Date.AddDays(1) && cfg.Preview.Selected == card.Selected, "date linked both ways");
        Theme(ThemeChoice.Dark);
        Save(cfg.Scene, 1094, 732, "dayperch-dark.png");
        for (int n = 0; n < cfg.PersonalizationPage.AccentPicker.Items.Count; n++)
        {
            Accent((ColorSet)n);
            foreach (var dark in new[] { true, false })
            {
                Theme(dark ? ThemeChoice.Dark : ThemeChoice.Light);
                Require(((SolidColorBrush)card.FindResource("Accent")).Color.ToString().EndsWith(
                    Themes.Resolve(dark ? ThemeChoice.Dark : ThemeChoice.Light, dark, (ColorSet)n).Accent[1..],
                    StringComparison.OrdinalIgnoreCase), $"palette {n}, dark={dark} applies to widget");
            }
        }
        Accent(ColorSet.Lagoon);
        Theme(ThemeChoice.Dark);
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < 1000; i++)
        {
            Theme(i % 3 == 0 ? ThemeChoice.Light : i % 3 == 1 ? ThemeChoice.Dark : ThemeChoice.System);
            var color = ((SolidColorBrush)card.FindResource("Text")).Color;
            if (i % 3 != 1 ? color.R != 25 : color.R != 240)
                throw new InvalidOperationException("Theme mismatch at " + i);
            if (i % 100 == 0) Arrange(cfg.Scene, 878, 615);
        }
        timer.Stop();
        Require(card.Selected == dt.Date.AddDays(1) && new WindowInteropHelper(app.Widget).Handle == handle,
            $"1000 synchronous theme selections preserve date and HWND ({timer.ElapsedMilliseconds} ms, not frame time)");
        cfg.DesignPage.Alpha.Value = 72;
        Require(Math.Abs(card.PanelBase.Opacity - .72) < .001 && card.Opacity == 1, "only the background fades");
        if (cfg.DesignPage.Cjk.Items.Count > 1) cfg.DesignPage.Cjk.SelectedIndex = 1;
        if (cfg.DesignPage.Latin.Items.Count > 1) cfg.DesignPage.Latin.SelectedIndex = 1;
        var family = (FontFamily)card.FindResource("ReadingFamily");
        Require(family.FamilyMaps.Any(map => map.Target.StartsWith((string)cfg.DesignPage.Cjk.SelectedItem, StringComparison.Ordinal)) &&
            family.FamilyMaps.Any(map => map.Target.StartsWith((string)cfg.DesignPage.Latin.SelectedItem, StringComparison.Ordinal)), "independent script maps");
        app.CancelDraft();
        Require(cfg.PersonalizationPage.ThemePicker.SelectedIndex == (int)ThemeChoice.System && cfg.DesignPage.Alpha.Value == 96 && Math.Abs(card.PanelBase.Opacity - .96) < .001, "cancel restores last confirmed appearance");
        card.Move(7);
        Require(card.Rows.Children.Count == 2 && cfg.Preview.Selected == card.Selected, "empty state");
        ((Button)card.Rows.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(card.Selected == dt.Date, "today action");
        Save(cfg.Scene, 780, 450, "small.png");
        LibraryChecks.Run(directory, Require);
        PreferenceChecks.Run(directory, Require);
        PlanChecks.Run(directory, Require);
        PlanStoreViewChecks.Run(directory, Require);
        TaskScheduleChecks.Run(directory, Require);
        CategoryAdminChecks.Run(directory, Require);
        ProgressChecks.Run(directory, Require);
        TaskTimerChecks.Run(directory, Require);
        AgendaOverviewChecks.Run(Require);
        DesktopWorkflowChecks.Run(directory, Require);
        GoogleOAuthChecks.Run(directory, Require);
        GoogleCalendarApiChecks.Run(directory, Require);
        GoogleSyncEngineChecks.Run(directory, Require);
        GoogleUiChecks.Run(directory, Require, (element, width, height, file) => Save(element, width, height, file));
        CandidateGoogleRecoveryChecks.Run(directory, Require);
        PlanningRules.Verify(Require);
        CandidateUpgradeChecks.Run(directory, Require);
        ReminderChecks.Run(directory, Require);
        SubscriptionChecks.Run(directory, Require);
        SubscribeChecks.Run(directory, Require);
        WelcomeChecks.Run(directory, Require);
        var tour = new WelcomeWindow(directory);
        for (int i = 0; i < 3; i++)
        {
            tour.ShowStep(i);
            Save(tour.Sheet, 464, 390, $"tour-{i}.png");
        }
        tour.LanguagePicker.SelectedIndex = 1;
        Require(!L.English && tour.Heading.Text == L.T("Intro.MoveTitle") && cfg.LanguagePicker.SelectedIndex == 1 &&
            cfg.TitleText.Text == L.T("Shell.Design") && cfg.PersonalizationPage.ThemePicker.Items[(int)ThemeChoice.Light].ToString() == L.T("Personalization.Light"), "tour switches the live app to Chinese and preserves its step");
        Save(tour.Sheet, 464, 390, "zh-tour.png");
        tour.LanguagePicker.SelectedIndex = 0;
        Require(L.English && cfg.TitleText.Text == L.T("Shell.Design"), "tour returns the app to English");
        tour.Close();
        var log = new LocalDiagnostics(directory);
        log.Record(Fault.Calendar, new IOException("synthetic-sensitive-event"));
        var logPath = Path.Combine(directory, "diagnostic.log");
        var logText = File.ReadAllText(logPath);
        Require(logText.Contains("Calendar IOException") && !logText.Contains("sensitive"), "diagnostics omit exceptions' sensitive content");
        using (File.Open(logPath, FileMode.Open, FileAccess.Read, FileShare.None))
            log.Feed(Guid.NewGuid(), FeedState.Invalid);
        Require(File.ReadAllText(logPath) == logText, "G11 blocked log cannot interrupt calendar updates");
        File.WriteAllBytes(logPath, new byte[128 * 1024]);
        log.Feed(Guid.NewGuid(), FeedState.Limited);
        string rotated = Path.Combine(directory, "diagnostic.previous.log");
        Require(File.Exists(rotated) && File.ReadAllText(logPath).Contains("Limited"), "G11 log rotates and keeps a typed response category");
        File.Delete(rotated);
        File.Delete(logPath);
        const string fixture = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Checks//ZH\r\n" +
            "BEGIN:VEVENT\r\nUID:run@example.invalid\r\nDTSTAMP:20261201T000000Z\r\n" +
            "DTSTART:20261214T093000\r\nDTEND:20261214T103000\r\nSUMMARY:Morning run\r\n" +
            "LOCATION:Lakeside trail\r\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR;COUNT=9\r\nEND:VEVENT\r\n" +
            "BEGIN:VEVENT\r\nUID:tea@example.invalid\r\nDTSTAMP:20261201T000000Z\r\n" +
            "DTSTART:20261214T151500\r\nDTEND:20261214T163000\r\nSUMMARY:Coffee workshop\r\n" +
            "LOCATION:Corner Cafe\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var loaded = new LoadedSource(new CalendarSource(Guid.NewGuid(), "December plans", null, fixture), LocalCalendar.Parse(fixture, dt));
        Theme(ThemeChoice.Light);
        var preview = new ImportPreview(loaded, dt);
        Require(!preview.FollowFile && preview.Samples.Children.Count == 3, "import preview defaults to copy and shows three occurrences");
        Save(preview.Sheet, 462, 348, "import-preview.png");
        preview.Close();
        cfg.DisplaySources([loaded], dt.Date);
        Require(card.Rows.Children.Count == 2 && cfg.Preview.Rows.Children.Count == 2 && cfg.SourceTools.Children.Count == 1 &&
            (string)((Button)card.Rows.Children[0]).ToolTip == "Morning run", "imported events replace demo data on both surfaces");
        cfg.ShowCalendar();
        Save(cfg.Scene, 1094, 732, "local-import.png");
        Require(cfg.ImportedRows.Children.Count == 3, "selected day includes both imported entries");
        var filter = (CheckBox)((DockPanel)cfg.SourceTools.Children[0]).Children[2];
        filter.IsChecked = false;
        filter.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Require(cfg.ImportedRows.Children.Count == 0 && cfg.Preview.Rows.Children.Count == 1, "hiding one calendar also hides its markers and agenda");
        cfg.LanguagePicker.SelectedIndex = 1;
        Require(cfg.ImportedRows.Children.Count == 0 && cfg.Preview.Rows.Children.Count == 1,
            "language switch leaves hidden calendars hidden");
        cfg.LanguagePicker.SelectedIndex = 0;
        filter = (CheckBox)((DockPanel)cfg.SourceTools.Children[0]).Children[2];
        filter.IsChecked = true;
        filter.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Require(cfg.ImportedRows.Children.Count == 3 && cfg.Preview.Rows.Children.Count == 2, "source reappears without reimport");
        var filters = new SourceFilters(directory);
        Require(filters.Set(loaded.Source.Id, false) && !new SourceFilters(directory).Visible(loaded.Source.Id) &&
            filters.Set(loaded.Source.Id, true) && filters.Visible(loaded.Source.Id), "visibility survives filter recreation");
        card.ChooseMonth.IsChecked = true;
        Require(cfg.Preview.ChooseMonth.IsChecked == true && card.ChooseWeek.IsChecked == false, "view selection mirrors the widget");
        bool Marked(int index) => ((Grid)((Button)card.MonthCells.Children[index]).Content).Children.Count == 2;
        Require(Marked(14) && !Marked(15) && Marked(16), "marked scheduled dates include the selected date and skip free days");
        Require(card.IsMonth && cfg.Preview.IsMonth && card.MonthCells.Children.Count == 35 &&
            (DateTime)((Button)card.MonthCells.Children[0]).Tag == new DateTime(2026, 11, 30),
            "Monday-first month grid is linked and includes adjacent dates");
        Save(cfg.Scene, 1094, 732, "month.png");
        Save(card, 376, 488, "month-card.png");
        Save(card, 340, 420, "month-narrow.png");
        cfg.LanguagePicker.SelectedIndex = 1;
        Save(card, 376, 488, "zh-month-card.png");
        cfg.LanguagePicker.SelectedIndex = 0;
        using (var client = new FeedClient())
        {
            var dialog = new SubscriptionDialog(client, null);
            dialog.DisplayName.Text = "Design team";
            dialog.Link.Password = "https://calendar.example.invalid/example";
            dialog.Swatches.ColorHex = "#3477DF";
            Save(dialog.Sheet, 492, 498, "subscribe.png");
            dialog.Close();
        }
        var remote = Subscription.Prepare(null, new Uri("https://calendar.example.invalid/team"), "Design team",
            new FeedResult(FeedState.Updated, fixture), new DateTimeOffset(dt));
        var onlinePreview = new ImportPreview(remote, dt);
        Require(onlinePreview.Track.Visibility == Visibility.Collapsed && (string)onlinePreview.Confirm.Content == L.T("Sync.Subscribe"),
            "subscription preview hides file tracking");
        Save(onlinePreview.Sheet, 462, 348, "subscribe-preview.png");
        onlinePreview.Close();
        cfg.VerifyFeedWorkflow(directory, loaded, dt.Date, Require, () => {
            Require(cfg.ImportedRows.Children.Count == 3 && card.Rows.Children.Count == 2,
                "merged invitations are counted once on the desktop and in the day list");
            Save(cfg.Scene, 1094, 732, "subscriptions.png");
            cfg.LanguagePicker.SelectedIndex = 1;
            Save(cfg.Scene, 1094, 732, "zh-subscriptions.png");
            cfg.LanguagePicker.SelectedIndex = 0;
        });
        cfg.VerifySubscriptionIntervals(directory, loaded, dt.Date, Require);
        ((Button)cfg.Preview.MonthCells.Children[16]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(card.Selected == dt.Date.AddDays(2) && card.Rows.Children.Count == 1, "month click selects imported day and updates the desktop");
        cfg.Preview.SelectDay(new DateTime(2028, 1, 31));
        Require(card.MonthCells.Children.Count == 42, "a six-week month preserves the last row");
        card.Page(1);
        Require(cfg.Preview.Selected == new DateTime(2028, 2, 29), "month paging clamps to leap day");
        card.SelectDay(dt.Date);
        Theme(ThemeChoice.Dark);
        Save(cfg.Scene, 1094, 732, "month-dark.png");
        Save(cfg.Scene, 780, 450, "month-small.png");
        cfg.Preview.ChooseWeek.IsChecked = true;
        Require(card.ChooseWeek.IsChecked == true && cfg.Preview.ChooseMonth.IsChecked == false, "preview returns both segments to week");
        Require(!card.IsMonth && card.Selected == dt.Date, "week layout restores selected day");
        card.Move(1);
        ((Button)card.Rows.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(card.Selected == dt.Date.AddDays(2) && cfg.Preview.Selected == card.Selected &&
            card.Rows.Children.Count == 1, "next scheduled day action navigates to the next occurrence");
        Theme(ThemeChoice.Light);
        Theme(ThemeChoice.Dark);
        Require(card.Rows.Children.Count == 1 && card.Selected == dt.Date.AddDays(2), "theme change preserves imported schedule");
        cfg.DisplaySources([], focus: dt);
        Require(card.Rows.Children.Count == 3 && cfg.SourceTools.Visibility == Visibility.Collapsed,
            "removing last calendar restores clearly labelled samples");
        card.UseSamples(false);
        cfg.Preview.UseSamples(false);
        cfg.DisplaySources([loaded], dt.Date);
        void AddPlan(string title, string when, bool task)
        {
            (task ? cfg.Editor.AsTask : cfg.Editor.AsEvent).IsChecked = true;
            cfg.Editor.PlanTitle.Text = title;
            cfg.Editor.PlanTime.Text = when;
            cfg.Editor.SavePlan.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        AddPlan("Photo walk", "17:30", false);
        AddPlan("Mail postcards", "18:30", true);
        AddPlan("Sort travel photos", "", true);
        Require(cfg.Editor.Entries.Items.Count == 3 && card.Rows.Children.Count == 6, "planner and imported agenda share the selected desktop day");
        var taskRow = (Button)card.Rows.Children[4];
        taskRow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var completed = (Button)card.Rows.Children[5];
        Require((string)completed.Content == L.T("Plans.Completed", 1), "completed tasks collapse by default on desktop");
        completed.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require((string)((Button)card.Rows.Children[5]).ToolTip == L.T("Card.UndoTask"), "desktop task check publishes back into the planner");
        Accent(ColorSet.Iris);
        Theme(ThemeChoice.Light);
        cfg.DesignPage.CardH.Value = 590;
        Save(cfg.Scene, 1094, 732, "planner.png");
        cfg.ShowAppearance();
        Accent(ColorSet.Azure);
        cfg.DesignPage.CardW.Value = 386;
        cfg.DesignPage.Roundness.Value = 0;
        cfg.DesignPage.TypeSize.Value = 16;
        cfg.DesignPage.Leading.Value = 6;
        cfg.DesignPage.Alpha.Value = 88;
        Save(cfg.Scene, 1094, 732, "studio.png");
        cfg.Editor.PlanTitle.Text = "试写草稿 · Draft";
        cfg.Editor.PlanTime.Text = "13:40";
        cfg.LanguagePicker.SelectedIndex = 1;
        Require(!L.English && cfg.TitleText.Text == L.T("Shell.Design") && cfg.Editor.PlanTitle.Text == "试写草稿 · Draft" &&
            cfg.Editor.PlanTime.Text == "13:40" && cfg.DesignPage.CardW.Value == 386 && cfg.DesignPage.Alpha.Value == 88 &&
            cfg.Draft.Colors == ColorSet.Azure && (string)((Button)card.Rows.Children[0]).ToolTip == "Morning run",
            "Chinese UI preserves user content, unsaved plan, appearance draft and colors");
        Save(cfg.Scene, 1094, 732, "zh-studio.png");
        cfg.Editor.PlanTitle.Clear();
        cfg.Editor.PlanTime.Clear();
        cfg.DocsTab.IsChecked = true;
        HelpAccordionChecks.Run(cfg, Require);
        bool CandidateZoomHelp() => cfg.ManualPage.Children.OfType<Expander>().Select(x => x.Content)
            .OfType<StackPanel>().SelectMany(x => x.Children.OfType<TextBlock>())
            .Any(x => x.Text.Contains("68", StringComparison.Ordinal) && x.Text.Contains("Ctrl", StringComparison.Ordinal));
        Require(CandidateZoomHelp(), "candidate Chinese Help displays the embedded 68-DIP and remembered Ctrl+wheel instructions");
        Require(cfg.ManualPage.Children.OfType<ManualTopic>().First().Header.ToString()!.Contains("日程"), "Chinese help is embedded");
        cfg.LanguagePicker.SelectedIndex = 0;
        Require(cfg.ManualPage.Children.OfType<ManualTopic>().First().Header.ToString()!.Contains("Plan your day"), "English help refreshes in place");
        Require(CandidateZoomHelp(), "candidate English Help refreshes with the same embedded time-grid and zoom instructions");
        cfg.ShowAppearance();
        Require(card.PanelBase.CornerRadius.TopLeft == 0 && card.Frame.CornerRadius.TopLeft == 0 &&
            app.Widget.Width == 386 && app.Widget.Height == 590 && cfg.Preview.Height == 590, "sharp corners and desktop dimensions match preview");
        var eventText = (StackPanel)((Grid)((Button)card.Rows.Children[0]).Content).Children[1];
        Require(((TextBlock)eventText.Children[0]).FontSize == 16 && ((TextBlock)eventText.Children[1]).Margin.Top == 6,
            "font size and spacing reach active event labels");
        var settings = cfg.PrepareSettings();
        Save(settings.Sheet, 1034, 646, "calendars.png");
        settings.AgendaTab.IsChecked = true;
        Save(settings.Sheet, 1034, 646, "agenda.png");
        settings.AppearanceTab.IsChecked = true;
        Save(settings.Sheet, 1034, 646, "appearance.png");
        settings.LayoutTab.IsChecked = true;
        Save(settings.Sheet, 1034, 646, "layout.png");
        settings.BehaviorTab.IsChecked = true;
        Require(settings.Draft.RefreshMinutes == 10 && settings.LeadPicker.SelectedIndex == 0, "default ICS refresh every 10 minutes and opt-in reminders");
        settings.IntervalPicker.SelectedIndex = SubscriptionRefresh.IndexOf(SubscriptionRefresh.Never);
        settings.LeadPicker.SelectedIndex = 3;
        cfg.LanguagePicker.SelectedIndex = 1;
        Require(settings.Draft.RefreshMinutes == SubscriptionRefresh.Never && settings.LeadPicker.SelectedIndex == 3 &&
            (string)settings.LeadPicker.SelectedItem == L.T("Sync.Before", 10), "language changes preserve draft schedule choices");
        cfg.LanguagePicker.SelectedIndex = 0;
        foreach (var first in Enum.GetValues<DayOfWeek>())
        {
            settings.WeekOrigin.SelectedIndex = (int)first;
            var anchor = new DateTime(2026, 12, 27).AddDays((int)first);
            for (int offset = 0; offset < 7; offset++)
            {
                card.SelectDay(anchor.AddDays(offset));
                var firstCell = (Button)card.WeekStrip.Children[0];
                Require(((string)firstCell.ToolTip).StartsWith(anchor.ToString("D", L.Culture), StringComparison.Ordinal), $"week starts on {first} for offset {offset} across New Year");
            }
        }
        card.SelectDay(dt.Date);
        settings.WeekOrigin.SelectedIndex = (int)DayOfWeek.Saturday;
        cfg.Preview.SetMonth(true);
        Require(((DateTime)((Button)card.MonthCells.Children[0]).Tag).DayOfWeek == DayOfWeek.Saturday &&
            ((TextBlock)card.MonthHead.Children[0]).Text == (L.English ? "Sat" : "六"), "Saturday start aligns dates and weekday headers");
        settings.Locked.IsChecked = true;
        settings.Locked.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Require(settings.Pass.IsEnabled && string.IsNullOrEmpty(cfg.Hint.Text), "no permanent hints after locking");
        settings.Designer.Alpha.Value = 73;
        Save(settings.Sheet, 1034, 646, "options.png");
        settings.Close();
        Require(cfg.Draft.FirstDay == DayOfWeek.Monday && cfg.Draft.Opacity == .88 && !cfg.Draft.Locked &&
            app.Widget.Width == 386 && app.Widget.Height == 590, "closing Settings restores the existing draft");
        cfg.ShowAppearance();
        cfg.DesignPage.Compact.IsChecked = true;
        cfg.DesignPage.Compact.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Accent(ColorSet.Iris);
        Save(cfg.Scene, 1094, 732, "compact.png");
        for (int k = 0; k < 40; k++)
            cfg.LanguagePicker.SelectedIndex = k % 2 == 0 ? 1 : 0;
        Require(L.English && cfg.Draft.FirstDay == DayOfWeek.Monday && cfg.DesignPage.Compact.IsChecked == true && card.Selected == dt.Date &&
            app.Resources.MergedDictionaries.Count == 2 && new WindowInteropHelper(app.Widget).Handle == handle,
            "40 language changes keep the active date, week start, compact layout, resource count and HWND stable");
        Require(card.Viewport.Visibility == Visibility.Collapsed && cfg.Preview.ActualHeight is > 200 and < 420 &&
            !cfg.DesignPage.CardH.IsEnabled && app.Widget.SizeToContent == SizeToContent.Height,
            $"compact month hides agenda and fits automatically ({cfg.Preview.ActualHeight}/{cfg.Preview.Height} desired={cfg.Preview.DesiredSize.Height} host={app.Widget.SizeToContent})");
        cfg.DocsTab.IsChecked = true;
        HelpAccordionChecks.Run(cfg, Require);
        Save(cfg.Scene, 1094, 732, "docs.png");
        Require(cfg.ManualPage.Children.Count >= 10 && cfg.GuideButton.Visibility == Visibility.Visible, "local manual and replay control work offline");
        var expandedHelp = cfg.ManualPage.Children.OfType<ManualTopic>().First();
        expandedHelp.IsExpanded = true;
        Save(cfg.Scene, 1094, 732, "docs-expanded.png");
        expandedHelp.IsExpanded = false;
        cfg.ShowCalendar();
        app.CancelDraft();
        Require(card.Frame.CornerRadius.TopLeft == 2 && app.Widget.Width == 376 && app.Widget.Height == 488 &&
            card.Viewport.Visibility == Visibility.Visible && cfg.DesignPage.CardH.IsEnabled, "cancelling layout draft restores the complete widget");
        app.SetupTray(visible: false);
        Require(new WindowInteropHelper(cfg).EnsureHandle() != IntPtr.Zero, "settings HWND, icon and hidden tray constructed");
        app.Widget.Opacity = 0;
        app.Widget.Present(true);
        app.Widget.Present(false);
        Require(!app.Widget.IsVisible && new WindowInteropHelper(app.Widget).Handle == handle, "widget visibility changes preserve the existing window");
        app.Recover();
        Require(app.Widget.IsVisible && !host.IsClickThrough && host.LastError == null, "invisible widget show and recover");
        var guideFolder = Path.Combine(directory, "live-guide");
        foreach (bool hide in new[] { true, false })
        {
            var welcome = new WelcomeWindow(guideFolder) { ShowActivated = false, Opacity = 0 };
            welcome.Show();
            welcome.Dismiss.IsChecked = hide;
            welcome.Close();
            Require(WelcomeWindow.ShouldShow(guideFolder) == !hide, $"closing the actual welcome window updates opt-out to {hide}");
        }
        cfg.DesignPage.Compact.IsChecked = true;
        cfg.DesignPage.Compact.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        app.Widget.UpdateLayout();
        Require(app.Widget.ActualHeight is > 200 and < 420 && card.Viewport.Visibility == Visibility.Collapsed,
            $"desktop month resizes to fit automatically at {app.Widget.ActualHeight} DIP");
        card.SetMonth(false);
        app.Widget.UpdateLayout();
        Require(app.Widget.ActualHeight is > 100 and < 230, $"desktop week resizes to {app.Widget.ActualHeight} DIP");
        app.Widget.Hide();
        VerifyA4Handoff(app, directory, dt.Date);
        Verify041Workflows(directory, dt.Date);
        WindowChromeChecks.Run(cfg, Require);
        ModalUiChecks.Run(app, directory, Require);
        ChromeLayoutChecks.Run(cfg, Require);
        OnboardingChecks.Run(app, directory, Require, (element, width, height, file) => Save(element, width, height, file));
        CalendarViewsChecks.Run(app, directory, Require, (element, width, height, file) => Save(element, width, height, file));
        CalendarAdjustmentChecks.Run(directory, Require);
        CalendarSaveChecks.Run(cfg, directory, Require);
        TaskScheduleUiChecks.Run(directory, Require);
        TaskScheduleUiChecks.CheckWindow(cfg, directory, Require);
        PlanningUiChecks.Run(app, directory, Require);
        LocalClockSafetyChecks.Run(Require);
        BackupChecks.Run(cfg, directory, Require);
        LocalizationChecks.Run(app, directory, Require);
        TypographyChecks.Run(app, Require);
        PersonalizationChecks.Run(app, directory, Require, (element, width, height, file) => Save(element, width, height, file));
        LocalBackdropStoreChecks.Run(directory, Require);
        LocalBackdropUiChecks.Run(app, directory, Require, (element, width, height, file) => Save(element, width, height, file));
        CaptureWindowChrome(app, cfg);
        InterfacePolishChecks.Run(app, directory, Require, (element, width, height, file) => Save(element, width, height, file));
        WorkflowAuditChecks.Run(app, directory, Require);
        CalendarGlassChecks.Run(app, directory, Require, (element, width, height, file) => Save(element, width, height, file));
        ColorNotesUiChecks.Run(app, directory, Require, (element, width, height, file) => Save(element, width, height, file));
        ClockInputChecks.Run(app, directory, Require, (element, width, height, file) => Save(element, width, height, file));
        ProfileIsolationChecks.Run(cfg, directory, Require);
        File.WriteAllLines(Path.Combine(directory, "checks.txt"), Results);
    }

    private static void VerifyIsolatedProfile(string directory)
    {
        string folder = Path.Combine(directory, "profile-check");
        Directory.CreateDirectory(folder);
        Require(App.ProfileName(folder) == "Dayperch", "ordinary builds keep the existing storage profile");
        File.WriteAllText(Path.Combine(folder, "sandbox-profile.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.4.1-Test", "an isolated preview uses a different storage profile and single-instance name");
        File.WriteAllText(Path.Combine(folder, "chrome-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.4.1-Chrome-Test", "the window preview uses a profile separate from earlier test packages");
        File.WriteAllText(Path.Combine(folder, "google-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.5-Google-Test", "the Google preview never reuses the 0.4.1 preview or regular data profile");
        File.WriteAllText(Path.Combine(folder, "developer-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.5-Developer-Test", "the developer preview never reuses the earlier Google preview profile");
        File.WriteAllText(Path.Combine(folder, "spotlight-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.5-Spotlight-Test", "spotlight preview never reuses data from previous packages");
        File.WriteAllText(Path.Combine(folder, "views-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.5-Calendar-Views-Test", "calendar views preview keeps settings and events separate from previous versions");
        File.WriteAllText(Path.Combine(folder, "auth-status-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.5-Auth-Status-Test", "Google authorization status preview never reuses previous real account storage");
        File.WriteAllText(Path.Combine(folder, "label-diagnostics-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.5-Label-Diagnostics-Test", "label diagnostics build never reads or updates a prior authorized profile");
        File.WriteAllText(Path.Combine(folder, "verified-label-role-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.5-Verified-Label-Role-Test", "verified-label role preview uses a fresh profile, never the signed-in preview profile");
        File.WriteAllText(Path.Combine(folder, "interface-polish-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.5-Interface-Polish-Test", "the UI preview never claims the previously authorized Google profile");
        File.WriteAllText(Path.Combine(folder, "interface-contrast-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.5-Interface-Contrast-Test", "final contrast preview does not overwrite a previous preview profile");
        File.WriteAllText(Path.Combine(folder, "unified-time-zoom-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.5-Unified-Time-Zoom-Test", "the timeline zoom preview keeps its own isolated data profile");
        File.WriteAllText(Path.Combine(folder, "overnight-candidate.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.5-Validation-Candidate-Test", "the candidate has its own isolated profile, separate from any previously connected account");
        File.WriteAllText(Path.Combine(folder, "local-workflow-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.5.1-Local-Workflow-Test", "0.5.1 uses its own local-workflow profile");
        File.WriteAllText(Path.Combine(folder, "task-scheduling-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.6-Task-Scheduling-Test", "0.6 uses its own isolated task profile");
        File.WriteAllText(Path.Combine(folder, "sync-health-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.7-Sync-Health-Test", "0.7 does not inherit OAuth credentials from an earlier build");
        File.WriteAllText(Path.Combine(folder, "planning-privacy-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.8-Planning-Privacy-Test", "0.8 does not reuse any previous profile");
        File.WriteAllText(Path.Combine(folder, "reliability-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.8.1-Reliability-Test", "0.8.1 packages never reuse an earlier profile");
        File.WriteAllText(Path.Combine(folder, "reliability-workflow-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.8.1-Reliability-Workflow-Test", "the final 0.8.1 workflow package keeps isolated data");
        File.WriteAllText(Path.Combine(folder, "spotlight-locales-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.8.2-Spotlight-Locales-Test", "0.8.2 never reuses previous data, locale or Google OAuth");
        File.WriteAllText(Path.Combine(folder, "localized-tour-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.8.2-Localized-Tour-Test", "final localized tour package does not share data with internal test previews");
        File.WriteAllText(Path.Combine(folder, "exact-time-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.8.5-Exact-Time-Test", "the earlier .85 package keeps its isolated profile");
        File.WriteAllText(Path.Combine(folder, "google-dev-only-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.8.5-Google-Dev-Only-Test", "the Google developer-only package does not inherit any prior isolated profile");
        File.WriteAllText(Path.Combine(folder, "personalization-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.9-Personalization-Test", "0.9 Personalization starts in a separate profile from the ordinary and earlier Google previews");
        File.WriteAllText(Path.Combine(folder, "personalization-refinement-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.9.1-Personalization-Test", "0.9.1 artwork preview has its own isolation flag and profile");
        File.WriteAllText(Path.Combine(folder, "backdrop-contrast-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.9.1-Backdrop-Contrast-Test", "the follow-up contrast preview never inherits the earlier artwork profile");
        File.WriteAllText(Path.Combine(folder, "local-background-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.9.1-Local-Background-Test", "local photo preview has a separate profile and cannot inherit an earlier preview");
        File.WriteAllText(Path.Combine(folder, "continuous-background-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.9.1-Continuous-Background-Test", "continuous-background candidate has a new profile and never inherits the old photo, data or authorization");
        File.WriteAllText(Path.Combine(folder, "photo-gallery-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.9.1-Photo-Gallery-Test", "photo gallery preview does not modify the previous preview's files or auth");
        File.WriteAllText(Path.Combine(folder, "locales-tour-092-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.9.2-Languages-and-Tour-Test", "0.9.2 preview never reads the prior gallery, calendar or authorization");
        File.WriteAllText(Path.Combine(folder, "locales-tour-092-readability-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.9.2-Languages-and-Tour-Readable-Test", "0.9.2 readability package keeps its own trial profile");
        File.WriteAllText(Path.Combine(folder, "ics-refresh-092-preview.flag"), "");
        Require(App.ProfileName(folder) == "Dayperch-0.9.2-Subscription-Refresh-Test", "subscription refresh candidate keeps its own trial profile and never inherits real subscription data");
    }

    private static void VerifyA4Handoff(App app, string directory, DateTime day)
    {
        var cfg = app.Center;
        cfg.ShowCalendar();
        cfg.Preview.SelectDay(day);
        cfg.Editor.PlanTitle.Text = "Do not discard this draft";
        var initial = cfg.Draft;
        string storage = Path.Combine(directory, "settings-write");
        string file = Path.Combine(storage, "preferences.json");
        byte[] previous = File.ReadAllBytes(file);
        string developerFixture = Path.Combine(directory, "debug-control");
        var googleFolder = Path.Combine(developerFixture, "google-test-sync");
        var fakeGoogle = new GoogleDemoApi();
        var queue = new GoogleSyncEngine(googleFolder);
        var token = System.Threading.CancellationToken.None;
        queue.Load();
        queue.Bind(fakeGoogle.CreateTargetAsync(queue.PrepareTargetCreation(), token).GetAwaiter().GetResult());
        var wallStart = new DateTimeOffset(day.AddHours(12));
        string queuedId = queue.Add(new("Fictional originally synced event", wallStart, wallStart.AddHours(1)));
        queue.SyncAsync(fakeGoogle, token).GetAwaiter().GetResult();
        queue.Edit(queuedId, new("Fictional unsent edit", wallStart, wallStart.AddHours(1)));
        queue.Add(new("Fictional unsent draft", wallStart.AddHours(1), wallStart.AddHours(2)));
        string outbox = Path.Combine(googleFolder, "google-test.dpapi");
        byte[] savedQueue = File.ReadAllBytes(outbox);
        string sentinel = Path.Combine(googleFolder, "google-auth.dpapi");
        File.WriteAllText(sentinel, "fixture only, not an OAuth record");
        using (var locked = new FileStream(sentinel, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            cfg.InitializeGooglePreview(developerFixture);
            cfg.GooglePreviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        cfg.ShowGoogleDemo();
        Require(cfg.GooglePreviewButton.Visibility == Visibility.Collapsed && !cfg.GooglePreviewButton.IsEnabled &&
            !Application.Current.Windows.OfType<GoogleSyncWindow>().Any() &&
            !Directory.Exists(Path.Combine(googleFolder, "demo")),
            "the actual home page collapses its Google entry and rejects forced clicks on cold load, even with a bound test calendar");
        var cached = cfg.ReminderSnapshot().Sources.Single(source => source.Source.Name == L.T("Google.OverlayCached"));
        Require(cached.Source.Path == null && cached.Source.Feed == null &&
            cached.Calendar.ForDay(day).Select(x => x.Title).SequenceEqual(["Fictional originally synced event"]),
            "developer mode off shows only confirmed Google events in the read-only cache, not unsent edits or statuses");
        var settings = cfg.PrepareSettings();
        Require(ReferenceEquals(settings, cfg.PrepareSettings()), "settings reuses one window until it is closed");
        foreach (var tab in new[] { settings.CalendarsTab, settings.CategoriesTab, settings.AgendaTab,
            settings.AppearanceTab, settings.LayoutTab, settings.BehaviorTab, settings.AboutTab })
        {
            tab.IsChecked = true;
            Require(Equals(settings.Heading.Text, tab.Content) && tab.Focusable,
                $"settings page {tab.Name} is keyboard-focusable and has a matching heading");
        }
        settings.BehaviorTab.IsChecked = true;
        Require(AutomationProperties.GetName(settings.LeadPicker) == L.T("Sync.Lead"),
            "the reminder interval picker has a readable name");
        Require(settings.DeveloperMode.IsChecked == false && AutomationProperties.GetName(settings.DeveloperMode) == L.T("Settings.DeveloperMode"),
            "developer mode defaults to off and the Settings toggle has an accessible name");
        settings.DeveloperMode.IsChecked = true;
        Require(settings.Draft.DeveloperModeEnabled && !app.Saved.DeveloperModeEnabled,
            "checking developer mode in a draft does not enable it before Save settings");
        settings.AgendaTab.IsChecked = true;
        Require(AutomationProperties.GetName(settings.DurationPicker) == L.T("Settings.Duration"),
            "the default-duration picker has a readable name");
        Save(settings.Sheet, 680, 430, "settings-compact.png");
        Require(settings.CancelSettings.ActualWidth > 0 && settings.SaveSettings.ActualWidth > 0 &&
            settings.Pane.ActualHeight > 0 && settings.PreviewColumn.ActualWidth == 0,
            "compact settings keeps its save and cancel buttons and scrollable form");
        settings.DurationPicker.SelectedIndex = 3;
        settings.ShowActivated = false;
        settings.Opacity = 0;
        settings.Show();
        var source = PresentationSource.FromVisual(settings) ?? throw new InvalidOperationException("No settings window source.");
        var escape = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        settings.RaiseEvent(escape);
        Require(escape.Handled && !settings.IsVisible && cfg.Draft == initial &&
            cfg.Preview.Selected == day && cfg.Editor.PlanTitle.Text == "Do not discard this draft" &&
            File.ReadAllBytes(file).SequenceEqual(previous),
            "Escape closes Settings, preserves the date and plan draft, and does not write preferences");

        var reopened = cfg.PrepareSettings();
        reopened.AgendaTab.IsChecked = true;
        reopened.DurationPicker.SelectedIndex = 3;
        reopened.ShowDone.IsChecked = true;
        var expected = reopened.Draft;
        reopened.SaveSettings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(expected.DefaultDuration == 45 && expected.ShowCompleted &&
            app.Saved == expected && new Preferences(storage).Load() == (expected, app.Widget.Card.IsMonth) &&
            cfg.Editor.PlanTitle.Text == "Do not discard this draft",
            "Save settings persists advanced options in a fresh storage reader and preserves the plan draft");

        var developer = cfg.PrepareSettings();
        developer.BehaviorTab.IsChecked = true;
        Require(!app.Saved.DeveloperModeEnabled && developer.DeveloperMode.IsChecked == false,
            "discarding settings also discards the draft developer opt-in");
        developer.DeveloperMode.IsChecked = true;
        developer.SaveSettings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(app.Saved.DeveloperModeEnabled && new Preferences(storage).Load().Options.DeveloperModeEnabled &&
            cfg.Editor.PlanTitle.Text == "Do not discard this draft",
            "saving developer mode opts in immediately, persists it, and preserves a normal plan draft");
        Require(cfg.GooglePreviewButton.Visibility == Visibility.Visible && cfg.GooglePreviewButton.IsEnabled &&
            cfg.ReminderSnapshot().Sources.Single(source => source.Source.Name == L.T("Google.Overlay"))
                .Calendar.ForDay(day).Any(x => x.Title.Contains("Fictional unsent edit", StringComparison.Ordinal)) &&
            File.ReadAllBytes(outbox).SequenceEqual(savedQueue),
            "enabling developer mode exposes the real home button and pending items without automatically syncing or changing the outbox");
        bool opened = false;
        _ = cfg.Dispatcher.BeginInvoke(new Action(() =>
        {
            var google = Application.Current.Windows.OfType<GoogleSyncWindow>().SingleOrDefault();
            if (google == null) return;
            opened = google.Owner == cfg && google.ChromeRoot.Visibility == Visibility.Visible && google.Events.Items.Count >= 2;
            google.Close();
        }), System.Windows.Threading.DispatcherPriority.Background);
        cfg.GooglePreviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(opened, "the normal home-page click opens the live experimental panel only after enabling developer mode");
        var turnOff = cfg.PrepareSettings();
        turnOff.BehaviorTab.IsChecked = true;
        Require(turnOff.DeveloperMode.IsChecked == true, "reopening Settings shows the saved developer opt-in");
        turnOff.DeveloperMode.IsChecked = false;
        turnOff.SaveSettings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        cfg.GooglePreviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        cfg.ShowGoogleDemo();
        Require(!app.Saved.DeveloperModeEnabled && new Preferences(storage).Load() == (expected, app.Widget.Card.IsMonth) &&
            cfg.GooglePreviewButton.Visibility == Visibility.Collapsed && !cfg.GooglePreviewButton.IsEnabled &&
            !Application.Current.Windows.OfType<GoogleSyncWindow>().Any() && !Directory.Exists(Path.Combine(googleFolder, "demo")) &&
            File.ReadAllText(sentinel) == "fixture only, not an OAuth record" && File.ReadAllBytes(outbox).SequenceEqual(savedQueue),
            "turning developer mode back off collapses the home entry in the same session and preserves authorization and outbox bytes");
        cfg.InitializeGooglePreview(developerFixture);
        Require(cfg.GooglePreviewButton.Visibility == Visibility.Collapsed &&
            cfg.ReminderSnapshot().Sources.Any(source => source.Source.Name == L.T("Google.OverlayCached")),
            "reloading the profile with a saved off preference and an existing binding keeps cached events but no Google entry");
        cfg.CalendarViewsTab.IsChecked = true;
        cfg.CalendarViews.Switch(CalendarViewMode.Day, day, persist: false);
        Arrange(cfg.CalendarViews, 1010, 630);
        static IEnumerable<DependencyObject> ChildVisuals(DependencyObject root)
        {
            yield return root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in ChildVisuals(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
        var eventButton = ChildVisuals(cfg.CalendarViews.TimeGrid).OfType<Button>().Single(button =>
            AutomationProperties.GetName(button).Contains("Fictional originally synced event", StringComparison.Ordinal));
        bool detailsReadOnly = false;
        _ = cfg.Dispatcher.BeginInvoke(new Action(() =>
        {
            var modal = Application.Current.Windows.OfType<Window>().SingleOrDefault(window => window.Title == L.T("CalView.Details"));
            if (modal == null) return;
            modal.UpdateLayout();
            var children = ChildVisuals(modal).ToArray();
            detailsReadOnly = children.OfType<TextBlock>().Any(block => block.Text == L.T("CalView.ReadOnly")) &&
                !children.OfType<Button>().Any(button => Equals(button.Content, L.T("Google.Open")));
            modal.Close();
        }), System.Windows.Threading.DispatcherPriority.Background);
        eventButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(detailsReadOnly, "clicking an actual cached Google event opens read-only details without a route back to the experimental panel");
        cfg.ShowCalendar();
        cfg.InitializeGooglePreview(Path.Combine(directory, "after-google-gate-fixture"));

        var card = new AgendaCard();
        card.SetPlans([new PlanEntry(Guid.NewGuid(), day, "Fixture event", TimeSpan.FromHours(8),
            false, false, day.AddHours(10))]);
        card.SetClock(day.AddHours(9));
        card.SelectDay(day);
        var row = (Button)card.Rows.Children[0];
        var textPanel = (StackPanel)((Grid)row.Content).Children[1];
        var progress = textPanel.Children.OfType<ProgressBar>().Single();
        Require(Math.Abs(progress.Value - .5) < .0001, "an 08:00–10:00 local event shows 50 percent progress at 09:00");
        card.SetClock(day.AddHours(10));
        row = (Button)card.Rows.Children[0];
        textPanel = (StackPanel)((Grid)row.Content).Children[1];
        Require(!textPanel.Children.OfType<ProgressBar>().Any(), "a completed time interval no longer displays active progress");
    }

    private static void Verify041Workflows(string directory, DateTime day)
    {
        string folder = Path.Combine(directory, "integrated-tasks");
        var map = new CategoryMap();
        Require(map.Manage(null, "Research", false, []), "create a named category in the integrated fixture");
        string key = map.Keys([]).Single(x => x.StartsWith("cat:", StringComparison.Ordinal));
        var editor = new PlanEditor();
        editor.Initialize(folder);
        editor.SelectDay(day);
        editor.ConfigureTasks(false, 0, map);
        Require(!editor.HasCaptureDraft, "an untouched quick-add editor can start on today");
        editor.AsTask.IsChecked = true;
        editor.PlanTitle.Text = "Read the case materials";
        editor.Category.Text = map.DisplayName(key);
        editor.PlannedMinutesInput.Text = "120";
        editor.LoggedMinutesInput.Text = "60";
        Require(editor.HasCaptureDraft, "quick capture can detect and protect a timed draft");
        editor.SavePlan.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var store = new PlanStore(folder);
        store.Load();
        var entry = store.Snapshot.Single();
        Require(entry.Category == key && entry.LoggedMinutes == 60 && Math.Abs(editor.DayProgressBar.Value - 50) < .0001,
            "saving a timed task keeps its category and actual minutes together");
        Require(map.Manage(key, "Planning", true, [key]), "archive and rename the category of a timed task");
        editor.ConfigureTasks(false, 0, new CategoryMap(map.Encode()));
        editor.Edit(entry);
        Require(editor.Category.Text == "Planning" && editor.PlannedMinutesInput.Text == "120" &&
            editor.LoggedMinutesInput.Text == "60", "opening the original timed task restores its edited category and minutes");
        Brush? surface = Application.Current.TryFindResource("Surface") as Brush;
        Save(editor.TaskProgressPanel, 435, 43, "041-daily-progress.png", surface);
        var overview = new AgendaWindow((today, days) => AgendaOverview.List([], [
            new PlanEntry(Guid.NewGuid(), today.AddDays(1), "Fixture discussion", TimeSpan.FromHours(10), false, false, today.AddDays(1).AddHours(11)),
            new PlanEntry(Guid.NewGuid(), today.AddDays(2), "Review the fictional schedule", null, true, false)
        ], new CategoryMap(), today, days));
        Save((FrameworkElement)overview.Content, 630, 480, "041-upcoming-agenda.png", surface);
        overview.Close();
    }

    private static void CaptureWindowChrome(App app, ControlCenter cfg)
    {
        var previous = cfg.Draft;
        app.Preview(previous with { Choice = ThemeChoice.Dark, Colors = ColorSet.Rust });
        cfg.ShowCalendar();
        Save(cfg.ChromeRoot, 1080, 742, "chrome-dark-rust.png");
        var settings = cfg.PrepareSettings();
        Save(settings.ChromeRoot, 1010, 690, "chrome-settings-dark-rust.png");
        settings.Close();
        app.Preview(previous with { Choice = ThemeChoice.Light, Colors = ColorSet.Azure });
        Save(cfg.ChromeRoot, 1080, 742, "chrome-light.png");
        app.Preview(previous);
    }

    private static void Arrange(FrameworkElement element, int width, int height)
    {
        // Captures are detached from a live PresentationSource. Invalidate child
        // layout too so converted text is not clipped to the previous language.
        static void Invalidate(DependencyObject visual)
        {
            int count = VisualTreeHelper.GetChildrenCount(visual);
            for (int i = 0; i < count; i++) Invalidate(VisualTreeHelper.GetChild(visual, i));
            if (visual is UIElement child)
            {
                child.InvalidateMeasure();
                child.InvalidateArrange();
            }
        }
        Invalidate(element);
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }

    private static void Save(FrameworkElement element, int width, int height, string file, Brush? background = null)
    {
        Arrange(element, width, height);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        if (background != null)
        {
            var backdrop = new DrawingVisual();
            using (var dc = backdrop.RenderOpen()) dc.DrawRectangle(background, null, new Rect(0, 0, width, height));
            bitmap.Render(backdrop);
        }
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Open(Path.Combine(_run!, file), FileMode.CreateNew);
        encoder.Save(stream);
    }

    public static void ReportFailure(string folder, Exception ex)
    {
        if (_run == null)
        {
            if (Directory.Exists(folder)) return;
            Directory.CreateDirectory(folder);
        }
        Results.Add(ex.ToString());
        File.WriteAllLines(Path.Combine(folder, "failure.txt"), Results);
    }
}
