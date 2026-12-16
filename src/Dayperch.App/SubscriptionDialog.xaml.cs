// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Dayperch.Core;

namespace Dayperch.App;

internal partial class SubscriptionDialog : Window
{
    private readonly LoadedSource? _prior;
    private readonly FeedClient _client;
    private readonly CancellationTokenSource _cancel = new();
    private string _provider = "Other";
    private LoadedSource? _tested;
    private int _inputVersion;
    private bool _manualName, _suggesting, _closed;
    internal LoadedSource? Candidate { get; private set; }

    internal SubscriptionDialog(FeedClient client, LoadedSource? prior)
    {
        _client = client;
        _prior = prior;
        InitializeComponent();
        TitleBar.Attach(this, ChromeRoot);
        MaxHeight = Math.Min(MaxHeight, SystemParameters.WorkArea.Height);
        MaxWidth = Math.Min(Width, SystemParameters.WorkArea.Width);
        if (prior != null)
        {
            Heading.Text = Title = L.T("Sync.ChangeTitle");
            DisplayName.Text = prior.Source.Name;
            Swatches.ColorHex = prior.Source.ColorHex;
        }
        Swatches.ColorChanged += (_, _) => UpdateSample();
        UpdateSample();
        var types = Providers.Children.OfType<RadioButton>().ToArray();
        foreach (var button in types) button.Checked += TypeChanged;
        types.Single(b => (string)b.Tag == (prior?.Source.Provider ?? "Google")).IsChecked = true;
        Loaded += (_, _) => { if (prior == null) Link.Focus(); else DisplayName.Focus(); };
        Closed += (_, _) =>
        {
            _closed = true;
            _cancel.Cancel();
            _tested = null;
            Link.Clear();
            _cancel.Dispose();
        };
    }

    private void TypeChanged(object sender, RoutedEventArgs e)
    {
        _provider = (string)((RadioButton)sender).Tag;
        Help.ToolTip = L.T("Subscribe.Help" + _provider) + "\n\n" + L.T("Subscribe.Privacy");
        AutomationProperties.SetHelpText(Link, (string)Help.ToolTip);
        KeepLink.Text = _prior == null ? L.T("Subscribe.Hint" + _provider) : L.T("Sync.Secret");
        if (!_manualName)
        {
            _suggesting = true;
            DisplayName.Text = L.T("Subscribe." + _provider);
            _suggesting = false;
        }
        InvalidateTest();
    }

    private void NameChanged(object sender, TextChangedEventArgs e)
    {
        if (!_suggesting) _manualName = true;
        if (Caption != null) Caption.Text = DisplayName.Text.Trim();
    }

    private void ResetColor(object sender, RoutedEventArgs e) => Swatches.ColorHex = null;

    private void UpdateSample()
    {
        if (Swatches.ColorHex is { } hex)
            Stripe.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        else Stripe.SetResourceReference(Border.BackgroundProperty, "Accent");
    }

    private void LinkChanged(object sender, RoutedEventArgs e)
    {
        if (_closed || KeepLink == null) return;
        using var value = Link.SecurePassword;
        KeepLink.Visibility = value.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        InvalidateTest();
    }

    private void InvalidateTest()
    {
        _inputVersion++;
        _tested = null;
        Status.Text = "";
    }

    private async void TestLink(object sender, RoutedEventArgs e) => await PrepareAsync(test: true);

    // Only changes to the request inputs invalidate a successful read. No write occurs here.
    internal async Task<LoadedSource?> PrepareAsync(bool test)
    {
        if (_closed || !Submit.IsEnabled) return null;
        var name = DisplayName.Text.Trim();
        if (name.Length is 0 or > 80 || name.Contains("://") || name.Any(char.IsControl))
        {
            Status.Text = L.T("Sync.NameError");
            DisplayName.Focus();
            return null;
        }
        int version = _inputVersion;
        var token = _cancel.Token;
        Submit.IsEnabled = Test.IsEnabled = Providers.IsEnabled = Link.IsEnabled = DisplayName.IsEnabled = false;
        try
        {
            string input = Link.Password;
            bool keep = _prior != null && input.Length == 0;
            var snapshot = _tested ?? (keep && _prior!.Source.Provider == _provider ? _prior : null);
            if (test || snapshot == null)
            {
                Status.Text = L.T("Sync.Checking");
                _tested = null;
                Uri uri;
                try { uri = FeedClient.Normalize(keep ? _prior!.Source.Feed!.Address : input); }
                catch (ArgumentException)
                {
                    Status.Text = L.T("Sync.LinkError");
                    return null;
                }
                var response = await _client.FetchAsync(uri, null, null, token);
                if (token.IsCancellationRequested || version != _inputVersion) return null;
                if (response.State != FeedState.Updated)
                {
                    Status.Text = response.State == FeedState.NotModified
                        ? L.T("Sync.Unexpected") : L.T("Sync." + response.State);
                    return null;
                }
                snapshot = await Task.Run(() => Subscription.Prepare(_prior, uri, name, response, DateTimeOffset.Now), token);
                if (token.IsCancellationRequested || version != _inputVersion) return null;
                _tested = snapshot;
            }

            if (_tested != null)
                Status.Text = snapshot.Calendar.Count == 0 ? L.T("Subscribe.Empty") : L.T("Subscribe.Ready", snapshot.Calendar.Count);
            var info = snapshot.Source.Feed! with { Revision = Guid.NewGuid() };
            return snapshot with { Source = snapshot.Source with
            {
                Name = name, Provider = _provider, ColorHex = Swatches.ColorHex, Feed = info
            } };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Neither parser errors nor network exceptions may echo user-provided URLs.
            if (!_closed && version == _inputVersion) Status.Text = L.T("Sync.Invalid");
            return null;
        }
        finally
        {
            if (!_closed)
                Submit.IsEnabled = Test.IsEnabled = Providers.IsEnabled = Link.IsEnabled = DisplayName.IsEnabled = true;
        }
    }

    private async void Connect(object sender, RoutedEventArgs e)
    {
        var candidate = await PrepareAsync(test: false);
        if (_closed || candidate == null) return;
        var preview = new ImportPreview(candidate, DateTime.Today, _prior != null) { Owner = this };
        if (preview.ShowDialog() != true || _closed) return;
        Candidate = candidate;
        DialogResult = true;
    }
}
