// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Dayperch.Core;

namespace Dayperch.App;

internal static class GoogleUiChecks
{
    internal static void Run(string root, Action<bool, string> require, Action<FrameworkElement, int, int, string> capture)
    {
        // Run the real WPF UI against an in-memory fictional Google Calendar provider.
        var engine = new GoogleSyncEngine(Path.Combine(root, "google-ui-fixture"));
        engine.Load();
        var api = new GoogleDemoApi();
        var target = api.CreateTargetAsync(engine.PrepareTargetCreation(), CancellationToken.None).GetAwaiter().GetResult();
        engine.Bind(target);
        int refreshes = 0;
        bool developerEnabled = true;
        var window = new GoogleSyncWindow(engine, null, api, () => refreshes++,
            developerModeEnabled: () => developerEnabled);
        require(window.LiveGate.Visibility == Visibility.Collapsed && window.DemoPhoneButton.Visibility == Visibility.Visible &&
            window.ScopeNotice.Text == L.T("Google.DemoScope"), "the offline Google demonstration never presents a live authorization gate");
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click(window.SyncButton);
        require(engine.Rows.Count == 1 && refreshes == 1 && window.Events.Items.Count == 1,
            "the Google test window pulls a fictional event through the sync button");
        require(window.EventLabelChoice.Items.Count == 4 &&
            engine.ResolveEventColor(engine.Rows.Single()) == "#3C83A6",
            "the offline Google editor offers two existing labels, keep and clear; projection uses the pulled label");
        window.EventLabelChoice.SelectedIndex = window.EventLabelChoice.Items.Count - 1;

        var day = DateTime.Today.AddDays(2);
        window.EventTitle.Text = "Fictional roadmap review";
        window.StartDate.SelectedDate = window.EndDate.SelectedDate = day;
        window.StartClock.Text = "13:00:17";
        window.EndClock.Text = "14:00:19";
        Click(window.SaveButton);
        var draft = engine.Rows.Single(row => row.Local?.Title == "Fictional roadmap review");
        require(draft.Status == GoogleRowStatus.PendingCreate && draft.PendingLabelDefinition == null && draft.PendingEventLabelId != null &&
            engine.Colors!.Labels.Any(label => label.Id == draft.PendingEventLabelId && label.BackgroundColor == engine.ResolveEventColor(draft)) && api.ReadAsync(target, draft.Id, CancellationToken.None).GetAwaiter().GetResult() == null,
            "the Windows Google editor saves the event and existing label locally without sending either");
        require(draft.Local?.Start.Second == 17 && draft.Local?.End.Second == 19 &&
            window.StartClock.Width >= 100 && window.EndClock.Width >= 100 && window.StartClock.MaxLength == 8 &&
            window.EndClock.MaxLength == 8 && Grid.GetRow(window.ConnectionBanner) < Grid.GetRow(window.DialogActions),
            "Google window accepts the complete HH:mm:ss input, preserves entered seconds, and keeps connection and action footer outside the editor scroll area");
        require(window.ConflictPanel.Visibility == Visibility.Collapsed, "Google window hides version choices when no conflict row is selected");
        var preview = ControlCenter.BuildGoogleOverlay(target, engine.Rows, DateTime.Today);
        require(preview?.Source is { Path: null, Feed: null } && preview.Calendar.ForDay(day).Single().Title.EndsWith(L.T("Google.OverlayQueued"), StringComparison.Ordinal),
            "the desktop projection labels a queued event and never creates an ICS path or subscription");

        Click(window.SyncButton);
        var remote = engine.Rows.Single(row => row.Id == draft.Id).Remote!;
        var synced = engine.Rows.Single(row => row.Id == draft.Id);
        require(remote.Fields?.Title == "Fictional roadmap review" && synced.Status == GoogleRowStatus.Synced &&
            remote.EventLabelId == draft.PendingEventLabelId && engine.ResolveEventColor(synced) == engine.ResolveEventColor(draft),
            "clicking sync round-trips the new event and existing label with the fictional provider");
        window.EventLabelChoice.SelectedIndex = window.EventLabelChoice.Items.Count - 1;
        capture(window.ChromeRoot, 790, 820, "google-calendar-labels-offline-demo.png");
        window.Events.SelectedIndex = window.Events.Items.Count - 1;
        Click(window.DemoPhoneButton);
        Click(window.SyncButton);
        var moved = engine.Rows.Single(row => row.Id == draft.Id).Remote!;
        require(moved.Fields?.Start == remote.Fields!.Start.AddMinutes(30),
            "the simulated phone button changes the provider and sync pulls it back into the Windows window");
        require(ControlCenter.BuildGoogleOverlay(target, engine.Rows, DateTime.Today)?.Calendar.ForDay(day).Single().Start.Hour == 13 &&
            ControlCenter.BuildGoogleOverlay(target, engine.Rows, DateTime.Today)?.Calendar.ForDay(day).Single().Start.Minute == 30,
            "the desktop projection shows the pulled remote time in local time");

        var alreadyMoved = engine.Rows.Single(row => row.Id == draft.Id);
        engine.Edit(draft.Id, alreadyMoved.Remote!.Fields! with { Title = "Fictional local conflict" });
        window.Events.SelectedIndex = window.Events.Items.Count - 1;
        Click(window.DemoPhoneButton);
        Click(window.SyncButton);
        window.Events.SelectedIndex = -1;
        require(window.ConflictPanel.Visibility == Visibility.Collapsed,
            "unselected Google conflict leaves the version choices hidden");
        window.Events.SelectedIndex = window.Events.Items.Count - 1;
        require(engine.Rows.Any(row => row.Id == draft.Id && row.Status == GoogleRowStatus.Conflict) &&
            window.ConflictPanel.Visibility == Visibility.Visible && window.Versions.Text.Contains("Fictional local conflict", StringComparison.Ordinal),
            "selecting the fictional Google conflict reveals both versions and explicit actions");
        engine.UseReviewedRemote(engine.Rows.Single(row => row.Id == draft.Id));
        window.EventLabelChoice.SelectedIndex = 0;
        engine.Delete(draft.Id);
        require(engine.Rows.Single(row => row.Id == draft.Id).Status == GoogleRowStatus.PendingDelete &&
            ControlCenter.BuildGoogleOverlay(target, engine.Rows, DateTime.Today)?.Calendar.ForDay(day).Single().Title
                .EndsWith(L.T("Google.OverlayDelete"), StringComparison.Ordinal) == true, "queued removal is marked before the Google change");
        Click(window.SyncButton);
        require(engine.Rows.All(row => row.Id != draft.Id) && ControlCenter.BuildGoogleOverlay(target, engine.Rows, DateTime.Today)?.Calendar.ForDay(day).Count == 0,
            "successful sync removes the fictional event and its desktop projection");

        var fresh = new GoogleSyncEngine(Path.Combine(root, "google-ui-not-authorized"));
        fresh.Load();
        var oauth = new GoogleOAuth(Path.Combine(root, "google-ui-no-token"));
        int tokenRequests = 0;
        using var neverCalled = new GoogleCalendarApi(_ =>
        {
            tokenRequests++;
            throw new InvalidOperationException("No real Google HTTP in the UI check");
        });
        int demoOpens = 0;
        bool liveDeveloperSetting = false;
        var liveShell = new GoogleSyncWindow(fresh, oauth, neverCalled, () => { }, () => demoOpens++,
            developerModeEnabled: () => liveDeveloperSetting);
        require(liveShell.TestAccount.IsChecked != true && !liveShell.SignInButton.IsEnabled && !liveShell.SyncButton.IsEnabled &&
            L.T("Google.Scope").Contains(L.English ? "test account" : "测试账号", StringComparison.Ordinal),
            "the actual Google window stays inactive until the dedicated test-account gate is accepted");
        require(liveShell.ChromeRoot.Visibility == Visibility.Collapsed && liveShell.DemoButton.Visibility == Visibility.Collapsed &&
            !liveShell.DemoButton.IsEnabled && !liveShell.DisconnectButton.IsEnabled,
            "developer mode off hides the whole Google panel and disables its offline and account controls");
        Click(liveShell.DemoButton);
        liveShell.TestAccount.IsChecked = true;
        liveShell.TestAccount.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Click(liveShell.SignInButton);
        Click(liveShell.DisconnectButton);
        require(demoOpens == 0 && !liveShell.SignInButton.IsEnabled && tokenRequests == 0,
            "forced demo, sign-in and disconnect clicks do not run with developer mode off");
        liveDeveloperSetting = true;
        liveShell.RefreshDeveloperMode();
        Click(liveShell.DemoButton);
        require(liveShell.DemoButton.Visibility == Visibility.Visible && demoOpens == 1 && liveShell.SignInButton.IsEnabled,
            "opting in exposes the offline demo and permits sign-in after test-account opt-in");
        liveDeveloperSetting = false;
        liveShell.RefreshDeveloperMode();
        Click(liveShell.DemoButton);
        require(liveShell.ChromeRoot.Visibility == Visibility.Collapsed && demoOpens == 1 && !liveShell.SignInButton.IsEnabled,
            "opting out hides the whole live panel and blocks its routed commands again");
        require(liveShell.ColorBoundary.Text == L.T("Google.Label.NotChecked") &&
            GoogleSyncWindow.LabelStatusText(new(GoogleLabelAccess.RoleUnavailable, GoogleFailure.Denied)) == "Google.Label.RoleDenied" &&
            GoogleSyncWindow.LabelStatusText(new(GoogleLabelAccess.MetadataUnavailable, GoogleFailure.Authorization)) == "Google.Label.Authorization",
            "label UI distinguishes unverified, role unreadable and missing authorization without provider diagnostics");
        require(liveShell.ConnectionBanner.Visibility == Visibility.Visible &&
            liveShell.ConnectionHeading.Text == L.T("Google.Auth.NotSaved"), "the live window exposes saved versus unsaved Google authorization prominently");
        require(liveShell.EventLabelChoice.Visibility == Visibility.Collapsed, "the disconnected live editor does not offer label choices");
        liveShell.Close();

        var savedOAuth = new GoogleOAuth(Path.Combine(root, "google-ui-restored-authorization"));
        var reopened = new GoogleSyncWindow(fresh, savedOAuth, neverCalled, () => { }, developerModeEnabled: () => liveDeveloperSetting);
        require(reopened.ChromeRoot.Visibility == Visibility.Collapsed && !reopened.DisconnectButton.IsEnabled,
            "saved authorization does not bypass disabled developer mode");
        reopened.TestAccount.IsChecked = true;
        reopened.TestAccount.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        require(reopened.CreateButton.Visibility == Visibility.Collapsed && !reopened.CreateButton.IsEnabled &&
            reopened.RecoverBox.Visibility == Visibility.Collapsed && !reopened.RecoverButton.IsEnabled &&
            !reopened.SignInButton.IsEnabled, "saved authorization cannot enable connection, creation or recovery while developer mode is off");
        Click(reopened.CreateButton);
        Click(reopened.RecoverButton);
        require(fresh.Target == null && fresh.PendingCalendarMarker == null,
            "forced creation and recovery clicks do not alter the test binding without developer mode");
        liveDeveloperSetting = true;
        reopened.RefreshDeveloperMode();
        require(reopened.CreateButton.Visibility == Visibility.Visible && reopened.CreateButton.IsEnabled && !reopened.SyncButton.IsEnabled &&
            reopened.ConnectionHeading.Text == L.T("Google.Auth.Saved") && reopened.ConnectionDetail.Text == L.T("Google.Auth.CreateHint"),
            "with developer mode on, an existing authorization permits creation without implying a linked calendar or relaunching OAuth");
        capture(reopened.ChromeRoot, 780, 690, "google-auth-saved-no-calendar-fixture.png");
        reopened.Close();
        fresh.Bind(new GoogleTarget("auth-status-fixture@example.invalid", GoogleProtocol.TestCalendarName, fresh.PrepareTargetCreation()));
        var bound = new GoogleSyncWindow(fresh, savedOAuth, neverCalled, () => { }, developerModeEnabled: () => liveDeveloperSetting);
        require(bound.ConnectionHeading.Text == L.T("Google.Auth.Bound") && bound.SyncButton.IsEnabled && !bound.CreateButton.IsEnabled,
            "reopening with an associated test calendar presents manual sync, not another creation step");
        var queuedId = fresh.Add(new("Unsaved to Google", new DateTimeOffset(day.AddHours(13)), new DateTimeOffset(day.AddHours(14))));
        liveDeveloperSetting = false;
        bound.RefreshDeveloperMode();
        foreach (var button in new[] { bound.SignInButton, bound.DisconnectButton, bound.SyncButton, bound.ReadOnlyButton,
            bound.RetryRowButton, bound.SaveButton, bound.CreateButton, bound.RecoverButton, bound.DeleteButton,
            bound.LocalButton, bound.RemoteButton, bound.DropLabelButton }) Click(button);
        require(bound.ChromeRoot.Visibility == Visibility.Collapsed && !bound.SyncButton.IsEnabled && tokenRequests == 0 &&
            savedOAuth.IsConnected && fresh.Target != null && fresh.Rows.Single().Id == queuedId &&
            fresh.Rows.Single().Status == GoogleRowStatus.PendingCreate,
            "a bound authorized panel rejects forced account, pull, edit and push commands and keeps its target, authorization and queue when disabled");
        bound.Close();
        require(GoogleSyncWindow.DescribeConnection(new(GoogleAuthorizationPhase.Exchanging), false, false, false).Title ==
            "Google.Auth.Exchanging" &&
            GoogleSyncWindow.DescribeConnection(new(GoogleAuthorizationPhase.Failed, GoogleFailure.Authorization), false, false, false) ==
                ("Google.Auth.Failed", "Google.Auth.AuthorizationHint") &&
            GoogleSyncWindow.DescribeConnection(new(GoogleAuthorizationPhase.Failed, GoogleFailure.Invalid), true, true, false).Title ==
                "Google.Auth.ReconnectFailed",
            "the UI differentiates exchange, rejected authorization and failed reconnect without provider diagnostics");
        capture(window.ChromeRoot, 780, 690, "google-sync-050-offline-demo.png");

        window.Events.SelectedIndex = 0;
        var before = api.ReadAsync(target, "fictionalmeeting", CancellationToken.None).GetAwaiter().GetResult();
        int beforeRefreshes = refreshes;
        window.EventTitle.Text = "Should not be saved while disabled";
        window.StartDate.SelectedDate = window.EndDate.SelectedDate = day;
        window.StartClock.Text = "13:00";
        window.EndClock.Text = "14:00";
        developerEnabled = false;
        window.RefreshDeveloperMode();
        Click(window.DemoPhoneButton);
        Click(window.SaveButton);
        Click(window.SyncButton);
        require(window.ChromeRoot.Visibility == Visibility.Collapsed && refreshes == beforeRefreshes &&
            api.ReadAsync(target, "fictionalmeeting", CancellationToken.None).GetAwaiter().GetResult() == before &&
            engine.Rows.Count == 1 && engine.Rows.All(row => row.Local?.Title != "Should not be saved while disabled"),
            "disabling developer mode blocks simulated phone edits, saves and sync even through forced routed clicks");
        window.Close();

        developerEnabled = true;
        var resumed = new GoogleSyncWindow(engine, null, api, () => { }, developerModeEnabled: () => developerEnabled);
        require(resumed.Events.Items.Count == 1 && resumed.DemoPhoneButton.Visibility == Visibility.Visible,
            "reenabling developer mode opens a new demo window with the previous fictional event still available");
        resumed.Close();
    }
}
