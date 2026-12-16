// SPDX-License-Identifier: Apache-2.0
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dayperch.Core;
using Microsoft.Win32;

namespace Dayperch.App;

internal partial class GoogleSyncWindow : Window
{
    private sealed record EventLine(GoogleSyncRow Row, string Label);
    private sealed record ColorChoice(string Caption, string? Id = null, string? Swatch = null);
    private readonly GoogleSyncEngine _engine;
    private readonly GoogleOAuth? _oauth;
    private readonly IGoogleCalendarApi _api;
    private readonly GoogleDemoApi? _demo;
    private readonly Action _updated;
    private readonly Action? _showDemo;
    private readonly Func<bool> _developerModeEnabled;
    private bool _closedByDeveloperMode;
    private readonly bool _loadFailed;
    private CancellationTokenSource? _operation;
    private bool _closeWhenFinished, _appExiting;
    private string? _editing;

    internal GoogleSyncWindow(GoogleSyncEngine engine, GoogleOAuth? oauth, IGoogleCalendarApi api, Action updated,
        Action? showDemo = null, bool loadFailed = false, Func<bool>? developerModeEnabled = null)
    {
        _engine = engine;
        _oauth = oauth;
        _api = api;
        _demo = api as GoogleDemoApi;
        _updated = updated;
        _showDemo = showDemo;
        _developerModeEnabled = developerModeEnabled ?? throw new ArgumentNullException(nameof(developerModeEnabled));
        _loadFailed = loadFailed;
        InitializeComponent();
        TitleBar.Attach(this, ChromeRoot);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        ResetForm();
        if (_demo != null)
        {
            Title = ModeTitle.Text = L.T("Google.Demo");
            ScopeNotice.Text = L.T("Google.DemoScope");
            LiveGate.Visibility = Visibility.Collapsed;
        }
        Loaded += (_, _) => RefreshDeveloperMode();
        Render();
        RefreshDeveloperMode();
        Say(_loadFailed ? "Google.Storage" : _oauth?.AuthorizationState.Phase == GoogleAuthorizationPhase.Failed ?
            "Google.Auth.Failed" : _oauth?.IsConnected == true ? (_engine.Target != null ? "Google.Ready" : "Google.Auth.CreateHint") :
            _demo == null ? "Google.Auth.StartHint" : "Google.Ready");
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.OriginalSource is DatePicker { IsDropDownOpen: true }) return;
            e.Handled = true;
            Close();
        };
    }

    private bool CurrentModeAllowed => !_closedByDeveloperMode && _developerModeEnabled();

    internal void RefreshDeveloperMode()
    {
        if (!CurrentModeAllowed && !_appExiting)
        {
            ChromeRoot.IsEnabled = false;
            ChromeRoot.Visibility = Visibility.Collapsed;
            // Retire an open panel immediately, even if a transport command is settling.
            // A confirmed response can still save its acknowledgement; cancellation
            // prevents additional requests and retains writes with an uncertain outcome.
            if (_operation != null)
            {
                _closedByDeveloperMode = true;
                _closeWhenFinished = true;
                _operation.Cancel();
            }
            else if (IsVisible)
            {
                _closedByDeveloperMode = true;
                Close();
            }
        }
        else if (!_appExiting)
        {
            ChromeRoot.Visibility = Visibility.Visible;
            ChromeRoot.IsEnabled = true;
        }
        RefreshButtons();
    }

    private bool _authorizationRejected;
    private bool RequiresReconnect => _oauth != null &&
        (_authorizationRejected || _engine.Health.LastFailure == GoogleFailure.Authorization);
    private bool Online => _demo != null || (_oauth?.IsConnected == true && !RequiresReconnect);
    private string StateOf(GoogleRowStatus status) => L.T("Google.Row." + status);
    private static string Format(GoogleEventFields? fields)
    {
        if (fields == null) return L.T("Google.NoDetails");
        string start = fields.Start.LocalDateTime.ToString("G", L.Culture);
        string end = fields.End.LocalDateTime.ToString("G", L.Culture);
        return $"{fields.Title} · {start} – {end}";
    }

    private void Say(string key, params object[] values) => Status.Text = L.T(key, values);

    private void Render()
    {
        string? selected = (Events.SelectedItem as EventLine)?.Row.Id;
        var items = _engine.Rows.OrderBy(row => (row.Local ?? row.Remote?.Fields)?.Start ?? DateTimeOffset.MaxValue)
            .Select(row => new EventLine(row, $"{StateOf(row.Status)}  ·  {Format(row.Local ?? row.Remote?.Fields)}")).ToArray();
        var health = _engine.Health;
        SyncHealth.Text = L.T("Google.Health",
            health.LastSuccess?.LocalDateTime.ToString("G", L.Culture) ?? L.T("Google.Never"),
            items.Count(x => IsQueued(x.Row)),
            items.Count(x => x.Row.Failure != null),
            items.Count(x => x.Row.Status == GoogleRowStatus.Conflict));
        if (health.LastFailure is { } failure) SyncHealth.Text += " " + L.T("Google.Fail." + failure);
        Events.ItemsSource = items;
        Events.SelectedItem = items.FirstOrDefault(line => line.Row.Id == selected);
        LoadColorChoices();
        RefreshButtons();
    }

    private void LoadColorChoices(bool reset = false)
    {
        if (EventLabelChoice == null || ColorBoundary == null) return;
        var selected = reset ? null : EventLabelChoice.SelectedItem as ColorChoice;
        var colors = _engine.Colors;
        var check = _engine.LabelCheck;
        var choices = new System.Collections.Generic.List<ColorChoice> { new(L.T("Google.Color.Keep")) };
        bool available = Online && CurrentModeAllowed && _engine.Target != null && colors != null && check.CanAssign;
        EventLabelChoice.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        if (available)
        {
            choices.Add(new(L.T("Google.Color.Clear"), ""));
            choices.AddRange(colors!.Labels.OrderBy(label => label.Name ?? "", StringComparer.CurrentCulture)
                .Select((label, index) => new ColorChoice(string.IsNullOrWhiteSpace(label.Name)
                    ? $"{L.T("Google.Color.Title")} {index + 1}" : label.Name, label.Id, label.BackgroundColor)));
        }
        EventLabelChoice.ItemsSource = choices;
        EventLabelChoice.SelectedItem = selected == null ? choices[0] :
            choices.FirstOrDefault(x => x.Id == selected.Id) ?? choices[0];
        ColorBoundary.Text = L.T(available ? "Google.Color.Boundary" : LabelStatusText(check));
        if (check.LegacyPaletteFailure != null && check.CanAssign)
            ColorBoundary.Text += " " + L.T("Google.Label.LegacyUnavailable");
    }

    internal static string LabelStatusText(GoogleLabelCheck check) => check.Access switch
    {
        GoogleLabelAccess.NotChecked => "Google.Label.NotChecked",
        GoogleLabelAccess.MetadataUnavailable when check.Failure == GoogleFailure.Authorization => "Google.Label.Authorization",
        GoogleLabelAccess.MetadataUnavailable when check.Failure is GoogleFailure.Denied or GoogleFailure.Missing => "Google.Label.MetadataDenied",
        GoogleLabelAccess.MetadataUnavailable => "Google.Label.MetadataUnavailable",
        GoogleLabelAccess.MetadataInvalid => "Google.Label.MetadataInvalid",
        GoogleLabelAccess.RoleUnavailable when check.Failure == GoogleFailure.Authorization => "Google.Label.Authorization",
        GoogleLabelAccess.RoleUnavailable when check.Failure is GoogleFailure.Denied or GoogleFailure.Missing => "Google.Label.RoleDenied",
        GoogleLabelAccess.RoleUnavailable => "Google.Label.RoleUnavailable",
        GoogleLabelAccess.ReadOnly => "Google.Label.ReadOnly",
        GoogleLabelAccess.ExistingOnly => "Google.Label.ExistingOnly",
        GoogleLabelAccess.NoStrongValidator => "Google.Label.NoStrongValidator",
        GoogleLabelAccess.AtCapacity => "Google.Label.AtCapacity",
        _ => "Google.Color.Boundary"
    };

    private void RefreshConnectionBanner()
    {
        if (ConnectionBanner == null || ConnectionHeading == null || ConnectionDetail == null) return;
        if (_oauth == null || _demo != null)
        {
            ConnectionBanner.Visibility = Visibility.Collapsed;
            return;
        }
        ConnectionBanner.Visibility = Visibility.Visible;
        var state = _oauth.AuthorizationState;
        var (title, detail) = DescribeConnection(state, _oauth.IsConnected, _engine.Target != null,
            _engine.PendingCalendarMarker != null, _loadFailed, RequiresReconnect);
        ConnectionHeading.Text = L.T(title);
        ConnectionDetail.Text = L.T(detail);
    }

    internal static (string Title, string Detail) DescribeConnection(GoogleAuthorizationState state, bool saved,
        bool target, bool pendingTarget, bool unavailable = false, bool requiresReconnect = false)
    {
        const string prefix = "Google.Auth.";
        string Reason(GoogleFailure? failure) => failure switch
        {
            GoogleFailure.Offline => "OfflineHint",
            GoogleFailure.Unavailable or GoogleFailure.RateLimited => "UnavailableHint",
            GoogleFailure.Denied => "DeniedHint",
            GoogleFailure.Storage => "StorageHint",
            GoogleFailure.Authorization => "AuthorizationHint",
            GoogleFailure.Invalid => "InvalidHint",
            _ => "RetryHint"
        };
        var (heading, hint) = state.Phase switch
        {
            GoogleAuthorizationPhase.WaitingForBrowser => ("Waiting", "WaitingHint"),
            GoogleAuthorizationPhase.Exchanging => ("Exchanging", "ExchangingHint"),
            GoogleAuthorizationPhase.Failed => (saved ? "ReconnectFailed" : "Failed", Reason(state.Failure)),
            GoogleAuthorizationPhase.Cancelled => (saved ? "ReconnectCancelled" : "Cancelled", "RetryHint"),
            _ when requiresReconnect => ("Expired", "ReconnectRequired"),
            _ when !saved => ("NotSaved", "StartHint"),
            _ when unavailable => ("Saved", "StorageHint"),
            _ when target => ("Bound", "SyncHint"),
            _ when pendingTarget => ("Saved", "RecoverHint"),
            _ => ("Saved", "CreateHint")
        };
        return (prefix + heading, prefix + hint);
    }

    private void GateChanged(object sender, RoutedEventArgs e) => RefreshButtons();
    private void SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshButtons();

    private void RefreshButtons()
    {
        if (TargetLabel == null || Events == null || SaveButton == null || Status == null) return;
        RefreshConnectionBanner();
        bool idle = _operation == null;
        bool allowed = CurrentModeAllowed;
        bool writable = allowed && !_loadFailed && _engine.Writable;
        bool testGate = TestAccount.IsChecked == true;
        bool hasTarget = _engine.Target != null;
        TargetLabel.Text = hasTarget
            ? L.T("Google.Target", _engine.Target!.Name) : L.T("Google.NoTarget");
        SignInButton.IsEnabled = idle && writable && testGate && _oauth != null;
        DisconnectButton.IsEnabled = idle && allowed && _oauth?.IsConnected == true;
        SignInButton.Content = L.T(RequiresReconnect ? "Google.ReconnectExplicit" : "Google.Connect");
        ReadOnlyButton.IsEnabled = idle && writable && Online && hasTarget;
        CreateButton.Visibility = CurrentModeAllowed ? Visibility.Visible : Visibility.Collapsed;
        CreateButton.IsEnabled = CurrentModeAllowed && idle && writable && testGate && Online && !hasTarget && _engine.PendingCalendarMarker == null;
        DemoButton.Visibility = _demo == null && CurrentModeAllowed && _showDemo != null ? Visibility.Visible : Visibility.Collapsed;
        DemoButton.IsEnabled = idle && DemoButton.Visibility == Visibility.Visible;
        RecoverBox.Visibility = CurrentModeAllowed && writable && !hasTarget && _engine.PendingCalendarMarker != null ? Visibility.Visible : Visibility.Collapsed;
        if (_engine.PendingCalendarMarker is { } marker) RecoveryHelp.Text = L.T("Google.Recovery", marker);
        RecoverButton.IsEnabled = CurrentModeAllowed && idle && testGate && Online && writable;
        SyncButton.IsEnabled = idle && writable && Online && hasTarget;
        EditorPanel.IsEnabled = idle && writable && hasTarget;
        SaveButton.IsEnabled = ResetButton.IsEnabled = EditorPanel.IsEnabled;
        CancelWorkButton.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        var row = (Events.SelectedItem as EventLine)?.Row;
        LocalButton.IsEnabled = idle && writable && row != null && _engine.CanKeepLocal(row);
        RetryRowButton.IsEnabled = idle && writable && Online && hasTarget && row != null && IsQueued(row);
        bool conflict = row?.Status == GoogleRowStatus.Conflict;
        ConflictPanel.Visibility = conflict ? Visibility.Visible : Visibility.Collapsed;
        Versions.Text = conflict && row != null ? L.T("Google.Versions", Format(row.Local), Format(row.Remote?.Fields)) : "";
        RowFailure.Text = !conflict && row?.Failure is { } failure ? L.T("Google.Fail." + failure) : "";
        RowFailure.Visibility = RowFailure.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var editable = row?.Status is GoogleRowStatus.Synced or GoogleRowStatus.PendingCreate or GoogleRowStatus.PendingEdit;
        EditButton.IsEnabled = DeleteButton.IsEnabled = idle && writable && editable;
        RemoteButton.IsEnabled = idle && writable && row?.Status == GoogleRowStatus.Conflict;
        DropLabelButton.Visibility = row?.PendingEventLabelId != null &&
            row.Status is GoogleRowStatus.PendingCreate or GoogleRowStatus.PendingEdit ? Visibility.Visible : Visibility.Collapsed;
        DropLabelButton.IsEnabled = idle && writable && DropLabelButton.Visibility == Visibility.Visible;
        DemoPhoneButton.Visibility = _demo != null && CurrentModeAllowed ? Visibility.Visible : Visibility.Collapsed;
        DemoPhoneButton.IsEnabled = idle && DemoPhoneButton.Visibility == Visibility.Visible &&
            row?.Remote is { Editable: true, Fields: not null };
    }

    private async Task RunAsync(string status, Func<CancellationToken, Task> operation)
    {
        if (_operation != null || !CurrentModeAllowed) return;
        using var cts = new CancellationTokenSource();
        _operation = cts;
        Say(status);
        RefreshButtons();
        try { await operation(cts.Token); }
        catch (OperationCanceledException) { if (!_appExiting) Say("Google.Cancelled"); }
        catch (ObjectDisposedException) when (_appExiting) { }
        catch (GoogleSyncException error)
        {
            if (_oauth != null && error.Kind == GoogleFailure.Authorization) _authorizationRejected = true;
            Say("Google.Fail." + error.Kind);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        { Say("Google.Storage"); }
        finally
        {
            _operation = null;
            if (!_appExiting)
            {
                Render();
                _updated();
                if (_closeWhenFinished) Close();
            }
        }
    }

    private async void Connect(object sender, RoutedEventArgs e)
    {
        if (!CurrentModeAllowed || _operation != null || _oauth == null || TestAccount.IsChecked != true) return;
        var picked = new OpenFileDialog
        {
            Title = L.T("Google.ChooseOAuth"), Filter = "Google OAuth Desktop JSON (*.json)|*.json",
            CheckFileExists = true, Multiselect = false, RestoreDirectory = true
        };
        if (picked.ShowDialog(this) != true) return;
        await RunAsync("Google.SigningIn", async token =>
        {
            await _oauth.AuthorizeAsync(picked.FileName, token, () =>
            {
                if (Dispatcher.HasShutdownStarted) return;
                _ = Dispatcher.InvokeAsync(() =>
                {
                    if (!_appExiting && _operation?.Token == token) RefreshConnectionBanner();
                });
            }, async (candidateAccess, ct) =>
            {
                using var candidate = new GoogleCalendarApi(_ => Task.FromResult(candidateAccess));
                await _engine.VerifyReconnectBindingAsync(candidate, ct).ConfigureAwait(false);
            });
            _engine.AcknowledgeReconnected();
            _authorizationRejected = false;
            Say("Google.Connected");
        });
    }

    private void Disconnect(object sender, RoutedEventArgs e)
    {
        if (!CurrentModeAllowed || _operation != null || _oauth == null || MessageBox.Show(this, L.T("Google.DisconnectPrompt"), Title,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        ApplyLocal(() => _oauth.Disconnect(), "Google.Disconnected");
    }

    private async void CreateTarget(object sender, RoutedEventArgs e)
    {
        if (!CurrentModeAllowed || _operation != null || TestAccount.IsChecked != true || !Online || _engine.Target != null || _engine.PendingCalendarMarker != null ||
            MessageBox.Show(this, L.T("Google.CreatePrompt", GoogleProtocol.TestCalendarName), Title,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await RunAsync("Google.Creating", async token =>
        {
            string marker = _engine.PrepareTargetCreation();
            var target = await _api.CreateTargetAsync(marker, token);
            token.ThrowIfCancellationRequested();
            if (!CurrentModeAllowed) return;
            _engine.Bind(target);
            Say("Google.TargetCreated");
        });
    }

    private async void RecoverTarget(object sender, RoutedEventArgs e)
    {
        if (!CurrentModeAllowed || _engine.PendingCalendarMarker is not { } marker || TestAccount.IsChecked != true || !Online) return;
        string id = CalendarIdBox.Text.Trim();
        if (id.Length == 0) { Say("Google.InvalidId"); return; }
        await RunAsync("Google.Recovering", async token =>
        {
            var target = await _api.RecoverTargetAsync(id, marker, token);
            token.ThrowIfCancellationRequested();
            if (!CurrentModeAllowed) return;
            _engine.Bind(target);
            CalendarIdBox.Clear();
            Say("Google.TargetCreated");
        });
    }

    private async void PullOnly(object sender, RoutedEventArgs e)
    {
        if (!CurrentModeAllowed || !Online || _engine.Target == null) return;
        await RunAsync("Google.Syncing", async token =>
        {
            await _engine.SyncAsync(_api, token, readOnly: true);
            Say("Google.PulledOnly");
        });
    }

    private async void Sync(object sender, RoutedEventArgs e)
    {
        if (!CurrentModeAllowed || !Online || _engine.Target == null) return;
        await RunAsync("Google.Syncing", async token =>
        {
            var result = await _engine.SyncAsync(_api, token, allowLabelDefinitions: false);
            if (result.HeldLabelCount == 0) Say("Google.Synced", result.PushCount, result.ConflictCount);
            else Say("Google.SyncHeldLabels", result.PushCount, result.ConflictCount, result.HeldLabelCount);
        });
    }

    private void AddWindowStart(DateTime start, DateTime end)
    {
        StartDate.SelectedDate = start.Date; EndDate.SelectedDate = end.Date;
        StartClock.Text = start.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        EndClock.Text = end.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private void ResetForm()
    {
        _editing = null;
        EventTitle.Clear();
        FormTitle.Text = L.T("Google.NewEvent");
        LoadColorChoices(reset: true);
        var start = DateTime.Now.Date.AddHours(DateTime.Now.Hour + 1);
        AddWindowStart(start, start.AddHours(1));
    }

    private void Reset(object sender, RoutedEventArgs e) { if (CurrentModeAllowed && _operation == null) ResetForm(); }

    private static bool TryLocal(DateTime? day, string clock, out DateTimeOffset timestamp)
    {
        timestamp = default;
        if (day is not { Year: >= 1901 and <= 2100 } date || !TimeOnly.TryParseExact(clock.Trim(),
            ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return false;
        var wall = date.Date + time.ToTimeSpan();
        if (TimeZoneInfo.Local.IsAmbiguousTime(wall) || TimeZoneInfo.Local.IsInvalidTime(wall)) return false;
        timestamp = new DateTimeOffset(wall, TimeZoneInfo.Local.GetUtcOffset(wall));
        return true;
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        if (!CurrentModeAllowed || _operation != null) return;
        string text = EventTitle.Text.Trim();
        if (text.Length is < 1 or > 180 || text.Any(char.IsControl)) { Say("Google.BadTitle"); return; }
        if (!TryLocal(StartDate.SelectedDate, StartClock.Text, out var start) ||
            !TryLocal(EndDate.SelectedDate, EndClock.Text, out var end) || start >= end || end - start > TimeSpan.FromDays(7))
        { Say("Google.BadTime"); return; }
        var color = EventLabelChoice.SelectedItem as ColorChoice;
        string? labelId = color?.Id;
        if (labelId != null && (!Online || !_engine.LabelCheck.CanAssign || _engine.Target == null ||
            (labelId.Length > 0 && _engine.Colors?.Labels.Any(label => label.Id == labelId) != true)))
        {
            Say("Google.Label.NotChecked");
            return;
        }
        ApplyLocal(() =>
        {
            var fields = new GoogleEventFields(text, start, end);
            if (_editing is { } id) _engine.Edit(id, fields, labelId);
            else _ = _engine.Add(fields, labelId);
            ResetForm();
        }, "Google.SavedLocal");
    }

    private void Edit(object sender, RoutedEventArgs e)
    {
        if (!CurrentModeAllowed || _operation != null || Events.SelectedItem is not EventLine line || (line.Row.Local ?? line.Row.Remote?.Fields) is not { } fields) return;
        _editing = line.Row.Id;
        LoadColorChoices(reset: true);
        FormTitle.Text = L.T("Google.Editing");
        EventTitle.Text = fields.Title;
        AddWindowStart(fields.Start.LocalDateTime, fields.End.LocalDateTime);
        EventTitle.BringIntoView();
        EventTitle.Focus();
    }

    private void Delete(object sender, RoutedEventArgs e)
    {
        if (!CurrentModeAllowed || _operation != null || Events.SelectedItem is not EventLine line || MessageBox.Show(this,
            L.T("Google.DeletePrompt", (line.Row.Local ?? line.Row.Remote?.Fields)?.Title ?? ""),
            Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        ApplyLocal(() =>
        {
            _engine.Delete(line.Row.Id);
            if (_editing == line.Row.Id) ResetForm();
        }, "Google.DeleteQueued");
    }

    private static bool IsQueued(GoogleSyncRow row) => row.Status is GoogleRowStatus.PendingCreate
        or GoogleRowStatus.PendingEdit or GoogleRowStatus.PendingDelete;

    private async void RetryRow(object sender, RoutedEventArgs e)
    {
        if (!CurrentModeAllowed || !Online || Events.SelectedItem is not EventLine line || !IsQueued(line.Row)) return;
        await RunAsync("Google.Syncing", async token =>
        {
            var r = await _engine.SyncAsync(_api, token, onlyId: line.Row.Id, allowLabelDefinitions: false);
            Say(r.HeldLabelCount == 0 ? "Google.Synced" : "Google.SyncHeldLabels",
                r.PushCount, r.ConflictCount, r.HeldLabelCount);
        });
    }

    private void KeepLocal(object sender, RoutedEventArgs e)
    {
        if (!CurrentModeAllowed || _operation != null || Events.SelectedItem is not EventLine line ||
            !_engine.CanKeepLocal(line.Row) || MessageBox.Show(this, L.T("Google.KeepLocalPrompt"), Title,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        ApplyLocal(() => _engine.KeepLocal(line.Row), "Google.LocalQueued");
    }

    private void AcceptRemote(object sender, RoutedEventArgs e)
    {
        if (!CurrentModeAllowed || _operation != null || Events.SelectedItem is not EventLine line || MessageBox.Show(this, L.T("Google.AcceptRemotePrompt"),
            Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        ApplyLocal(() => { _engine.UseReviewedRemote(line.Row); if (_editing == line.Row.Id) ResetForm(); }, "Google.RemoteKept");
    }

    private void DropQueuedLabel(object sender, RoutedEventArgs e)
    {
        if (!CurrentModeAllowed || _operation != null || Events.SelectedItem is not EventLine line ||
            line.Row.PendingEventLabelId == null || line.Row.Status is not (GoogleRowStatus.PendingCreate or GoogleRowStatus.PendingEdit)) return;
        ApplyLocal(() =>
        {
            _engine.SetEventLabel(line.Row.Id, null);
            LoadColorChoices(reset: true);
        }, "Google.Color.Dropped");
    }

    private void SimulatePhone(object sender, RoutedEventArgs e)
    {
        if (_demo == null || !CurrentModeAllowed || _operation != null || Events.SelectedItem is not EventLine { Row.Remote: { } remote }) return;
        ApplyLocal(() => _demo.MoveFromPhone(remote.Id), "Google.DemoPhoneDone");
    }

    private void OpenDemo(object sender, RoutedEventArgs e)
    {
        if (_demo == null && CurrentModeAllowed && _operation == null) _showDemo?.Invoke();
    }

    private void ApplyLocal(Action operation, string success)
    {
        if (!CurrentModeAllowed || _operation != null) return;
        try { operation(); Say(success); }
        catch (GoogleSyncException error)
        {
            if (_oauth != null && error.Kind == GoogleFailure.Authorization) _authorizationRejected = true;
            Say("Google.Fail." + error.Kind);
        }
        catch (Exception error) when (error is IOException or SecurityException or UnauthorizedAccessException)
        { Say("Google.Storage"); }
        Render();
        _updated();
    }

    private void CancelWork(object sender, RoutedEventArgs e) => _operation?.Cancel();

    internal void StopForAppExit()
    {
        _appExiting = true;
        _operation?.Cancel();
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_appExiting && _operation != null)
        {
            _closeWhenFinished = true;
            _operation.Cancel();
            e.Cancel = true;
        }
        base.OnClosing(e);
    }
}
