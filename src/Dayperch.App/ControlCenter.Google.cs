// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using Dayperch.Core;

namespace Dayperch.App;

public partial class ControlCenter
{
    private GoogleSyncEngine? _googleEngine;
    private GoogleOAuth? _googleAuth;
    private GoogleCalendarApi? _googleApi;
    private GoogleSyncWindow? _googleWindow;
    private GoogleSyncWindow? _googleDemoWindow;
    private (GoogleSyncEngine Engine, GoogleDemoApi Api)? _googleDemoSession;
    private string? _googleFolder;
    private LoadedSource? _googleOverlay;
    private bool _googleLoadFailed;

    internal void InitializeGooglePreview(string folder)
    {
        _googleApi?.Dispose();
        _googleApi = null;
        _googleAuth = null;
        _googleFolder = Path.Combine(folder, "google-test-sync");
        _googleLoadFailed = false;
        // At startup only read the local event cache/outbox. Do not load authorization or build a
        // transport until the user deliberately opens the developer-only panel.
        _googleEngine = new GoogleSyncEngine(_googleFolder);
        try { _googleEngine.Load(); }
        catch (GoogleSyncException) { _googleLoadFailed = true; }
        RefreshGoogleDeveloperMode();
    }

    private void OpenGooglePreview(object sender, RoutedEventArgs e)
    {
        if (!CanOpenGooglePreview || _googleEngine == null || _googleFolder == null || _app.ScreenPrivacy || TourActive) return;
        if (_googleWindow != null) { _googleWindow.Activate(); return; }
        _googleAuth ??= new GoogleOAuth(_googleFolder);
        _googleApi ??= new GoogleCalendarApi(_googleAuth.AccessTokenAsync);
        var window = new GoogleSyncWindow(_googleEngine, _googleAuth, _googleApi, RefreshGoogleOverlay, ShowGoogleDemo, _googleLoadFailed,
            () => CanOpenGooglePreview)
        { Owner = this };
        _googleWindow = window;
        window.Closed += (_, _) => _googleWindow = null;
        window.ShowDialog();
    }

    internal void ShowGoogleDemo()
    {
        if (!CanOpenGooglePreview || _googleFolder == null) return;
        if (_googleDemoWindow != null) { _googleDemoWindow.Activate(); return; }
        try
        {
            // The fictional provider never touches the live test calendar or its outbox.
            // Reopening a demo during this app session does not lose its progress.
            if (_googleDemoSession == null)
            {
                var engine = new GoogleSyncEngine(Path.Combine(_googleFolder, "demo", Guid.NewGuid().ToString("N")));
                engine.Load();
                var api = new GoogleDemoApi();
                var target = api.CreateTargetAsync(engine.PrepareTargetCreation(), CancellationToken.None).GetAwaiter().GetResult();
                engine.Bind(target);
                _googleDemoSession = (engine, api);
            }
            var session = _googleDemoSession.Value;
            var window = new GoogleSyncWindow(session.Engine, null, session.Api, () => { },
                developerModeEnabled: () => CanOpenGooglePreview) { Owner = _googleWindow ?? (Window)this };
            _googleDemoWindow = window;
            window.Closed += (_, _) => _googleDemoWindow = null;
            window.ShowDialog();
        }
        catch (GoogleSyncException)
        {
            MessageBox.Show(_googleWindow ?? (Window)this, L.T("Google.Storage"), L.T("Google.Title"));
        }
    }

    private bool CanOpenGooglePreview => _app.Saved.DeveloperModeEnabled && !_app.IsStopping;

    internal void RefreshGoogleDeveloperMode()
    {
        GooglePreviewButton.Visibility = CanOpenGooglePreview ? Visibility.Visible : Visibility.Collapsed;
        GooglePreviewButton.IsEnabled = CanOpenGooglePreview;
        _googleDemoWindow?.RefreshDeveloperMode();
        _googleWindow?.RefreshDeveloperMode();
        RefreshGoogleOverlay();
    }

    internal void StopGooglePreview()
    {
        _googleDemoWindow?.StopForAppExit();
        _googleWindow?.StopForAppExit();
        _googleApi?.Dispose();
    }

    private void RefreshGoogleOverlay()
    {
        if (_app.IsStopping || _googleEngine == null) return;
        var rows = CanOpenGooglePreview ? _googleEngine.Rows : _googleEngine.ConfirmedRows;
        _googleOverlay = BuildGoogleOverlay(_googleEngine.Target, rows, DateTime.Today, _googleEngine.ResolveEventColor,
            cachedOnly: !CanOpenGooglePreview);
        UpdateCalendars();
    }

    internal static LoadedSource? BuildGoogleOverlay(GoogleTarget? target, IReadOnlyList<GoogleSyncRow> rows, DateTime today,
        Func<GoogleSyncRow, string?>? eventColor = null, bool cachedOnly = false)
    {
        if (target == null || (cachedOnly && rows.Count == 0)) return null;
        // The cloud cache never enters the ICS vault or an ICS subscription/refresh queue.
        var events = rows.Select(row => (Row: row, Fields: row.Status is GoogleRowStatus.Conflict or GoogleRowStatus.PendingDelete
            ? row.Remote?.Fields : row.Local ?? row.Remote?.Fields))
            .Where(x => x.Fields != null && x.Fields.Start.Year is >= 1901 and <= 2100 && x.Fields.End.Year is >= 1901 and <= 2100
                && x.Fields.End - x.Fields.Start <= TimeSpan.FromDays(7))
            .Select(x =>
            {
                var fields = x.Fields!;
                var suffix = x.Row.Status switch
                {
                    GoogleRowStatus.PendingCreate or GoogleRowStatus.PendingEdit => L.T("Google.OverlayQueued"),
                    GoogleRowStatus.PendingDelete => L.T("Google.OverlayDelete"),
                    GoogleRowStatus.Conflict => L.T("Google.OverlayConflict"),
                    _ => ""
                };
                return new AgendaItem(fields.Title + suffix, "", DateTime.SpecifyKind(fields.Start.LocalDateTime, DateTimeKind.Unspecified),
                    DateTime.SpecifyKind(fields.End.LocalDateTime, DateTimeKind.Unspecified), false)
                { Uid = "dayperch-google/" + x.Row.Id, EventColorHex = eventColor?.Invoke(x.Row) };
            });
        var snapshot = LocalCalendar.FromTimedDisplay(events, today);
        byte[] key = SHA256.HashData(Encoding.UTF8.GetBytes("Dayperch.Google/" + target.Id));
        var source = new CalendarSource(new Guid(key.AsSpan(0, 16)), L.T(cachedOnly ? "Google.OverlayCached" : "Google.Overlay"), null, "", ColorHex: "#C35F4E");
        return new LoadedSource(source, snapshot);
    }
}
