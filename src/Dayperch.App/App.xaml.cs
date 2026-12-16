// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Dayperch.Core;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Dayperch.App;

internal sealed class WidgetWindow : Window
{
    public AgendaCard Card { get; } = new();
    public DesktopHost Host { get; private set; } = null!;
    public bool Locked { get; set; }
    public WidgetWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = ShowActivated = false;
        SetResourceReference(TitleProperty, "Shell.DesktopTitle");
        Width = 376;
        Height = Math.Min(488, SystemParameters.WorkArea.Height);
        Content = Card;
        SourceInitialized += (_, _) => Host = new DesktopHost(this);
        Card.RequestedDrag += () => { if (!Locked) Host.Drag(); };
    }

    internal void Present(bool visible)
    {
        if (visible == IsVisible) return;
        if (visible) Show();
        else Hide();
    }
}

public partial class App : Application
{
    private Mutex? _mutex;
    private Forms.NotifyIcon? _tray;
    private Forms.ContextMenuStrip? _menu;
    private System.Drawing.Font? _trayFont;
    private Forms.ToolStripMenuItem? _trayFeedback;
    private Forms.ToolStripMenuItem? _traySync, _trayQuickAdd, _trayShortcut;
    private DesktopState? _desktopStore;
    private DesktopState.Value _desktopOptions;
    private QuickAddShortcut? _shortcut;
    private System.Drawing.Icon? _icon;
    private DispatcherTimer? _timer, _feedTimer;
    private Appearance _look = null!;
    private Options _current = new();
    private bool _systemDark;
    private bool _interactive;
    private Preferences? _preferences;
    private string _folder = "";
    private LanguageStore? _languages;
    private ResourceDictionary? _strings;
    internal LocalDiagnostics? Diagnostics { get; private set; }
    internal Options Saved { get; private set; } = new();
    internal WidgetWindow Widget { get; private set; } = null!;
    internal ControlCenter Center { get; private set; } = null!;
    internal bool IsStopping { get; private set; }

    internal static string ProfileDirectory(string localAppData, string programDirectory) =>
        Path.Combine(localAppData, ProfileName(programDirectory));

    internal static string ProductDisplayVersion
    {
        get
        {
            var assembly = typeof(App).Assembly;
            string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? assembly.GetName().Version?.ToString(3) ?? "";
            return version.Split('+', 2)[0];
        }
    }

