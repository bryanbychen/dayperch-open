// SPDX-License-Identifier: Apache-2.0
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dayperch.Core;

namespace Dayperch.App;

public partial class ControlCenter : Window
{
    private readonly App _app;
    private Options _basis = new();
    private bool _updating = true;

    internal ControlCenter(App app)
    {
        _app = app;
        InitializeComponent();
        TitleBar.Attach(this, ChromeRoot);
        Preview.PanelBase.Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            BlurRadius = 24, ShadowDepth = 8, Opacity = .23, Color = System.Windows.Media.Color.FromRgb(20, 33, 42)
        };
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        DesignPage.DraftChanged += () =>
        {
            if (PersonalizationTab.IsChecked == true) PersonalizationPage.ResetTo(Draft);
            UpdateStatus(null);
            _app.Preview(Draft);
        };
        PersonalizationPage.ResolvePhotoThumbnail = _app.ResolveBackdropThumbnail;
        PersonalizationPage.ImportPhotoRequested += ImportBackdropFile;
        PersonalizationPage.RemovePhotoRequested += RemoveBackdropFile;
        PersonalizationPage.DraftChanged += () =>
        {
            _basis = PersonalizationPage.Read(Draft);
            UpdateStatus(null);
            _app.Preview(Draft);
        };
        SyncButton.Click += (_, _) => SyncNow();
        RetrySync.Click += (_, _) => RetryFailedSync();
        LanguagePicker.ItemsSource = L.Languages;
        LanguagePicker.SelectedValuePath = nameof(L.LanguageOption.Code);
        LanguagePicker.SelectedValue = L.Code;
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag);
        Preview.RequestedSettings += ShowAppearance;
        Preview.RequestedPlans += FocusEditor;
        Preview.SelectedChanged += _app.Widget.Card.SelectDay;
        Preview.SelectedChanged += day => { if (!TourActive) Editor.SelectDay(day); };
        InlineToday.Click += (_, _) => Preview.TodayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        InlineView.Click += (_, _) => Preview.SetMonth(!Preview.IsMonth);
        InlinePlanner.Click += (_, _) => FocusEditor();
        Preview.FootBar.IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && Scene.ActualWidth > 0) ApplyNavigationWidth(Scene.ActualWidth);
        };
        Preview.SelectedChanged += day => ShowImported(day);
        Preview.ToggleTask += Editor.Toggle;
        Editor.Updated += entries =>
        {
            _personal = entries;
            Editor.SetCategoryChoices(CategoryNames());
            _settings?.RefreshSources();
            Preview.SetPlans(entries);
            _app.Widget.Card.SetPlans(entries);
            RefreshCalendarViews();
        };
        BuildManual();
        SetUpCalendarViews();
        SavePlanningSchedules = Editor.SaveTaskSchedules;
        ShowCalendar();
        ResetTo(_app.Saved);
        RefreshSyncLanguage();
    }

    internal void ShowCalendar() => CalendarTab.IsChecked = true;
    private void ChooseLanguage(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && LanguagePicker.SelectedValue is string code)
            _app.SetLanguage(code);
    }

    internal void RefreshLanguage()
    {
        _updating = true;
        try
        {
            LanguagePicker.SelectedValue = L.Code;
            Language = System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag);
            BuildManual();
            PersonalizationPage.ResetTo(Draft);
            RefreshSyncLanguage();
            _settings?.RefreshLanguage();
            Editor.RefreshLanguage();
            Preview.RefreshLanguage();
            RefreshSourcesLanguage();
            RefreshGoogleOverlay();
            UpdateStatus(null);
            CalendarViews.RefreshLabels();
            RefreshPresentationCopy();
            _tour?.RefreshLanguage();
        }
        finally { _updating = false; }
    }
    internal void ShowAppearance() => DesignTab.IsChecked = true;
    internal void FocusEditor()
    {
        ShowCalendar();
        Editor.PlanTitle.Focus();
    }

    private void ChangeTab(object sender, RoutedEventArgs e)
    {
        var tab = (RadioButton)sender;
        CalendarPage.Visibility = tab == CalendarTab ? Visibility.Visible : Visibility.Collapsed;
        DesignPage.Visibility = ResetLook.Visibility = tab == DesignTab ? Visibility.Visible : Visibility.Collapsed;
        SyncButton.Visibility = tab == CalendarTab ? Visibility.Visible : Visibility.Collapsed;
        bool views = tab == CalendarViewsTab;
        CalendarViews.Visibility = views ? Visibility.Visible : Visibility.Collapsed;
        ContentPanel.Visibility = views ? Visibility.Collapsed : Visibility.Visible;
        if (views) RefreshCalendarViews();
        bool docs = tab == DocsTab, personalization = tab == PersonalizationTab;
        PersonalizationPage.Visibility = personalization ? Visibility.Visible : Visibility.Collapsed;
        if (personalization) PersonalizationPage.ResetTo(Draft);
        Preview.UseSamples((tab == DesignTab || personalization) && _loaded.Length == 0);
        GuideButton.Visibility = ManualPage.Visibility = docs ? Visibility.Visible : Visibility.Collapsed;
        Actions.Visibility = docs ? Visibility.Collapsed : Visibility.Visible;
        ApplyNavigationWidth(Scene.ActualWidth > 0 ? Scene.ActualWidth : Width);
        Grid.SetColumnSpan(ContentPanel, docs ? 2 : 1);
        TitleText.SetResourceReference(TextBlock.TextProperty, tab == CalendarTab ? "Shell.Calendar" :
            tab == DesignTab ? "Shell.Design" : personalization ? "Personalization.Title" : "Shell.Help");
        UpdateStatus(null);
        Body.ScrollToTop();
    }

    private void Tour(object sender, RoutedEventArgs e) => _app.ShowWelcome();
    private void Defaults(object sender, RoutedEventArgs e)
    {
        var options = Draft with { Cjk = "Microsoft YaHei UI",
            Latin = "Segoe UI", Opacity = .96, Radius = 2, CardWidth = 376, CardHeight = 488, TextSize = 15, LineGap = 4, Visible = true, Compact = false };
        ResetTo(options);
        _app.Preview(Draft);
    }

    internal void ResetTo(Options options)
    {
        _basis = options;
        RetainPreparedBackdrops(options.BackdropGallery);
        DesignPage.ResetTo(options);
        PersonalizationPage.ResetTo(options);
        RefreshPersonalizationArt(options);
        _updating = false;
        UpdateStatus(null);
        RefreshCalendarViews();
    }

    internal Options Draft => DesignPage.Read(_basis);

    internal static Options WithAppAppearance(Options destination, Options appearance) => destination with
    {
        Choice = appearance.Choice, Colors = appearance.Colors, AppBackdrop = appearance.AppBackdrop,
        PanelOpacity = appearance.PanelOpacity, InterfaceFont = appearance.InterfaceFont,
        InterfaceTextSize = appearance.InterfaceTextSize, UserBackdropId = appearance.UserBackdropId, BackdropGallery = appearance.BackdropGallery
    };

    internal void RestoreAppearanceDraft(Options options)
    {
        ResetTo(options);
        _app.Preview(options);
    }

    internal void RefreshPersonalizationArt(Options options)
    {
        PersonalizationPage.RefreshBackdropSamples(_app.UiPalette(options), SystemParameters.HighContrast);

    }

    private bool HasPersonalizationChanges =>
        _basis.Choice != _app.Saved.Choice || _basis.Colors != _app.Saved.Colors ||
        _basis.InterfaceFont != _app.Saved.InterfaceFont || _basis.InterfaceTextSize != _app.Saved.InterfaceTextSize ||
        _basis.AppBackdrop != _app.Saved.AppBackdrop || _basis.PanelOpacity != _app.Saved.PanelOpacity ||
        _basis.UserBackdropId != _app.Saved.UserBackdropId || _basis.BackdropGallery != _app.Saved.BackdropGallery || HasPreparedBackdrops;

    internal void UpdateStatus(string? error)
    {
        DesignPage.UpdateLabels();
        Hint.Text = error ?? (PersonalizationTab.IsChecked == true && HasPersonalizationChanges
            ? L.T("Personalization.Unsaved") : "");
        if (_settings != null) _settings.Status.Text = Hint.Text;
    }

    private void Navigate(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && PersonalizationTab.IsChecked == true)
        {
            ComboBox[] pickers = [PersonalizationPage.ThemePicker, PersonalizationPage.AccentPicker,
                PersonalizationPage.FontPicker, PersonalizationPage.SizePicker, LanguagePicker];
            foreach (var picker in pickers)
            {
                if (!picker.IsDropDownOpen) continue;
                picker.IsDropDownOpen = false;
                picker.Focus();
                e.Handled = true;
                return;
            }
            if (!TourActive && Keyboard.Modifiers == ModifierKeys.None)
            {
                Revert(this, e);
                e.Handled = true;
                return;
            }
        }
        if (HandleTourKey(e)) return;
        if (e.OriginalSource is TextBox or ComboBox) return;
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        if (CalendarTab.IsChecked == true && e.Key is (Key.PageUp or Key.PageDown))
        {
            Preview.Page(e.Key == Key.PageUp ? -1 : 1);
            e.Handled = true;
        }
    }

    private void Recover(object sender, RoutedEventArgs e) => _app.Recover();
    private void About(object sender, RoutedEventArgs e) => _app.About();
    private void ExitApp(object sender, RoutedEventArgs e) => _app.Stop();
    private void Apply(object sender, RoutedEventArgs e)
    {
        if (TourActive) return;
        bool personalized = PersonalizationTab.IsChecked == true;
        var draft = Draft;
        var scoped = personalized ? WithAppAppearance(_app.Saved, draft) : WithAppAppearance(draft, _app.Saved);
        if (!_app.ApplyPreferences(scoped, showSaveError: !personalized, commitPhoto: personalized))
        {
            if (personalized)
            {
                RestoreAppearanceDraft(draft);
                UpdateStatus(L.T("Personalization.SaveFailed"));
            }
            return;
        }
        var remaining = personalized ? draft : WithAppAppearance(_app.Saved, draft);
        if (personalized || remaining != _app.Saved)
        {
            RestoreAppearanceDraft(remaining);
            if (personalized) UpdateStatus(L.T("Personalization.Saved"));
        }
        else Hide();
    }

    private void Revert(object sender, RoutedEventArgs e)
    {
        if (_tour?.CancelPersonalizationDraft() == true) return;
        if (PersonalizationTab.IsChecked == true)
        {
            DiscardBackdropDraft();
            RestoreAppearanceDraft(WithAppAppearance(Draft, _app.Saved));
            UpdateStatus(L.T("Personalization.Discarded"));
        }
        else Close();
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        _tour?.Exit();
        if (!_app.IsStopping)
        {
            e.Cancel = true;
            _app.CancelDraft();
            Hide();
        }
        base.OnClosing(e);
    }
}
