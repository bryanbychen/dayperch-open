// SPDX-License-Identifier: Apache-2.0
using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Dayperch.Core;

namespace Dayperch.App;

// A normal editable WPF TextBox with an optional second path for quick clock entry.
internal sealed class ClockInput : TextBox
{
    internal const int QuickMinuteStep = CalendarTimeGridLayout.SnapMinutes;
    private static readonly string[] Formats = ["H:mm", "HH:mm"];
    private sealed record ClockOption(int Value, string Caption);
    private Button? _open, _apply, _cancel;
    private ComboBox? _hours, _minutes;
    private Popup? _popup;
    private FrameworkElement? _panel;
    private bool _returnFocus;

    public ClockInput()
    {
        SetResourceReference(StyleProperty, "EditableClock");
        TypographyPolicy.UseAlignedNumbers(this);
        Unloaded += (_, _) => Dismiss(false);
        IsVisibleChanged += (_, e) => { if (e.NewValue is false) Dismiss(false); };
    }

    public override void OnApplyTemplate()
    {
        DisconnectTemplate();
        base.OnApplyTemplate();
        _open = GetTemplateChild("PART_ClockButton") as Button;
        _panel = GetTemplateChild("PART_ClockPanel") as FrameworkElement;
        _popup = GetTemplateChild("PART_ClockPopup") as Popup;
        _hours = GetTemplateChild("PART_Hours") as ComboBox;
        _minutes = GetTemplateChild("PART_Minutes") as ComboBox;
        _apply = GetTemplateChild("PART_ClockApply") as Button;
        _cancel = GetTemplateChild("PART_ClockCancel") as Button;
        if (_open != null) _open.Click += OpenClicked;
        if (_apply != null) _apply.Click += ApplyClicked;
        if (_cancel != null) _cancel.Click += CancelClicked;
        if (_panel != null) _panel.PreviewKeyDown += PanelKeys;
        if (_popup != null) { _popup.Opened += PopupOpened; _popup.Closed += PopupClosed; }
    }

    private void DisconnectTemplate()
    {
        Dismiss(false);
        if (_open != null) _open.Click -= OpenClicked;
        if (_apply != null) _apply.Click -= ApplyClicked;
        if (_cancel != null) _cancel.Click -= CancelClicked;
        if (_panel != null) _panel.PreviewKeyDown -= PanelKeys;
        if (_popup != null) { _popup.Opened -= PopupOpened; _popup.Closed -= PopupClosed; }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F4 || (e.Key == Key.System && e.SystemKey == Key.Down))
        {
            if (IsEnabled && !IsReadOnly)
            {
                if (_popup?.IsOpen == true) Dismiss(true);
                else OpenPicker();
                e.Handled = true;
            }
        }
        if (!e.Handled) base.OnPreviewKeyDown(e);
    }

    internal static bool TryReadClock(string text, out TimeSpan result)
    {
        var normalized = new string(text.Trim().Select(c => c switch
        {
            '：' => ':',
            >= '０' and <= '９' => (char)('0' + c - '０'),
            _ => c
        }).ToArray());
        bool valid = TimeOnly.TryParseExact(normalized, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value);
        result = value.ToTimeSpan();
        return valid;
    }

    internal static int[] MinuteChoices(int exact) => Enumerable.Range(0, 60 / QuickMinuteStep)
        .Select(x => x * QuickMinuteStep).Append(Math.Clamp(exact, 0, 59)).Distinct().Order().ToArray();

    internal void LoadChoices()
    {
        if (_hours == null || _minutes == null) return;
        var selected = TryReadClock(Text, out var value) ? value : TimeSpan.FromHours(9);
        _hours.ItemsSource = Enumerable.Range(0, 24).Select(Option).ToArray();
        _minutes.ItemsSource = MinuteChoices(selected.Minutes).Select(Option).ToArray();
        _hours.SelectedValue = selected.Hours;
        _minutes.SelectedValue = selected.Minutes;
    }

    internal bool CommitChoices()
    {
        if (IsReadOnly || !IsEnabled || _hours?.SelectedValue is not int hour || _minutes?.SelectedValue is not int minute)
            return false;
        SetCurrentValue(TextProperty, new TimeSpan(hour, minute, 0).ToString(@"hh\:mm", CultureInfo.InvariantCulture));
        Dismiss(true);
        return true;
    }

    private static ClockOption Option(int n) => new(n, n.ToString("00", L.Culture));
    private void OpenClicked(object sender, RoutedEventArgs e) => OpenPicker();
    private void ApplyClicked(object sender, RoutedEventArgs e) => CommitChoices();
    private void CancelClicked(object sender, RoutedEventArgs e) => Dismiss(true);

    private void OpenPicker()
    {
        if (IsReadOnly || !IsEnabled || _popup == null) return;
        LoadChoices();
        _returnFocus = false;
        _popup.IsOpen = true;
    }

    private void PopupOpened(object? sender, EventArgs e) => _hours?.Focus();

    private void Dismiss(bool returnFocus)
    {
        _returnFocus = returnFocus;
        if (_popup?.IsOpen == true) _popup.IsOpen = false;
    }

    private void PopupClosed(object? sender, EventArgs e)
    {
        if (_returnFocus && IsVisible && IsEnabled) Focus();
        _returnFocus = false;
    }

    private void PanelKeys(object sender, KeyEventArgs e)
    {
        // Let each native ComboBox commit/cancel its own nested dropdown first.
        if (_hours?.IsDropDownOpen == true || _minutes?.IsDropDownOpen == true) return;
        if (e.Key == Key.Escape) { Dismiss(true); e.Handled = true; }
        else if (e.Key == Key.Enter && e.OriginalSource is not Button && CommitChoices()) e.Handled = true;
    }
}
