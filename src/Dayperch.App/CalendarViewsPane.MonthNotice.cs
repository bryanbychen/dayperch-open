// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Dayperch.Core;

namespace Dayperch.App;

internal enum MonthNotice { None, Empty, Filtered, SourceWarning }

public sealed partial class CalendarViewsPane
{
    private readonly StackPanel _monthNotice = new() { Visibility = Visibility.Collapsed, Margin = new(0, 5, 0, 0) };
    private readonly TextBlock _monthNoticeText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _monthNoticeAction = new() { HorizontalAlignment = HorizontalAlignment.Left,
        MinHeight = 28, Margin = new(0, 3, 0, 0), Padding = new(7, 1, 7, 1) };
    private bool _monthSourceFailure;
    internal MonthNotice CurrentMonthNotice { get; private set; }
    internal event Action? MonthSourcesRequested;

    private void SetUpMonthNotice(Panel parent)
    {
        _monthNoticeText.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        AutomationProperties.SetLiveSetting(_monthNoticeText, AutomationLiveSetting.Polite);
        _monthNotice.Children.Add(_monthNoticeText);
        _monthNotice.Children.Add(_monthNoticeAction);
        parent.Children.Add(_monthNotice);
        _monthNoticeAction.Click += (_, _) =>
        {
            switch (CurrentMonthNotice)
            {
                case MonthNotice.SourceWarning:
                    MonthSourcesRequested?.Invoke();
                    break;
                case MonthNotice.Filtered:
                    _updating = true;
                    _calendar.SelectedIndex = _category.SelectedIndex = 0;
                    _updating = false;
                    _calendar.Focus();
                    Draw();
                    break;
                case MonthNotice.Empty:
                    _new.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, _new));
                    break;
            }
        };
    }

    internal void SetMonthSourceFailure(bool failed)
    {
        if (_monthSourceFailure == failed) return;
        _monthSourceFailure = failed;
        UpdateMonthNotice();
    }

    internal static MonthNotice SelectMonthNotice(CalendarViewMode mode, bool practice,
        bool sourcesFailed, bool hasVisible, bool hasUnfiltered) =>
        mode != CalendarViewMode.Month || practice ? MonthNotice.None :
        sourcesFailed ? MonthNotice.SourceWarning :
        hasVisible ? MonthNotice.None :
        hasUnfiltered ? MonthNotice.Filtered : MonthNotice.Empty;

    private void UpdateMonthNotice()
    {
        bool hasVisible = false, hasUnfiltered = false;
        if (Mode == CalendarViewMode.Month && !GuideNavigation && !_monthSourceFailure)
        {
            var first = new DateTime(FocusedDay.Year, FocusedDay.Month, 1);
            var until = first.AddMonths(1);
            bool InThisMonth(CalendarDisplayEvent e) => e.Start < until &&
                (e.End > first || e.End == e.Start && e.Start >= first);
            hasVisible = VisibleEvents.Any(InThisMonth);
            if (!hasVisible && (_calendar.SelectedIndex > 0 || _category.SelectedIndex > 0))
                hasUnfiltered = CalendarProjection.Build(_sources, _plans, _categories, first, until).Any(InThisMonth);
        }
        CurrentMonthNotice = SelectMonthNotice(Mode, GuideNavigation, _monthSourceFailure, hasVisible, hasUnfiltered);
        _monthNotice.Visibility = CurrentMonthNotice == MonthNotice.None ? Visibility.Collapsed : Visibility.Visible;
        if (CurrentMonthNotice == MonthNotice.None) return;
        string next = L.T("MonthState." + CurrentMonthNotice);
        if (_monthNoticeText.Text != next)
        {
            _monthNoticeText.Text = next;
            if (UIElementAutomationPeer.FromElement(_monthNoticeText) is { } peer)
                peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        _monthNoticeAction.Content = L.T(CurrentMonthNotice switch
        {
            MonthNotice.Filtered => "MonthState.Reset", MonthNotice.SourceWarning => "MonthState.Sources", _ => "CalView.New"
        });
    }
}

