// SPDX-License-Identifier: Apache-2.0
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dayperch.Core;

namespace Dayperch.App;

internal partial class SettingsWindow : Window
{
    private readonly ControlCenter _center;
    private readonly App _app;
    private readonly Options _initial;
    private CategoryMap _categories;
    private bool _updating = true, _saved;
    private static readonly int[] Durations = [0, 15, 30, 45, 60, 90, 120];

    private static readonly int[] Leads = [-1, 0, 5, 10, 15, 30, 60];
    private void ScheduleLabels(int interval, int lead)
    {
        IntervalPicker.ItemsSource = Array.ConvertAll(System.Linq.Enumerable.ToArray(SubscriptionRefresh.Choices), n => n switch { 0 => L.T("FeedSchedule.Never"), 1440 => L.T("FeedSchedule.Daily"), _ => L.T("Sync.Every", n) });
        LeadPicker.ItemsSource = Array.ConvertAll(Leads, n => n == -1 ? L.T("Sync.Off") : n == 0 ? L.T("Sync.At") : L.T("Sync.Before", n));
        IntervalPicker.SelectedIndex = interval;
        LeadPicker.SelectedIndex = lead;
    }

    internal SettingsWindow(ControlCenter center, App app, Options options)
    {
        _center = center;
        _app = app;
        _initial = options;
        _categories = new(options.CategoryRules);
        InitializeComponent();
        BuildVersion.Text = App.ProductDisplayVersion;
        TitleBar.Attach(this, ChromeRoot);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Designer.ResetTo(options);
        Designer.DraftChanged += PreviewDraft;
        (options.Layer switch { Placement.Normal => Normal, Placement.Topmost => Above, _ => Desk }).IsChecked = true;
        Locked.IsChecked = Pass.IsEnabled = options.Locked;
        Pass.IsChecked = options.PassThrough;
        Quiet.IsChecked = options.QuietStart;
        DeveloperMode.IsChecked = options.DeveloperModeEnabled;
        Progress.IsChecked = options.ShowProgress;
        Locations.IsChecked = options.ShowLocations;
        ShowDone.IsChecked = options.ShowCompleted;
        LanguagePicker.ItemsSource = L.Languages;
        LanguagePicker.SelectedValuePath = nameof(L.LanguageOption.Code);
        CalendarsTab.IsChecked = true;
        RefreshLanguage();
        Sheet.SizeChanged += (_, _) => ShowPreview();
        RefreshSources();
        RenderSample(options);
        _updating = false;
    }

    internal Options Draft => Designer.Read(_initial) with
    {
        Layer = Above.IsChecked == true ? Placement.Topmost : Normal.IsChecked == true ? Placement.Normal : Placement.Desktop,
        Locked = Locked.IsChecked == true, PassThrough = Locked.IsChecked == true && Pass.IsChecked == true,
        ShowLocations = Locations.IsChecked == true, ShowProgress = Progress.IsChecked == true, QuietStart = Quiet.IsChecked == true,
        FirstDay = (DayOfWeek)Math.Max(0, WeekOrigin.SelectedIndex), ShowCompleted = ShowDone.IsChecked == true,
        DefaultDuration = Durations[Math.Max(0, DurationPicker.SelectedIndex)],
        RefreshMinutes = SubscriptionRefresh.At(IntervalPicker.SelectedIndex),
        ReminderMinutes = Leads[Math.Max(0, LeadPicker.SelectedIndex)], CategoryRules = _categories.Encode(), DeveloperModeEnabled = DeveloperMode.IsChecked == true
    };