    internal static string ProfileName(string programDirectory) =>
        File.Exists(Path.Combine(programDirectory, "ics-refresh-092-preview.flag")) ? "Dayperch-0.9.2-Subscription-Refresh-Test" :
        File.Exists(Path.Combine(programDirectory, "locales-tour-092-readability-preview.flag")) ? "Dayperch-0.9.2-Languages-and-Tour-Readable-Test" :
        File.Exists(Path.Combine(programDirectory, "locales-tour-092-preview.flag")) ? "Dayperch-0.9.2-Languages-and-Tour-Test" :
        File.Exists(Path.Combine(programDirectory, "photo-gallery-preview.flag")) ? "Dayperch-0.9.1-Photo-Gallery-Test" :
        File.Exists(Path.Combine(programDirectory, "continuous-background-preview.flag")) ? "Dayperch-0.9.1-Continuous-Background-Test" :
        File.Exists(Path.Combine(programDirectory, "local-background-preview.flag")) ? "Dayperch-0.9.1-Local-Background-Test" :
        File.Exists(Path.Combine(programDirectory, "backdrop-contrast-preview.flag")) ? "Dayperch-0.9.1-Backdrop-Contrast-Test" :
        File.Exists(Path.Combine(programDirectory, "personalization-refinement-preview.flag")) ? "Dayperch-0.9.1-Personalization-Test" :
        File.Exists(Path.Combine(programDirectory, "personalization-preview.flag")) ? "Dayperch-0.9-Personalization-Test" :
        File.Exists(Path.Combine(programDirectory, "google-dev-only-preview.flag")) ? "Dayperch-0.8.5-Google-Dev-Only-Test" :
        File.Exists(Path.Combine(programDirectory, "exact-time-preview.flag")) ? "Dayperch-0.8.5-Exact-Time-Test" :
        File.Exists(Path.Combine(programDirectory, "visual-color-notes-preview.flag")) ? "Dayperch-0.8.5-Visual-Color-Notes-Test" :
        File.Exists(Path.Combine(programDirectory, "liquid-calendar-preview.flag")) ? "Dayperch-0.8.5-Liquid-Calendar-Test" :
        File.Exists(Path.Combine(programDirectory, "workflow-audit-preview.flag")) ? "Dayperch-0.8.5-Workflow-Audit-Test" :
        File.Exists(Path.Combine(programDirectory, "calendar-save-preview.flag")) ? "Dayperch-0.8.4-Calendar-Save-Test" :
        File.Exists(Path.Combine(programDirectory, "calendar-typography-preview.flag")) ? "Dayperch-0.8.4-Typography-Test" :
        File.Exists(Path.Combine(programDirectory, "window-polish-preview.flag")) ? "Dayperch-0.8.3-Window-Polish-Test" :
        File.Exists(Path.Combine(programDirectory, "localized-tour-preview.flag")) ? "Dayperch-0.8.2-Localized-Tour-Test" :
        File.Exists(Path.Combine(programDirectory, "spotlight-locales-preview.flag")) ? "Dayperch-0.8.2-Spotlight-Locales-Test" :
        File.Exists(Path.Combine(programDirectory, "reliability-workflow-preview.flag")) ? "Dayperch-0.8.1-Reliability-Workflow-Test" :
        File.Exists(Path.Combine(programDirectory, "isolated-reliability-preview.flag")) ? "Dayperch-0.8.1-Isolated-Reliability-Test" :
        File.Exists(Path.Combine(programDirectory, "reliability-preview.flag")) ? "Dayperch-0.8.1-Reliability-Test" :
        File.Exists(Path.Combine(programDirectory, "planning-privacy-preview.flag")) ? "Dayperch-0.8-Planning-Privacy-Test" :
        File.Exists(Path.Combine(programDirectory, "sync-health-preview.flag")) ? "Dayperch-0.7-Sync-Health-Test" :
        File.Exists(Path.Combine(programDirectory, "task-scheduling-preview.flag")) ? "Dayperch-0.6-Task-Scheduling-Test" :
        File.Exists(Path.Combine(programDirectory, "local-workflow-preview.flag")) ? "Dayperch-0.5.1-Local-Workflow-Test" :
        File.Exists(Path.Combine(programDirectory, "overnight-candidate.flag")) ? "Dayperch-0.5-Validation-Candidate-Test" :
        File.Exists(Path.Combine(programDirectory, "unified-time-zoom-preview.flag")) ? "Dayperch-0.5-Unified-Time-Zoom-Test" :
        File.Exists(Path.Combine(programDirectory, "interface-contrast-preview.flag")) ? "Dayperch-0.5-Interface-Contrast-Test" :
        File.Exists(Path.Combine(programDirectory, "interface-polish-preview.flag")) ? "Dayperch-0.5-Interface-Polish-Test" :
        File.Exists(Path.Combine(programDirectory, "verified-label-role-preview.flag")) ? "Dayperch-0.5-Verified-Label-Role-Test" :
        File.Exists(Path.Combine(programDirectory, "label-diagnostics-preview.flag")) ? "Dayperch-0.5-Label-Diagnostics-Test" :
        File.Exists(Path.Combine(programDirectory, "auth-status-preview.flag")) ? "Dayperch-0.5-Auth-Status-Test" :
        File.Exists(Path.Combine(programDirectory, "views-preview.flag")) ? "Dayperch-0.5-Calendar-Views-Test" :
        File.Exists(Path.Combine(programDirectory, "spotlight-preview.flag")) ? "Dayperch-0.5-Spotlight-Test" :
        File.Exists(Path.Combine(programDirectory, "developer-preview.flag")) ? "Dayperch-0.5-Developer-Test" :
        File.Exists(Path.Combine(programDirectory, "google-preview.flag")) ? "Dayperch-0.5-Google-Test" :
        File.Exists(Path.Combine(programDirectory, "chrome-preview.flag")) ? "Dayperch-0.4.1-Chrome-Test" :
        File.Exists(Path.Combine(programDirectory, "sandbox-profile.flag")) ? "Dayperch-0.4.1-Test" : "Dayperch";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool requestedVerification = e.Args.Length > 0 && e.Args[0] == "--verify";
#if DAYPERCH_VERIFICATION
        bool verify = requestedVerification && e.Args.Length == 2;
#else
        // The synthetic verification runner is available only in an explicit internal build.
        bool verify = false;
#endif
        if (requestedVerification && !verify)
        {
            Shutdown(2);
            return;
        }
        bool month = false, preferenceFailure = false;
        try
        {
            if (!verify)
            {
                string profile = ProfileName(AppContext.BaseDirectory);
                _folder = ProfileDirectory(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppContext.BaseDirectory);
                InitializeBackdropFiles(_folder);
                _languages = new LanguageStore(_folder);
                L.Select(_languages.Load());
                _mutex = new Mutex(false, @"Local\" + profile, out var first);
                if (!first)
                {
                    MessageBox.Show(L.T("Shell.Already"), "Dayperch");
                    Shutdown();
                    return;
                }
                var folder = _folder;
                Diagnostics = new LocalDiagnostics(folder);
                AppDomain.CurrentDomain.UnhandledException += OnFatal;
                _preferences = new Preferences(folder);
                try { (Saved, month) = _preferences.Load(); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Diagnostics.Record(Fault.LoadPreferences, ex);
                    preferenceFailure = true;
                }
            }
            _look = new Appearance(Resources);
            _systemDark = !verify && Appearance.SystemDark();
            _current = Saved;
            _look.Set(Saved, _systemDark, PictureFor(Saved));
            ApplyStrings();
            Widget = new WidgetWindow();
            Center = new ControlCenter(this);
            MainWindow = Center;
            Widget.Card.RequestedSettings += () => { Open(); Center.ShowAppearance(); };
            Widget.Card.RequestedPlans += () => { Open(); Center.FocusEditor(); };
            Widget.Card.ToggleTask += Center.Editor.Toggle;
            Widget.Card.SelectedChanged += date => Center.Preview.SelectDay(date);
            Widget.Card.ViewChanged += Center.Preview.SetMonth;
            Center.Preview.ViewChanged += Widget.Card.SetMonth;
#if DAYPERCH_VERIFICATION
            if (verify)
            {
                _preferences = new Preferences(Path.Combine(e.Args[1], "settings-write"));
                _folder = Path.Combine(e.Args[1], "onboarding-welcome");
                Verification.Run(this, e.Args[1]);
                Stop();
                return;
            }
#endif
            _desktopStore = new DesktopState(_folder);
            _desktopOptions = _desktopStore.Read();
            SetupTray();
            _interactive = true;
            if (Saved.Visible)
            {
                Widget.Show();
            }
            else new WindowInteropHelper(Widget).EnsureHandle();
            if (_desktopOptions.X is int x && _desktopOptions.Y is int y) Widget.Host.RestorePosition(x, y);
            else if (Saved.Visible) Widget.Host.Recover();
            Widget.Host.PositionSaved += SaveWidgetPosition;
            if (_desktopOptions.QuickAdd) SetQuickShortcut(true, report: false);
            if (!Commit(Saved)) Recover();
            Widget.Card.SetMonth(month);
            _reminders = new ReminderEngine(_folder);
            Center.Editor.Initialize(_folder);
            Center.InitializeGooglePreview(_folder);
            Center.CalendarViews.Restore(_folder);
            bool welcome = WelcomeWindow.ShouldShow(_folder);
            if (welcome || !Saved.QuietStart || preferenceFailure) Open();
            if (preferenceFailure)
                Center.UpdateStatus(L.T("Shell.Fallback"));
            SystemEvents.UserPreferenceChanged += OnSystemChanged;
            SystemEvents.PowerModeChanged += OnWorkPowerMode;
            SystemEvents.SessionSwitch += OnWorkSessionSwitch;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += OnMinute;
            OnMinute(null, EventArgs.Empty);
            _timer.Start();
            ConfigureFeedTimer();
            _ = Center.RestoreCalendars(_folder);
            if (welcome) Dispatcher.InvokeAsync(ShowWelcome);
        }
        catch (Exception ex)
        {
            Diagnostics?.Record(Fault.Startup, ex);
#if DAYPERCH_VERIFICATION
            if (verify) Verification.ReportFailure(e.Args[1], ex);
            else
#endif
                MessageBox.Show(L.T("Shell.Startup") + "\n" + ex.GetType().Name, "Dayperch");
            Stop(1);
        }
    }

