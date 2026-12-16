// SPDX-License-Identifier: Apache-2.0
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dayperch.Core;

namespace Dayperch.App;

internal sealed class FeedbackWindow : Window
{
    internal readonly ComboBox Kind = new();
    internal readonly TextBox Details = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 72, MaxLength = 4000, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    internal readonly TextBox Preview = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    internal readonly Button Copy = new() { MinHeight = 34, MinWidth = 110 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    internal static string Version => App.ProductDisplayVersion;

    internal FeedbackWindow()
    {
        Title = L.T("Feedback.Open");
        Width = Math.Min(540, SystemParameters.WorkArea.Width);
        Height = Math.Min(570, SystemParameters.WorkArea.Height);
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Background");
        SetResourceReference(ForegroundProperty, "Text");
        var form = new StackPanel { Margin = new Thickness(20) };
        var frame = new Grid();
        var caption = new WindowCaption();
        frame.RowDefinitions.Add(new() { Height = GridLength.Auto });
        frame.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        frame.RowDefinitions.Add(new() { Height = GridLength.Auto });
        frame.Children.Add(caption);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = form };
        Grid.SetRow(scroll, 1);
        frame.Children.Add(scroll);
        Content = frame;
        caption.Attach(this, frame);

        form.Children.Add(new TextBlock { Text = L.T("Feedback.Privacy"), TextWrapping = TextWrapping.Wrap });
        Kind.Items.Add(L.T("Feedback.Problem"));
        Kind.Items.Add(L.T("Feedback.Suggestion"));
        Kind.SelectedIndex = 0;
        Add("Feedback.Kind", Kind);
        Add("Feedback.Details", Details);
        Add("Feedback.Preview", Preview);
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var close = new Button { Content = L.T("Feedback.Close"), IsCancel = true, MinWidth = 84, Margin = new Thickness(8, 0, 0, 0) };
        Copy.Content = L.T("Feedback.Copy");
        Copy.SetResourceReference(StyleProperty, "Primary");
        Copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(Preview.Text); _status.Text = L.T("Feedback.Copied"); }
            catch (ExternalException) { _status.Text = L.T("Feedback.CopyFailure"); }
        };
        actions.Children.Add(Copy); actions.Children.Add(close);
        var footer = new StackPanel();
        _status.Margin = new Thickness(0, 0, 0, 6);
        footer.Children.Add(_status);
        footer.Children.Add(actions);
        var footerBorder = new Border { Child = footer };
        footerBorder.SetResourceReference(StyleProperty, "DialogFooter");
        AutomationProperties.SetAutomationId(footerBorder, "DialogActions");
        Grid.SetRow(footerBorder, 2);
        frame.Children.Add(footerBorder);
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        Kind.SelectionChanged += (_, _) => UpdatePreview();
        Details.TextChanged += (_, _) => UpdatePreview();
        UpdatePreview();

        void Add(string key, Control target)
        {
            var label = new Label { Content = L.T(key), Target = target, Margin = new Thickness(0, 10, 0, 0) };
            label.SetResourceReference(Control.ForegroundProperty, "Text");
            AutomationProperties.SetName(target, L.T(key));
            form.Children.Add(label); form.Children.Add(target);
        }
    }

    private void UpdatePreview()
    {
        _status.Text = "";
        var system = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ? "Windows 11" : "Windows 10";
        Preview.Text = L.T("Feedback.Report", Kind.Items[Kind.SelectedIndex < 0 ? 0 : Kind.SelectedIndex],
            Version, system, RuntimeInformation.OSArchitecture)
            + (string.IsNullOrWhiteSpace(Details.Text) ? "" : "\r\n\r\n" + Details.Text.Trim());
    }
}