    internal void RefreshLanguage()
    {
        bool initializing = _updating;
        var snapshot = initializing ? _initial : Draft;
        _updating = true;
        try
        {
            LanguagePicker.SelectedValue = L.Code;
            Language = System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag);
            WeekOrigin.ItemsSource = L.Culture.DateTimeFormat.DayNames;
            WeekOrigin.SelectedIndex = (int)snapshot.FirstDay;
            DurationPicker.ItemsSource = Array.ConvertAll(Durations, n => n == 0 ? L.T("Settings.NoEnd") : L.T("Settings.Minutes", n));
            DurationPicker.SelectedIndex = Array.IndexOf(Durations, snapshot.DefaultDuration);
            ScheduleLabels(SubscriptionRefresh.IndexOf(snapshot.RefreshMinutes), Array.IndexOf(Leads, snapshot.ReminderMinutes));
            Designer.UpdateLabels();
            Sample.RefreshLanguage();
            if (CategoriesTab.IsChecked == true) BuildCategories();
        }
        finally { _updating = initializing; }
    }

    private void ChooseLanguage(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && LanguagePicker.SelectedValue is string code)
            _app.SetLanguage(code);
    }

    private void SwitchPage(object sender, RoutedEventArgs e)
    {
        var tab = (RadioButton)sender;
        static Visibility Show(bool active) => active ? Visibility.Visible : Visibility.Collapsed;
        Heading.SetResourceReference(TextBlock.TextProperty, "Settings." + tab.Name[..^3]);
        CalendarsPanel.Visibility = Sync.Visibility = Show(tab == CalendarsTab);
        CategoriesPanel.Visibility = Show(tab == CategoriesTab);
        AgendaPanel.Visibility = Show(tab == AgendaTab);
        DesignPanel.Visibility = Show(tab == AppearanceTab || tab == LayoutTab);
        Designer.ShowLayout(tab == LayoutTab);
        WeekPanel.Visibility = Show(tab == LayoutTab);
        BehaviorPanel.Visibility = Show(tab == BehaviorTab);
        AboutPanel.Visibility = Show(tab == AboutTab);
        if (tab == CategoriesTab) BuildCategories();
        ShowPreview();
        Pane.ScrollToTop();
    }

    private void ShowPreview()
    {
        bool show = Sheet.ActualWidth >= 900 && (DesignPanel.Visibility == Visibility.Visible ||
            AgendaPanel.Visibility == Visibility.Visible || CategoriesPanel.Visibility == Visibility.Visible);
        Landscape.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        PreviewColumn.Width = show ? new(.92, GridUnitType.Star) : new(0);
    }

    internal void RefreshSources()
    {
        _center.Populate(this);
        if (CategoriesTab.IsChecked == true) BuildCategories();
    }

    private void BuildCategories()
    {
        CategoryRows.Children.Clear();
        var names = _categories.Keys(_center.CategoryNames());
        CategoryEmpty.Visibility = names.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearRules.Visibility = names.Length > 0 || _categories.Encode().Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        int index = 0;
        void NextPage()
        {
            int end = Math.Min(names.Length, index + 24);
            while (index < end)
            {
                                string name = names[index++];
                string label = _categories.DisplayName(name);
                bool archived = _categories.IsArchived(name);
                var toggle = new CheckBox { IsChecked = _categories.Visible(name), ToolTip = label,
                    Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 278 } };
                var picker = new ColorPicker { ColorHex = _categories.Color(name), HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new(0,6,0,0) };
                void Update()
                {
                    if (!_categories.Set(name, toggle.IsChecked == true, picker.ColorHex))
                    {
                        BuildCategories();
                        Status.Text = L.T("Settings.Limit");
                        return;
                    }
                    PreviewDraft();
                }
                toggle.Click += (_, _) => Update();
                picker.ColorChanged += (_, _) => Update();
                var group = new StackPanel();
                group.Children.Add(toggle);
                group.Children.Add(picker);
                var actions = new DockPanel { Margin = new(0,8,0,0) };
                var rename = new Button { Content = L.T("Settings.RenameCategory"), Margin = new(4,0,4,0) };
                var archive = new Button { Content = L.T(archived ? "Settings.RestoreCategory" : "Settings.ArchiveCategory") };
                var input = new TextBox { Text = label, MaxLength = 48 };
                var delete = new Button { Content = L.T("Settings.DeleteCategory"), Margin = new(4,0,0,0) };
                delete.Click += (_, _) =>
                {
                    if (MessageBox.Show(this, L.T("Settings.DeleteCategoryPrompt", label), L.T("Settings.DeleteCategory"),
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                    if (!_categories.Delete(name, _center.CategoryNames())) { Status.Text = L.T("Settings.CategoryInvalid"); return; }
                    BuildCategories();
                    PreviewDraft();
                };
                System.Windows.Automation.AutomationProperties.SetName(input, L.T("Settings.CategoryName"));
                rename.Click += (_, _) => ManageCategory(name, input.Text, archived);
                archive.Click += (_, _) => ManageCategory(name, label, !archived);
                DockPanel.SetDock(delete, Dock.Right);
                actions.Children.Add(delete);
                DockPanel.SetDock(archive, Dock.Right);
                DockPanel.SetDock(rename, Dock.Right);
                actions.Children.Add(archive); actions.Children.Add(rename); actions.Children.Add(input);
                group.Children.Add(actions);
                var row = new Border { Child = group, Padding = new(14,12,14,8), CornerRadius = new(8), Margin = new(0,0,0,10) };
                row.SetResourceReference(Border.BackgroundProperty, "Background");
                CategoryRows.Children.Add(row);
            }
            if (index == names.Length) return;
            var more = new Button { Content = L.T("Import.More", names.Length - index) };
            more.Click += (_, _) => { CategoryRows.Children.Remove(more); NextPage(); };
            CategoryRows.Children.Add(more);
        }
        NextPage();
    }

    private void NewCategory(object sender, RoutedEventArgs e)
    {
        if (ManageCategory(null, CategoryName.Text, false)) CategoryName.Clear();
    }

    private bool ManageCategory(string? key, string label, bool archived)
    {
        if (!_categories.Manage(key, label, archived, _center.CategoryNames()))
        {
            Status.Text = L.T("Settings.CategoryInvalid");
            return false;
        }
        BuildCategories();
        PreviewDraft();
        return true;
    }

    private void ResetCategories(object sender, RoutedEventArgs e)
    {
        _categories.ClearStyles();
        BuildCategories();
        PreviewDraft();
    }

    private void Changed(object sender, RoutedEventArgs e) => PreviewDraft();
    private void PreviewDraft()
    {
        if (_updating) return;
        Pass.IsEnabled = Locked.IsChecked == true;
        if (!Pass.IsEnabled) Pass.IsChecked = false;
        Status.Text = "";
        var draft = Draft;
        _app.Preview(draft);
        RenderSample(draft);
    }

    private void RenderSample(Options draft)
    {
        Sample.Width = draft.CardWidth;
        Sample.Height = draft.Compact ? double.NaN : draft.CardHeight;
        Sample.Configure(draft, false);
    }

    private void Apply(object sender, RoutedEventArgs e)
    {
        var settings = Draft;
        // Settings may be opened over an unsaved app appearance preview. Save only
        // the settings this dialog owns, then reapply that separate preview without saving it.
        var committed = ControlCenter.WithAppAppearance(settings, _app.Saved);
        if (!_app.ApplyPreferences(committed)) return;
        _saved = true;
        _center.ConfirmSettings(ControlCenter.WithAppAppearance(committed, settings));
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (!_saved && !_app.IsStopping) _app.Preview(_initial);
        base.OnClosed(e);
    }

    private void Navigate(object sender, KeyEventArgs e)
    {
        if (_center.HandleTourKey(e)) return;
        if (e.Key != Key.Escape || e.OriginalSource is ComboBox { IsDropDownOpen: true }) return;
        e.Handled = true;
        Close();
    }

    private void ReplayOnboarding(object sender, RoutedEventArgs e)
    {
        Close();
        _app.Dispatcher.InvokeAsync(_app.ShowWelcome);
    }

    private void Dismiss(object sender, RoutedEventArgs e)
    {
        _center.NotifyTourSettingsCancel(this);
        Close();
    }
    private void SyncAll(object sender, RoutedEventArgs e) => _center.SyncNow();
    private void RetryBatch(object sender, RoutedEventArgs e) => _center.RetryFailedSync();
    private void AddFeed(object sender, RoutedEventArgs e) => _center.AddSubscription();
    private void AddFile(object sender, RoutedEventArgs e) => _center.AddCalendar();
    private void Recover(object sender, RoutedEventArgs e) => _app.Recover();
    private void About(object sender, RoutedEventArgs e) => _app.About();
    private void ExitApp(object sender, RoutedEventArgs e) => _app.Stop();
    private void Help(object sender, RoutedEventArgs e) { Close(); _center.DocsTab.IsChecked = true; }
    internal FeedbackWindow CreateFeedbackDialog() => new() { Owner = IsVisible ? this : null };
    private void Feedback(object sender, RoutedEventArgs e) => CreateFeedbackDialog().ShowDialog();
}
