// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dayperch.Core;

namespace Dayperch.App;

public partial class ControlCenter
{
    private OnboardingTour? _tour;
    internal bool TourActive => _tour is { Active: true };
    internal OnboardingTour? CurrentTour => _tour;

    internal void NotifyTourSettingsCancel(SettingsWindow settings) => _tour?.ConfirmSettingsCancel(settings);

    internal void StartTour(Action remember)
    {
        if (TourActive) return;
        _tour = new OnboardingTour(this, remember);
        _tour.Start();
    }

    internal bool HandleTourKey(KeyEventArgs e)
    {
        if (!TourActive) return false;
        _tour!.HandleKey(e);
        return true;
    }
}

/// <summary>The tour follows real controls; only the optional task exercise changes editor mode.</summary>
internal sealed class OnboardingTour
{
    internal enum Stage
    {
        Start, Today, Month, Views, ChooseView, EventDetails, Planner, Practice, Name, Save, PracticeResult,
        InboxPractice, BlockPractice, Settings, Appearance, CloseSettings, Personalization, Theme, UndoTheme, Gallery, Help, HelpExpand, BackupPractice, Finish
    }

    private readonly ControlCenter _center;
    private readonly Action _remember;
    private readonly DateTime _previousDate;
    private readonly bool _previousMonth;
    private readonly RadioButton _previousPage;
    private readonly (CalendarViewMode Mode, DateTime Day) _calendarNavigation;
    private readonly IInputElement? _previousFocus;
    private SettingsWindow? _settings;
    private TourSpotlight? _overlay;
    private Grid? _root;
    private FrameworkElement? _target;
    private Rect? _bounds;
    private Action? _unwire;
    private bool _available;
    private bool _preferMonth;
    private Options? _beforeTheme;
    private bool _navigateSettingsPending;
    private bool _practiceSaved;
    private int _generation;
    internal bool Active { get; private set; }
    internal Stage Current { get; private set; }
    internal FrameworkElement? Target => _target;
    internal TourSpotlight? Overlay => _overlay;
    private static readonly int Count = Enum.GetValues<Stage>().Length;

    internal OnboardingTour(ControlCenter center, Action remember)
    {
        _center = center;
        _remember = remember;
        _previousDate = center.Preview.Selected;
        _previousMonth = center.Preview.IsMonth;
        _previousPage = center.DocsTab.IsChecked == true ? center.DocsTab :
            center.DesignTab.IsChecked == true ? center.DesignTab :
            center.PersonalizationTab.IsChecked == true ? center.PersonalizationTab :
            center.CalendarViewsTab.IsChecked == true ? center.CalendarViewsTab : center.CalendarTab;
        _calendarNavigation = (center.CalendarViews.Mode, center.CalendarViews.FocusedDay);
        _previousFocus = Keyboard.FocusedElement;
    }

    internal void Start()
    {
        Active = true;
        _center.CalendarViews.GuideNavigation = true;
        _center.CalendarViews.PracticeScheduled += OnPracticeScheduled;
        _center.ShowCalendar();
        Go(Stage.Start);
    }

    private static bool InSettings(Stage stage) => stage is Stage.Appearance or Stage.CloseSettings;
    private static bool IsExercise(Stage stage) => stage is >= Stage.Practice and <= Stage.PracticeResult;

    internal void UseSettings(SettingsWindow settings)
    {
        if (!Active || (Current != Stage.Settings && !InSettings(Current))) return;
        _navigateSettingsPending = false;
        if (ReferenceEquals(_settings, settings)) return;
        _settings = settings;
        settings.Closed += SettingsClosed;
        settings.ContentRendered += SettingsReady;
        if (Current == Stage.Settings) Go(Stage.Appearance);
        else RenderStage();
    }

    private void SettingsReady(object? sender, EventArgs e)
    {
        if (Active && ReferenceEquals(sender, _settings))
        {
            RevealAndFocus();
            RefreshTarget();
        }
    }

