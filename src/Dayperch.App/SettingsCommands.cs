// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Windows;

namespace Dayperch.App;

public partial class ControlCenter
{
    private SettingsWindow? _settings;
    internal Window DialogOwner => _settings is { IsVisible: true } ? _settings : this;
    internal void CloseSettings() => _settings?.Close();
    private void OpenOptions(object sender, RoutedEventArgs e) => OpenSettings(fromButton: true);
    private void OpenLanguageSettings(object sender, RoutedEventArgs e)
    {
        if (TourActive || _app.ScreenPrivacy) return;
        var settings = PrepareSettings();
        settings.BehaviorTab.IsChecked = true;
        void FocusLanguage(object? origin, EventArgs args)
        {
            settings.ContentRendered -= FocusLanguage;
            settings.LanguagePicker.BringIntoView();
            settings.LanguagePicker.Focus();
        }
        if (settings.IsVisible) FocusLanguage(settings, EventArgs.Empty);
        else settings.ContentRendered += FocusLanguage;
        OpenSettings();
    }
    internal SettingsWindow PrepareSettings()
    {
        if (_settings != null) return _settings;
        var window = new SettingsWindow(this, _app, Draft);
        if (IsVisible) window.Owner = this;
        _settings = window;
        window.Closed += (_, _) => _settings = null;
        return window;
    }

    internal void OpenSettings(bool fromButton = false, bool forTour = false)
    {
        if (TourActive && !(forTour || fromButton && _tour?.Current == OnboardingTour.Stage.Settings)) return;
        var window = PrepareSettings();
        if (window.IsVisible) window.Activate();
        else
        {
            _tour?.UseSettings(window);
            window.ShowDialog();
        }
    }

    internal void NotifySourceView()
    {
        Editor.SetCategoryChoices(CategoryNames());
        _settings?.RefreshSources();
        RefreshMonthSourceStatus();
    }
    internal void AddSubscription() => EditSubscription(null);
    internal void AddCalendar() => ChooseFile(this, new RoutedEventArgs());
    internal void ConfirmSettings(Options options)
    {
        RestoreAppearanceDraft(options);
        ShowImported(Preview.Selected);
    }

    internal string[] CategoryNames() =>
        _loaded.SelectMany(s => s.Calendar.Categories).Concat(_personal.Select(p => p.Category))
            .Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal void Populate(SettingsWindow target)
    {
        BuildSources(_loaded, false, target.CalendarRows);
        target.CalendarRows.IsEnabled = CanManageSources;
        target.Subscribe.IsEnabled = target.Import.IsEnabled = CanAddSource;
        target.LibraryStatus.Text = LibraryHint.Text.Length != 0 ? LibraryHint.Text :
            _loaded.Length == 0 ? Dayperch.Core.L.T("Settings.Empty") : "";
        target.Sync.IsEnabled = CanSyncNow;
        target.Sync.Content = SyncButton.Content;
        target.Sync.ToolTip = SyncButton.ToolTip;
        target.Results.Text = BatchStatus.Text;
        target.Results.ToolTip = BatchStatus.ToolTip;
        target.Retry.IsEnabled = RetrySync.IsEnabled;
        target.Retry.Visibility = RetrySync.Visibility;
        target.Retry.ToolTip = RetrySync.ToolTip;
        target.Sample.SetCalendars(ActiveSources.ToArray());
        target.Sample.SetPlans(_personal);
        target.Sample.UseSamples(_loaded.Length == 0);
        target.Sample.SelectDay(Preview.Selected);
        target.Sample.SetMonth(Preview.IsMonth);
    }
}