    private void OnFatal(object sender, UnhandledExceptionEventArgs e) =>
        Diagnostics?.Record(Fault.Fatal, e.ExceptionObject as Exception);

    private void ApplyStrings()
    {
        System.Globalization.CultureInfo.CurrentCulture = L.Culture;
        System.Globalization.CultureInfo.CurrentUICulture = L.Culture;
        var next = new ResourceDictionary
        {
            ["UiLanguage"] = System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag)
        };
        foreach (var (key, value) in L.CurrentResources())
            next.Add(key, value);
        var dictionaries = Resources.MergedDictionaries;
        if (_strings == null) dictionaries.Add(next);
        else dictionaries[dictionaries.IndexOf(_strings)] = next;
        _strings = next;
    }

    internal void SetLanguage(string code)
    {
        Dispatcher.VerifyAccess();
        if (code == L.Code) return;
        L.Select(code);
        ApplyStrings();
        _look.Set(_current, _systemDark, PictureFor(_current));
        Widget.Card.RefreshLanguage();
        Center.RefreshLanguage();
        if (_menu != null && _tray != null)
        {
            _menu.Items[0].Text = L.T("Shell.Today");
            _menu.Items[1].Text = L.T("Shell.TrayDesign");
            _menu.Items[2].Text = L.T("Shell.TrayRecover");
            _menu.Items[3].Text = L.T("Shell.TrayAbout");
            if (_trayFeedback != null) _trayFeedback.Text = L.T("Feedback.Open");
            _snooze!.Text = L.T("Sync.Snooze");
            _menu.Items[8].Text = L.T("Shell.Exit");
            if (_trayQuickAdd != null) _trayQuickAdd.Text = L.T("Desktop.QuickAdd");
            if (_trayShortcut != null) _trayShortcut.Text = L.T("Desktop.Shortcut");
            _menu.Items[5].Text = L.T("Shell.Settings");
            _traySync!.Text = L.T("Batch.Now");
            _tray.Text = L.T("Shell.TrayName");
            RefreshTrayFont();
            RefreshPlanningTray();
        }
        try { _languages?.Save(code); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Diagnostics?.Record(Fault.SavePreferences, ex);
            MessageBox.Show(L.T("Shell.SaveLanguage"), "Dayperch");
        }
    }

    internal void ShowWelcome()
    {
        if (IsStopping || !Center.IsVisible || _folder.Length == 0) return;
        Center.StartTour(() =>
        {
            try { WelcomeWindow.Remember(_folder, dismissed: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            { Diagnostics?.Record(Fault.SavePreferences, error); }
        });
    }

    private void OnMinute(object? sender, EventArgs args)
    {
        var now = DateTime.Now;
        Widget.Card.SetClock(now);
        PollReminders(now);
        if (Center.IsVisible) Center.Preview.SetClock(now);
        if (_timer != null) _timer.Interval = now.AddMinutes(1).AddSeconds(-now.Second).AddMilliseconds(-now.Millisecond) - now;
    }

    private void ConfigureFeedTimer()
    {
        if (!_interactive || Saved.RefreshMinutes == SubscriptionRefresh.Never)
        {
            _feedTimer?.Stop();
            return;
        }
        if (_feedTimer == null)
        {
            // Avoid a nearly two-minute first check with a 1-minute interval when a source
            // was last checked between minute boundaries. This callback tests due times only.
            _feedTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
            _feedTimer.Tick += (_, _) => Center.CheckSubscriptions(Center.FeedNow);
        }
        _feedTimer.Start();
    }

    private void OnSystemChanged(object sender, UserPreferenceChangedEventArgs args)
    {
        if (Dispatcher.HasShutdownStarted || IsStopping) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (IsStopping) return;
            _systemDark = Appearance.SystemDark();
            _look.Set(_current, _systemDark, PictureFor(_current));
            Center.RefreshPersonalizationArt(_current);
        });
    }

    private void RefreshTrayFont()
    {
        if (_menu == null) return;
        var next = new System.Drawing.Font(TypographyPolicy.PreferredFace(L.Code),
            (System.Drawing.SystemFonts.MenuFont?.SizeInPoints ?? 9f), System.Drawing.FontStyle.Regular);
        var previous = _trayFont;
        _menu.Font = next;
        _trayFont = next;
        previous?.Dispose();
    }

    internal void SetupTray(bool visible = true)
    {
        using var iconData = GetResourceStream(new Uri("Dayperch.ico", UriKind.Relative)).Stream;
        _icon = new System.Drawing.Icon(iconData, 32, 32);
        _menu = new Forms.ContextMenuStrip();
        RefreshTrayFont();
        _menu.Items.Add(L.T("Shell.Today"), null, (_, _) => { Open(); Center.Preview.SelectDay(DateTime.Today); Center.ShowCalendar(); });
        _menu.Items.Add(L.T("Shell.TrayDesign"), null, (_, _) => { Open(); Center.ShowAppearance(); });
        _menu.Items.Add(L.T("Shell.TrayRecover"), null, (_, _) => Recover());
        _menu.Items.Add(L.T("Shell.TrayAbout"), null, (_, _) => About());
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(L.T("Shell.Exit"), null, (_, _) => Stop());
        _tray = new Forms.NotifyIcon { Icon = _icon, Text = L.T("Shell.TrayName"), ContextMenuStrip = _menu, Visible = visible };
        AddPlanningTrayItems();
        _snooze = new Forms.ToolStripMenuItem(L.T("Sync.Snooze")) { Available = false };
        _snooze.Click += (_, _) => Snooze();
        _menu.Items.Insert(4, _snooze);
        var settings = new Forms.ToolStripMenuItem(L.T("Shell.Settings"), null, (_, _) => { Open(); Center.OpenSettings(); });
        _traySync = new Forms.ToolStripMenuItem(L.T("Batch.Now"), null, (_, _) => Center.SyncNow());
        _menu.Items.Insert(5, settings);
        _menu.Items.Insert(6, _traySync);
        _trayQuickAdd = new Forms.ToolStripMenuItem(L.T("Desktop.QuickAdd"), null, (_, _) => OpenQuickAdd());
        _trayShortcut = new Forms.ToolStripMenuItem(L.T("Desktop.Shortcut"), null,
            (_, _) => SetQuickShortcut(_shortcut == null, report: true));
        _menu.Items.Add(_trayQuickAdd);
        _menu.Items.Add(_trayShortcut);
        _trayFeedback = new Forms.ToolStripMenuItem(L.T("Feedback.Open"), null, (_, _) => { Open(); Center.OpenFeedback(); });
        _menu.Items.Add(_trayFeedback);
        _menu.Opening += (_, _) => _traySync.Enabled = Center.CanSyncNow;
        _tray.BalloonTipClicked += (_, _) => OpenReminder();
        _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) { Open(); Center.ShowCalendar(); } };
    }

    private void SaveWidgetPosition(int x, int y)
    {
        var options = _desktopOptions with { X = x, Y = y };
        if (_desktopStore?.Write(options) == true) _desktopOptions = options;
    }

    private void SetQuickShortcut(bool enabled, bool report)
    {
        if (_desktopStore == null || _trayShortcut == null) return;
        var source = HwndSource.FromHwnd(new WindowInteropHelper(Widget).Handle);
        var next = enabled && source != null ? QuickAddShortcut.TryRegister(source, OpenQuickAdd) : null;
        if (enabled && next == null)
        {
            if (report) _tray?.ShowBalloonTip(4000, L.T("Shell.Name"), L.T("Desktop.Collision"), Forms.ToolTipIcon.Info);
            return;
        }
        var options = _desktopOptions with { QuickAdd = enabled };
        if (report && !_desktopStore.Write(options))
        {
            next?.Dispose();
            _tray?.ShowBalloonTip(4000, L.T("Shell.Name"), L.T("Desktop.NotSaved"), Forms.ToolTipIcon.Info);
            return;
        }
        _desktopOptions = options;
        _shortcut?.Dispose();
        _shortcut = next;
        _trayShortcut.Checked = enabled;
    }

    private void OpenQuickAdd()
    {
        if (IsStopping || ComponentDispatcher.IsThreadModal) return;
        if (!Center.Editor.HasCaptureDraft) Center.Preview.SelectDay(DateTime.Today);
        if (!Center.IsVisible) Center.Show(); // Keep the selected day and unfinished inputs for an existing draft.
        if (Center.WindowState == WindowState.Minimized) Center.WindowState = WindowState.Normal;
        Center.Activate();
        Center.FocusEditor();
    }

    private void Open()
    {
        if (IsStopping) return;
        if (!Center.IsVisible)
        {
            Center.ResetTo(Saved);
            Center.Preview.SetClock(DateTime.Now);
            Center.Preview.SelectDay(Widget.Card.Selected);
            Center.Show();
        }
        if (Center.WindowState == WindowState.Minimized) Center.WindowState = WindowState.Normal;
        Center.Activate();
    }

    internal Palette UiPalette(Options options) => Themes.Resolve(options.Choice, _systemDark, options.Colors);

    internal void Preview(Options options)
    {
        _look.Set(options, _systemDark, PictureFor(options));
        Center.RefreshPersonalizationArt(options);
        bool updateTasks = options.ShowCompleted != _current.ShowCompleted || options.DefaultDuration != _current.DefaultDuration ||
            options.CategoryRules != _current.CategoryRules;
        _current = options;
        Center.Preview.Width = options.CardWidth;
        Center.Preview.Height = options.Compact ? double.NaN : options.CardHeight;
        Center.Preview.Configure(options, false);
        if (updateTasks) Center.Editor.ConfigureTasks(options.ShowCompleted, options.DefaultDuration, new CategoryMap(options.CategoryRules));
        Widget.Width = Math.Min(options.CardWidth, SystemParameters.WorkArea.Width);
        Widget.SizeToContent = options.Compact ? SizeToContent.Height : SizeToContent.Manual;
        Widget.Height = options.Compact ? double.NaN : Math.Min(options.CardHeight, SystemParameters.WorkArea.Height);
        Widget.Card.Configure(options, !options.Locked);
        if (_interactive) Widget.Present(options.Visible);
        Widget.Locked = options.Locked;
        if (Widget.Host is { } host && (host.Mode != options.Layer || host.IsClickThrough != options.PassThrough))
        {
            host.Apply(options.Layer, options.PassThrough);
            if (host.LastError != null) Center.UpdateStatus(L.T("Shell.HostError") + " · " + host.LastError);
        }
    }

    internal bool Commit(Options options)
    {
        Preview(options);
        if (Widget.Host is { } host)
        {
            host.Apply(options.Layer, options.PassThrough);
            if (host.LastError != null)
            {
                Diagnostics?.Record(Fault.Host);
                Center.UpdateStatus(L.T("Shell.NotApplied") + " · " + host.LastError);
                return false;
            }
        }
        Saved = options;
        return true;
    }

    internal bool ApplyPreferences(Options options, bool showSaveError = true, bool commitPhoto = false)
    {
        var previous = Saved;
        if (!Commit(options)) return false;
        var created = new List<string>();
        var gallery = BackdropGalleryPolicy.Ids(options.BackdropGallery);
        try
        {
            if (commitPhoto)
                foreach (var id in gallery)
                {
                    if (!Center.TryPreparedBackdrop(id, out var draft)) continue;
                    if (_backdropFiles == null) throw new IOException("The local backdrop store is unavailable.");
                    if (_backdropFiles.Install(draft!)) created.Add(id);
                }
            _preferences?.Save(options, Widget.Card.IsMonth);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Diagnostics?.Record(Fault.SavePreferences, ex);
            Saved = previous;
            foreach (var id in created) _backdropFiles?.Remove(id);
            if (showSaveError) MessageBox.Show(L.T("Shell.PreferenceError"), L.T("Shell.Name"));
            return false;
        }
        if (commitPhoto)
        {
            foreach (var id in BackdropGalleryPolicy.Ids(previous.BackdropGallery).Except(gallery, StringComparer.Ordinal))
            {
                _backdropFiles?.Remove(id);
                ForgetBackdrop(id);
            }
            Center.OnPhotoSaved(options.UserBackdropId);
        }
        if (previous.DeveloperModeEnabled != options.DeveloperModeEnabled) Center.RefreshGoogleDeveloperMode();
        if (previous.RefreshMinutes != options.RefreshMinutes)
        {
            ConfigureFeedTimer();
            Center.CheckSubscriptions(Center.FeedNow);
        }
        if (previous.ReminderMinutes != options.ReminderMinutes) PollReminders(DateTime.Now);
        return true;
    }

    internal void CancelDraft()
    {
        Center.DiscardBackdropDraft();
        Center.ResetTo(Saved);
        Preview(Saved);
    }

    internal void Recover()
    {
        var candidate = Saved with { Visible = true, Locked = false, PassThrough = false, Layer = Placement.Desktop };
        Center.CloseSettings();
        Center.ResetTo(candidate);
        Widget.Host.Recover();
        var error = Widget.Host.LastError;
        if (ApplyPreferences(candidate) && error != null) Center.UpdateStatus(L.T("Shell.Position") + " · " + error);
    }

    internal void About()
    {
        string details = L.T("Shell.About");
        int firstLine = details.IndexOf('\n');
        if (firstLine >= 0) details = L.T("Shell.Name") + " " + ProductDisplayVersion + details[firstLine..];
        var answer = MessageBox.Show(details,
            L.T("Shell.License"), MessageBoxButton.YesNo);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "LICENSE");
            var reader = new Window
            {
                Title = "Dayperch · Apache License 2.0", Width = 720, Height = 540,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Content = new System.Windows.Controls.TextBox
                {
                    IsReadOnly = true, Text = File.ReadAllText(path),
                    TextWrapping = TextWrapping.Wrap, Padding = new Thickness(18),
                    VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto
                }
            };
            reader.ShowDialog();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        { MessageBox.Show(L.T("Shell.ReadLicense")); }
    }

    private void OnWorkPowerMode(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode is PowerModes.Suspend or PowerModes.Resume)
            QueueTaskTimerPause();
    }

    private void OnWorkSessionSwitch(object sender, SessionSwitchEventArgs args)
    {
        if (args.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)
            QueueTaskTimerPause();
    }

    private void QueueTaskTimerPause()
    {
        if (Dispatcher.HasShutdownStarted || IsStopping) return;
        Dispatcher.InvokeAsync(() => Center?.Editor.PauseTaskTiming(false), DispatcherPriority.Send);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        Center?.Editor.PauseTaskTiming();
        base.OnSessionEnding(e);
    }

    internal void Stop(int exitCode = 0)
    {
        if (IsStopping) return;
        IsStopping = true;
        AppDomain.CurrentDomain.UnhandledException -= OnFatal;
        if (_interactive)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemChanged;
            SystemEvents.PowerModeChanged -= OnWorkPowerMode;
            SystemEvents.SessionSwitch -= OnWorkSessionSwitch;
        }
        Center?.Editor.PauseTaskTiming();
        _timer?.Stop();
        _feedTimer?.Stop();
        _shortcut?.Dispose();
        Center?.StopRequests();
        Center?.StopGooglePreview();
        Center?.CloseSettings();
        if (_tray != null) _tray.Visible = false;
        _tray?.Dispose();
        _icon?.Dispose();
        _menu?.Dispose();
        _trayFont?.Dispose();
        Widget?.Close();
        Center?.Close();
        _mutex?.Dispose();
        Shutdown(exitCode);
    }
}