    private void SettingsClosed(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _settings)) return;
        bool completed = Current == Stage.CloseSettings && _closeClicked;
        RemoveSettingsHandlers();
        if (completed) Go(Stage.Personalization);
        else if (Active) Exit();
    }

    private void RemoveSettingsHandlers()
    {
        if (_settings == null) return;
        _settings.Closed -= SettingsClosed;
        _settings.ContentRendered -= SettingsReady;
        _settings = null;
        _closeClicked = false;
    }

    private void CloseTeachingSettings()
    {
        var owned = _settings;
        RemoveSettingsHandlers();
        owned?.Close();
    }

    private void Go(Stage stage)
    {
        if (!Active) return;
        _generation++;
        ClearTarget();
        Current = stage;
        if (stage != Stage.UndoTheme) RestoreTheme();
        if (!InSettings(stage)) CloseTeachingSettings();

        if (!IsExercise(stage))
        {
            _center.Editor.EndTourPractice();
            _practiceSaved = false;
        }
        else if (stage == Stage.Practice)
        {
            _center.Editor.EndTourPractice();
            _practiceSaved = false;
            _center.Editor.BeginTourPractice(PracticeCompleted, waitForTaskChoice: true);
        }
        else if (stage is Stage.Name or Stage.Save)
        {
            if (_practiceSaved)
            {
                _center.Editor.EndTourPractice();
                _practiceSaved = false;
            }
            if (!_center.Editor.TourPracticeActive)
                _center.Editor.BeginTourPractice(PracticeCompleted);
            _center.Editor.ChooseTourTask();
            if (stage == Stage.Save && !_center.Editor.TourPracticeHasValidTitle && _center.Editor.TourPracticeActive)
                _center.Editor.PlanTitle.Text = L.T("Tour.SampleTitle");
        }

        if (_center.Editor.TourPracticeActive) _center.Editor.TourPracticeCanSave = stage == Stage.Save;
        if (stage is Stage.InboxPractice or Stage.BlockPractice)
        {
            _center.CalendarViewsTab.IsChecked = true;
            _center.CalendarViews.BeginInboxPractice(startWithBlock: stage == Stage.BlockPractice);
        }
        else
        {
            _center.CalendarViews.EndInboxPractice();
            if (stage is Stage.ChooseView or Stage.EventDetails) _center.CalendarViewsTab.IsChecked = true;
            else if (stage is >= Stage.Start and <= Stage.Settings) _center.ShowCalendar();
        }
        if (stage >= Stage.Help) _center.DocsTab.IsChecked = true;
        if (stage == Stage.Month) _preferMonth = !_center.Preview.IsMonth;

        if (InSettings(stage) && _settings == null)
        {
            DetachOverlay();
            if (!_navigateSettingsPending)
            {
                _navigateSettingsPending = true;
                _center.Dispatcher.InvokeAsync(() =>
                {
                    _navigateSettingsPending = false;
                    if (Active && InSettings(Current) && _settings == null) _center.OpenSettings(forTour: true);
                }, DispatcherPriority.Input);
            }
            return;
        }

        if (stage == Stage.Gallery) _center.PersonalizationTab.IsChecked = true;
        if (stage is Stage.Theme or Stage.UndoTheme)
        {
            _center.PersonalizationTab.IsChecked = true;
            _beforeTheme ??= _center.Draft;
        }
        RenderStage();
    }

    private void RestoreTheme()
    {
        if (_beforeTheme is not { } previous) return;
        _beforeTheme = null;
        _center.RestoreAppearanceDraft(previous);
    }

    internal bool CancelPersonalizationDraft()
    {
        if (!Active || Current != Stage.UndoTheme) return false;
        RestoreTheme();
        return true;
    }

    private bool _closeClicked;
    internal void ConfirmSettingsCancel(SettingsWindow settings)
    {
        if (ReferenceEquals(settings, _settings) && Current == Stage.CloseSettings) _closeClicked = true;
    }

    private void PracticeCompleted()
    {
        if (!Active || Current != Stage.Save) return;
        _practiceSaved = true;
        Go(Stage.PracticeResult);
    }

    private void OnPracticeScheduled(int count)
    {
        if (Active && Current == Stage.InboxPractice && count == 1) Go(Stage.BlockPractice);
        else if (Active && Current == Stage.BlockPractice && count == 2)
        {
            // Keep the result visible for this step; the learner can inspect both synthetic blocks before continuing.
            RenderStage();
        }
    }

    private void Previous()
    {
        if (Current > Stage.Start) Go(Current - 1);
    }

    private void Skip()
    {
        if (Current == Stage.Finish) { End(finished: true); return; }
        if (Current == Stage.Practice && !_center.Editor.TourPracticeActive) { Go(Stage.Settings); return; }
        if (Current == Stage.Save) { Go(Stage.Settings); return; }
        Go(Current + 1);
    }

    private void Next()
    {
        switch (Current)
        {
            case Stage.Start: Go(Stage.Today); break;
            case Stage.Name:
                if (_center.Editor.TourPracticeHasValidTitle) Go(Stage.Save);
                else _center.Editor.PlanTitle.Focus();
                break;
            case Stage.PracticeResult: Go(Stage.InboxPractice); break;
            case Stage.BlockPractice when _center.CalendarViews.PracticeBlockCount == 2: Go(Stage.Settings); break;
            case Stage.Finish: End(finished: true); break;
        }
    }

    internal void Exit() => End(finished: false);

    private void End(bool finished)
    {
        if (!Active) return;
        _generation++;
        ClearTarget();
        DetachOverlay();
        CloseTeachingSettings();
        RestoreTheme();
        _center.Editor.EndTourPractice();
        _center.CalendarViews.PracticeScheduled -= OnPracticeScheduled;
        _center.CalendarViews.EndInboxPractice();
        _center.Preview.SelectDay(_previousDate);
        _center.Preview.SetMonth(_previousMonth);
        _center.CalendarViews.Switch(_calendarNavigation.Mode, _calendarNavigation.Day, persist: false);
        _center.CalendarViews.GuideNavigation = false;
        if (!finished && _center.IsVisible) _previousPage.IsChecked = true;
        Active = false;
        _remember();
        if (!finished && _center.IsVisible && _previousFocus is UIElement { IsVisible: true, IsEnabled: true } element)
            element.Focus();
        else if (finished && _center.IsVisible)
            _center.GuideButton.Focus();
    }

    internal void RefreshLanguage()
    {
        if (Active) RenderStage();
    }

    internal void HandleKey(KeyEventArgs e)
    {
        if (!Active || e.Handled) return;
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            Exit();
        }
        else if (Current == Stage.Name && e.Key == Key.Enter &&
                 Keyboard.Modifiers == ModifierKeys.None && _center.Editor.PlanTitle.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            Next();
        }
        else if (e.Key == Key.Tab && (Keyboard.Modifiers & ~(ModifierKeys.Shift)) == ModifierKeys.None)
        {
            e.Handled = true;
            // Keep keyboard focus inside the highlighted control and actionable coach buttons;
            // Esc always returns control to the underlying window.
            var target = _available ? Current == Stage.InboxPractice ? _center.CalendarViews.TaskInboxSchedule :
                Current == Stage.BlockPractice && _center.CalendarViews.PracticeBlockCount < 2 ? _center.CalendarViews.PracticeSecondButton :
                _target : null;
            if (_overlay != null && _overlay.FocusNext(target, (Keyboard.Modifiers & ModifierKeys.Shift) != 0)) return;
            target?.Focus();
        }
    }

    private void RestrictFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!Active || _root == null || e.NewFocus is not DependencyObject child || !Within(child, _root)) return;
        if ((_overlay != null && Within(child, _overlay)) || (_available && _target != null && Within(child, _target))) return;
        e.Handled = true;
    }

    private static bool Within(DependencyObject? child, DependencyObject parent)
    {
        for (var visual = child; visual != null; visual = visual is Visual ? VisualTreeHelper.GetParent(visual) : LogicalTreeHelper.GetParent(visual))
            if (ReferenceEquals(visual, parent)) return true;
        return false;
    }

    private FrameworkElement? ResolveTarget()
    {
        var editor = _center.Editor;
        bool pane = _center.WidgetPreviewArea.Visibility == Visibility.Visible && _center.SceneryColumn.ActualWidth > 30;
        return Current switch
        {
            Stage.Start => _center.CalendarTab,
            Stage.Today => pane ? _center.Preview.TodayButton : _center.InlineToday,
            Stage.Month => pane ? (_preferMonth ? _center.Preview.ChooseMonth : _center.Preview.ChooseWeek) : _center.InlineView,
            Stage.Views => _center.CalendarViewsTab,
            Stage.ChooseView => _center.CalendarViews.ViewSelector,
            Stage.EventDetails => _center.CalendarViews.TourNewEventButton,
            Stage.Gallery => _center.PersonalizationPage.ImportPhotoButton,
            Stage.Planner => pane && _center.Preview.FootBar.Visibility == Visibility.Visible ? _center.Preview.Footer : _center.InlinePlanner,
            Stage.Practice => editor.TourPracticeActive ? editor.AsTask : null,
            Stage.Name => editor.TourPracticeActive ? editor.PlanTitle : null,
            Stage.Save => editor.TourPracticeActive ? editor.SavePlan : null,
            Stage.PracticeResult => editor.TourPracticeActive ? editor.Entries : null,
            Stage.InboxPractice or Stage.BlockPractice => _center.CalendarViews,
            Stage.Settings => _center.OptionsTab,
            Stage.Appearance => _settings?.AppearanceTab,
            Stage.Personalization => _center.PersonalizationTab,
            Stage.Theme => _center.PersonalizationPage.ThemePicker,
            Stage.UndoTheme => _center.CancelAppearance,
            Stage.CloseSettings => _settings?.CancelSettings,
            Stage.Help => _center.DocsTab,
            Stage.HelpExpand => _center.ManualPage.Children.OfType<ManualTopic>().FirstOrDefault(t => !t.IsExpanded) ??
                _center.ManualPage.Children.OfType<ManualTopic>().FirstOrDefault(),
            Stage.BackupPractice => _center.ManualPage.Children.OfType<Button>().FirstOrDefault(b => b.Name == "LocalBackupButton"),
            Stage.Finish => _center.GuideButton,
            _ => null
        };
    }

    private void RenderStage()
    {
        Grid root = _settings?.Sheet ?? _center.Scene;
        if (!ReferenceEquals(_root, root)) AttachOverlay(root);
        if (_overlay == null) return;
        SetResolvedTarget(ResolveTarget());
        _bounds = VisibleBounds(_target, root);
        _available = _bounds.HasValue;
        _overlay.Show(_bounds, MakeCard());
        int version = _generation;
        _center.Dispatcher.InvokeAsync(() =>
        {
            if (Active && _generation == version) { RevealAndFocus(); RefreshTarget(); }
        }, DispatcherPriority.Loaded);
    }

    private TourCard MakeCard()
    {
        string key = Current is Stage.Name ? "PracticeTitle" : Current is Stage.Save ? "PracticeSave" : Current.ToString();
        string body = L.T(Current == Stage.Month && !_preferMonth ? "Tour.MonthToWeek" : "Tour." + key + ".Body");
        if (!_available && Current is not (Stage.Start or Stage.Finish or Stage.PracticeResult))
            body = L.T(Current == Stage.Practice && _target == null ? "Tour.PracticeUnavailable" : "Tour.TargetUnavailable");
        return new(L.T("Tour." + key + ".Title"), body, L.T("Tour.Progress", (int)Current + 1, Count), L.T("Tour.Back"),
            L.T("Tour.Skip"), L.T("Tour.Exit"), L.T(Current switch
            {
                Stage.Start => "Tour.Begin",
                Stage.Finish => "Tour.Finish",
                _ => "Tour.Next"
            }), CanGoBack: Current > Stage.Start,
            ShowNext: Current is Stage.Start or Stage.Finish or Stage.PracticeResult || Current == Stage.Name && _available ||
                Current == Stage.BlockPractice && _center.CalendarViews.PracticeBlockCount == 2);
    }

    private void AttachOverlay(Grid root)
    {
        DetachOverlay();
        _root = root;
        _overlay = new TourSpotlight();
        Grid.SetColumnSpan(_overlay, Math.Max(root.ColumnDefinitions.Count, 1));
        Grid.SetRowSpan(_overlay, Math.Max(root.RowDefinitions.Count, 1));
        Panel.SetZIndex(_overlay, 20);
        root.Children.Add(_overlay);
        root.LayoutUpdated += LayoutUpdated;
        root.PreviewGotKeyboardFocus += RestrictFocus;
        _overlay.BackRequested += Previous;
        _overlay.SkipRequested += Skip;
        _overlay.ExitRequested += Exit;
        _overlay.NextRequested += Next;
    }

    private void DetachOverlay()
    {
        if (_root != null)
        {
            _root.LayoutUpdated -= LayoutUpdated;
            _root.PreviewGotKeyboardFocus -= RestrictFocus;
            if (_overlay != null) _root.Children.Remove(_overlay);
        }
        _overlay = null;
        _root = null;
        _bounds = null;
        _available = false;
    }

    private void LayoutUpdated(object? sender, EventArgs e) => RefreshTarget();

    private void RefreshTarget()
    {
        if (!Active || _root == null || _overlay == null) return;
        var resolved = ResolveTarget();
        if (!ReferenceEquals(resolved, _target))
        {
            SetResolvedTarget(resolved);
            _target?.BringIntoView();
        }
        var bounds = VisibleBounds(_target, _root);
        if (bounds == _bounds) return;
        bool updateText = bounds.HasValue != _available;
        _bounds = bounds;
        _available = bounds.HasValue;
        if (updateText) _overlay.Show(bounds, MakeCard());
        else _overlay.SetTarget(bounds);
    }

    private void RevealAndFocus()
    {
        _target?.BringIntoView();
        if (Current is Stage.Start or Stage.Finish or Stage.PracticeResult || _target?.Focusable != true || !_target.Focus())
            _overlay?.FocusCard();
    }

    private void ClearTarget()
    {
        _unwire?.Invoke();
        _unwire = null;
        _target = null;
    }

    private void SetResolvedTarget(FrameworkElement? target)
    {
        if (ReferenceEquals(_target, target)) return;
        ClearTarget();
        _target = target;
        if (target is ComboBox && Current == Stage.ChooseView)
        {
            void Changed() { if (Active && Current == Stage.ChooseView) Go(Stage.EventDetails); }
            _center.CalendarViews.ViewChosen += Changed;
            _unwire = () => _center.CalendarViews.ViewChosen -= Changed;
        }
        else if (target is ComboBox theme && Current == Stage.Theme)
        {
            SelectionChangedEventHandler changed = (_, _) =>
            {
                if (Active && Current == Stage.Theme && theme.SelectedIndex >= 0 &&
                    _beforeTheme is { } previous && _center.Draft.Choice != previous.Choice) Go(Stage.UndoTheme);
            };
            theme.SelectionChanged += changed;
            _unwire = () => theme.SelectionChanged -= changed;
        }
        else if (target is ManualTopic topic && Current == Stage.HelpExpand)
        {
            RoutedEventHandler expanded = (_, _) => Go(Stage.BackupPractice);
            topic.Expanded += expanded;
            topic.Collapsed += expanded;
            _unwire = () => { topic.Expanded -= expanded; topic.Collapsed -= expanded; };
        }

        else if (target is ButtonBase control)
        {
            control.Click += Clicked;
            _unwire = () => control.Click -= Clicked;
        }
    }

    private void Clicked(object sender, RoutedEventArgs e)
    {
        if (!Active || !ReferenceEquals(sender, _target)) return;
        switch (Current)
        {
            case Stage.Start: Go(Stage.Today); break;
            case Stage.Today: Go(Stage.Month); break;
            case Stage.Month when _center.Preview.IsMonth == _preferMonth: Go(Stage.Views); break;
            case Stage.Views when _center.CalendarViewsTab.IsChecked == true: Go(Stage.ChooseView); break;
            case Stage.Planner: Go(Stage.Practice); break;
            case Stage.Practice when _center.Editor.TourPracticeActive:
                _center.Editor.ChooseTourTask();
                Go(Stage.Name);
                break;
            case Stage.Appearance when _settings?.AppearanceTab.IsChecked == true: Go(Stage.CloseSettings); break;
            case Stage.Personalization when _center.PersonalizationTab.IsChecked == true: Go(Stage.Theme); break;
            case Stage.UndoTheme: Go(Stage.Gallery); break;
            case Stage.EventDetails: Go(Stage.Planner); break;
            case Stage.Gallery: Go(Stage.Help); break;
            case Stage.Help when _center.DocsTab.IsChecked == true: Go(Stage.HelpExpand); break;
            case Stage.BackupPractice: Go(Stage.Finish); break;
        }
    }

    internal static Rect? VisibleBounds(FrameworkElement? target, FrameworkElement root)
    {
        if (target == null || !target.IsVisible || !target.IsEnabled || !Within(target, root) ||
            target.ActualWidth < 4 || target.ActualHeight < 4 || root.ActualWidth < 4 || root.ActualHeight < 4) return null;
        var bounds = target.TransformToAncestor(root).TransformBounds(new Rect(target.RenderSize));
        for (var parent = VisualTreeHelper.GetParent(target); parent != null && parent != root; parent = VisualTreeHelper.GetParent(parent))
            if (parent is FrameworkElement element && (element.ClipToBounds || element is ScrollContentPresenter))
                bounds.Intersect(element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize)));
        bounds.Intersect(new Rect(root.RenderSize));
        return bounds.IsEmpty || bounds.Width < 8 || bounds.Height < 8 ? null : bounds;
    }
}
