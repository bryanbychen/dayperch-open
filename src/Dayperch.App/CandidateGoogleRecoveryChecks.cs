// SPDX-License-Identifier: Apache-2.0
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Dayperch.App;

internal static class CandidateGoogleRecoveryChecks
{
    private const string FixtureCalendar = "overnight-candidate@example.invalid";
    private const string SimulatedAccess = "candidate-fixture-never-a-real-token";

    internal static void Run(string directory, Action<bool, string> require)
    {
        string profile = Path.Combine(directory, "candidate-google-recovery-fictional");
        var beforeRestart = new GoogleSyncEngine(profile);
        beforeRestart.Load();
        string marker = beforeRestart.PrepareTargetCreation();
        var target = new GoogleTarget(FixtureCalendar, GoogleProtocol.TestCalendarName, marker);
        beforeRestart.Bind(target);
        var start = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
        var original = new GoogleEventFields("Fictional candidate: captured offline", start, start.AddMinutes(45));
        using var simulated = new Provider(target, original);
        using var api = new GoogleCalendarApi(_ => Task.FromResult(SimulatedAccess), simulated);
        var ct = CancellationToken.None;

        static GoogleSyncReport Sync(GoogleSyncEngine engine, IGoogleCalendarApi api) =>
            engine.SyncAsync(api, CancellationToken.None).GetAwaiter().GetResult();
        static bool Offline(Action action)
        {
            try { action(); return false; }
            catch (GoogleSyncException error) { return error.Kind == GoogleFailure.Offline; }
        }

        simulated.NetworkDown = true;
        var id = beforeRestart.Add(original);
        require(Offline(() => Sync(beforeRestart, api)) && simulated.Posts == 0 && simulated.Saved == null &&
            beforeRestart.Rows.Single().Status == GoogleRowStatus.PendingCreate,
            "candidate offline capture queues one fictional event locally without a transmitted write");

        var backOnline = new GoogleSyncEngine(profile);
        backOnline.Load();
        require(backOnline.Rows.Single() is { Local: { } local, Status: GoogleRowStatus.PendingCreate } &&
            local == original && backOnline.Rows[0].Id == id,
            "candidate relaunch restores the original offline event, time and stable identity");

        simulated.NetworkDown = false;
        simulated.AuthExpired = true;
        bool authFailed = false;
        try { Sync(backOnline, api); }
        catch (GoogleSyncException error) when (error.Kind == GoogleFailure.Authorization) { authFailed = true; }
        require(authFailed && backOnline.Health == (null, GoogleFailure.Authorization) &&
            backOnline.Rows.Single().Id == id && simulated.Posts == 0,
            "401 preserves the pending row and requires reconnect without a write");
        var afterAuth = new GoogleSyncEngine(profile);
        afterAuth.Load();
        require(afterAuth.Health.LastFailure == GoogleFailure.Authorization &&
            GoogleSyncWindow.DescribeConnection(default, true, true, false, requiresReconnect: true).Title == "Google.Auth.Expired",
            "authorization rejection survives a restart and overrides the saved-authorization banner");
        simulated.AuthExpired = false;
        simulated.DifferentBinding = true;
        bool rejectedWrongBinding = false;
        try { afterAuth.VerifyReconnectBindingAsync(api, ct).GetAwaiter().GetResult(); }
        catch (GoogleSyncException error) when (error.Kind == GoogleFailure.Denied) { rejectedWrongBinding = true; }
        require(rejectedWrongBinding && afterAuth.Health.LastFailure == GoogleFailure.Authorization &&
            afterAuth.Rows.Single().Id == id && simulated.Posts == 0,
            "a new sign-in that cannot prove the active test-calendar binding is rejected before clearing reauthorization or sending entries");
        simulated.DifferentBinding = false;
        afterAuth.VerifyReconnectBindingAsync(api, ct).GetAwaiter().GetResult();
        afterAuth.AcknowledgeReconnected();
        require(afterAuth.Health.LastFailure == null && afterAuth.Rows.Single().Id == id && simulated.Posts == 0,
            "explicit reconnect acknowledgment does not send or discard the queued item");
        var pull = afterAuth.SyncAsync(api, ct, readOnly: true).GetAwaiter().GetResult();
        require(pull.PushCount == 0 && simulated.Posts == 0 && afterAuth.Health.LastSuccess == null &&
            afterAuth.Rows.Single().Id == id, "read-only refresh sends no event writes and is not reported as a full sync");
        backOnline = afterAuth;
        simulated.DropInsertReply = true;
        require(Offline(() => Sync(backOnline, api)) && simulated.Saved is { Id: var posted } && posted == id &&
            simulated.WrittenInserts == 1 && backOnline.Rows.Single().Status == GoogleRowStatus.PendingCreate,
            "candidate simulated reconnect sends one event; loss of the reply retains its encrypted queue entry");

        var resumed = new GoogleSyncEngine(profile);
        resumed.Load();
        require(resumed.Health == (null, GoogleFailure.Offline) && resumed.Rows.Single().Failure == GoogleFailure.Offline,
            "sync dashboard preserves the distinct offline failure at both run and affected-item level");
        var recovered = Sync(resumed, api);
        var lastGood = resumed.Health.LastSuccess;
        require(lastGood != null && resumed.Health.LastFailure == null,
            "sync dashboard only records full success after completed reconciliation");
        require(recovered is { PushCount: 1, ConflictCount: 0 } && simulated.Posts == 2 &&
            simulated.WrittenInserts == 1 && simulated.DuplicateResponses == 1 &&
            resumed.Rows.Single().Remote is { Id: var stable, Fields: var fields } && stable == id && fields == original,
            "candidate retry after relaunch reuses the stable ID, reconciles a 409 and keeps exactly one server event");

        resumed.Edit(id, original with { Title = "Fictional desktop copy", End = start.AddMinutes(60) });
        simulated.PhoneChangeBeforePatch = true;
        var contested = Sync(resumed, api);
        require(contested is { PushCount: 0, ConflictCount: 1 } && simulated.PreconditionFailures == 1 &&
            simulated.RejectedTag == "\"fixture-r1\"" && simulated.WrittenPatches == 0 &&
            resumed.Rows.Single() is { Status: GoogleRowStatus.Conflict, Local.Title: "Fictional desktop copy",
                Remote.Fields.Title: "Fictional phone copy" } &&
            simulated.Saved?.Fields?.Title == "Fictional phone copy",
            "candidate two-client race returns 412, retains both versions and does not overwrite the newer phone edit");

        var conflictAfterRestart = new GoogleSyncEngine(profile);
        conflictAfterRestart.Load();
        int priorPatchCount = simulated.Patches;
        require(conflictAfterRestart.Health.LastSuccess == lastGood,
            "sync dashboard retains the previous success when the next run discovers a conflict");
        var noBlindRetry = Sync(conflictAfterRestart, api);
        require(noBlindRetry.ConflictCount == 1 && simulated.Patches == priorPatchCount,
            "candidate restart keeps a conflict visible and never retries a stale write automatically");

        var window = new GoogleSyncWindow(conflictAfterRestart, null, api, () => { }, developerModeEnabled: () => true);
        try
        {
            window.Events.SelectedIndex = 0;
            require(window.RemoteButton.IsEnabled && window.Versions.Text.Contains("Fictional desktop copy", StringComparison.Ordinal) &&
                window.Versions.Text.Contains("Fictional phone copy", StringComparison.Ordinal),
                "candidate Windows conflict view shows both versions and the explicit Google-version choice");
        }
        finally { window.Close(); }

        conflictAfterRestart.UseRemote(id);
        require(conflictAfterRestart.Rows.Single() is { Status: GoogleRowStatus.Synced, Remote.Fields.Title: "Fictional phone copy" } &&
            simulated.Patches == priorPatchCount,
            "candidate explicit choice accepts the newer Google version locally without mutating the server");
        conflictAfterRestart.Edit(id, simulated.Saved!.Fields! with { Title = "Fictional follow-up after review" });
        var approvedRetry = Sync(conflictAfterRestart, api);
        require(approvedRetry is { PushCount: 1, ConflictCount: 0 } && simulated.WrittenPatches == 1 &&
            simulated.Saved?.Fields is { Title: "Fictional follow-up after review" } accepted &&
            accepted.Start == original.Start.AddMinutes(30) && simulated.LastConditionalTag == "\"fixture-r2\"" &&
            simulated.AllRequestsScoped,
            "candidate a new deliberate edit uses the newer revision, keeps the phone time and stays on the fictional calendar");

        // Reuse the isolated offline demo for multiple concurrent queued items.
        var demo = new GoogleDemoApi();
        var single = new GoogleSyncEngine(Path.Combine(directory, "candidate-google-onerow"));
        single.Load();
        var demoTarget = demo.CreateTargetAsync(single.PrepareTargetCreation(), ct).GetAwaiter().GetResult();
        single.Bind(demoTarget);
        var one = single.Add(original);
        var two = single.Add(original with { Title = "Second fictional row" });
        var isolated = single.SyncAsync(demo, ct, onlyId: one).GetAwaiter().GetResult();
        require(isolated.PushCount == 1 && single.Rows.Single(x => x.Id == two).Status == GoogleRowStatus.PendingCreate &&
            demo.ReadAsync(demoTarget, two, ct).GetAwaiter().GetResult() == null && single.Health.LastSuccess == null,
            "retry selected only never sends another queued event and does not claim a full sync");
        var oldRemote = single.Rows.Single(x => x.Id == one).Remote!;
        single.Edit(one, original with { Title = "Local selected copy" });
        demo.PatchAsync(demoTarget, one, oldRemote.ETag, original with { Title = "Remote selected copy" }, ct).GetAwaiter().GetResult();
        single.SyncAsync(demo, ct, onlyId: one).GetAwaiter().GetResult();
        var versions = single.Rows.Single(x => x.Id == one);
        require(single.CanKeepLocal(versions) && versions.Remote?.Fields?.Title == "Remote selected copy",
            "existing-revision conflict enables the explicit local version choice");
        single.KeepLocal(versions);
        require(demo.ReadAsync(demoTarget, one, ct).GetAwaiter().GetResult()?.Fields?.Title == "Remote selected copy" &&
            single.Rows.Single(x => x.Id == one).Status == GoogleRowStatus.PendingEdit,
            "choosing local queues the reviewed change without a network write");
        var newRemote = versions.Remote!;
        demo.PatchAsync(demoTarget, one, newRemote.ETag, original with { Title = "Newer phone copy" }, ct).GetAwaiter().GetResult();
        single.SyncAsync(demo, ct, onlyId: one).GetAwaiter().GetResult();
        require(single.Rows.Single(x => x.Id == one) is { Status: GoogleRowStatus.Conflict, Remote.Fields.Title: "Newer phone copy" },
            "local choice retains conditional ETag protection and shows a second conflict on another phone edit");
        var stale = single.Rows.Single(x => x.Id == one);
        demo.PatchAsync(demoTarget, one, stale.Remote!.ETag, original with { Title = "Latest phone copy" }, ct).GetAwaiter().GetResult();
        var pulled = single.SyncAsync(demo, ct, readOnly: true).GetAwaiter().GetResult();
        var updated = single.Rows.Single(x => x.Id == one);
        bool rejectedOldChoice = false;
        try { single.UseReviewedRemote(stale); }
        catch (GoogleSyncException error) when (error.Kind == GoogleFailure.Conflict) { rejectedOldChoice = true; }
        require(pulled.PushCount == 0 && updated.Status == GoogleRowStatus.Conflict &&
            updated.Local == stale.Local && updated.Remote?.Fields?.Title == "Latest phone copy" &&
            single.CanKeepLocal(updated) && rejectedOldChoice,
            "read-only refresh updates a pending conflict to the latest phone version without choosing a side");
        single.UseReviewedRemote(updated);
        require(single.Rows.Single(x => x.Id == one).Remote?.Fields?.Title == "Latest phone copy" &&
            single.Rows.Single(x => x.Id == two).Status == GoogleRowStatus.PendingCreate,
            "the refreshed explicit Google choice resolves that row without sending the unrelated outbox");
    }

    private sealed class Provider(GoogleTarget target, GoogleEventFields original) : HttpMessageHandler
    {
        internal bool NetworkDown, DropInsertReply, PhoneChangeBeforePatch, AuthExpired, DifferentBinding;
        internal bool AllRequestsScoped { get; private set; } = true;
        internal string? RejectedTag, LastConditionalTag;
        internal int Posts, WrittenInserts, DuplicateResponses, Patches, WrittenPatches, PreconditionFailures;
        internal GoogleRemoteEvent? Saved;
        private int _revision;
        private string NewTag() => "\"fixture-r" + (++_revision).ToString(CultureInfo.InvariantCulture) + "\"";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (AuthExpired) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            Uri uri = request.RequestUri!;
            var authorization = request.Headers.Authorization;
            if (uri.Scheme != "https" || uri.Host != "www.googleapis.com" ||
                authorization?.Scheme != "Bearer" || authorization.Parameter != SimulatedAccess)
            {
                AllRequestsScoped = false;
                throw new InvalidOperationException("The fictional provider received a request outside the supported test scope.");
            }
            const string root = "/calendar/v3/";
            string idPath = Uri.EscapeDataString(target.Id);
            string calendar = root + "calendars/" + idPath;
            string events = calendar + "/events";
            var path = uri.AbsolutePath;
            if (path != calendar && path != events &&
                path != root + "users/me/calendarList/" + idPath && path != root + "colors" &&
                (Saved == null || path != events + "/" + Saved.Id))
            {
                AllRequestsScoped = false;
                throw new InvalidOperationException("The fictional provider received a request for an unbound calendar or unrelated event.");
            }
            if (NetworkDown) throw new HttpRequestException("Simulated adapter offline.");
            if (request.Method == HttpMethod.Get && path == calendar && DifferentBinding)
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (request.Method == HttpMethod.Get && path == calendar)
                return Json(new { kind = "calendar#calendar", id = target.Id, summary = target.Name,
                    description = GoogleProtocol.CalendarDescription(target.Marker), etag = "\"fixture-calendar\"" });
            if (request.Method == HttpMethod.Get && path == root + "users/me/calendarList/" + idPath)
                return Json(new { id = target.Id, backgroundColor = "#287D75" });
            if (request.Method == HttpMethod.Get && path == root + "colors") return Json(new { });
            if (request.Method == HttpMethod.Get && path == events)
                return uri.Query == "?fields=accessRole&maxResults=1"
                    ? Json(new { accessRole = "owner" })
                    : Json(new { kind = "calendar#events", items = Saved == null ? Array.Empty<object>() : new[] { Remote(Saved) } });
            if (request.Method == HttpMethod.Get && Saved != null && path == events + "/" + Saved.Id)
                return Json(Remote(Saved));

            if (request.Method == HttpMethod.Post && path == events && uri.Query == "?sendUpdates=none")
            {
                Posts++;
                using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                var payload = json.RootElement;
                var id = payload.GetProperty("id").GetString()!;
                if (payload.TryGetProperty("attendees", out _) || payload.TryGetProperty("reminders", out _))
                    throw new InvalidOperationException("The test edit may not send attendees or reminders.");
                if (Saved != null)
                {
                    if (Saved.Id != id) throw new InvalidOperationException("A retry must reuse the original fictional ID.");
                    DuplicateResponses++;
                    return Json(new { }, HttpStatusCode.Conflict);
                }
                var mutationKey = payload.GetProperty("extendedProperties").GetProperty("private").GetProperty("dayperchMutationKey").GetString();
                Saved = new(id, NewTag(), ReadFields(payload), true, mutationKey);
                WrittenInserts++;
                if (DropInsertReply)
                {
                    DropInsertReply = false;
                    throw new HttpRequestException("Simulated transport loss after saving.");
                }
                return Json(Remote(Saved));
            }

            if (request.Method == HttpMethod.Patch && Saved is { } current && path == events + "/" + current.Id &&
                uri.Query == "?sendUpdates=none")
            {
                Patches++;
                LastConditionalTag = request.Headers.IfMatch.SingleOrDefault()?.ToString();
                if (PhoneChangeBeforePatch)
                {
                    PhoneChangeBeforePatch = false;
                    current = current with { ETag = NewTag(), Fields = original with
                    {
                        Title = "Fictional phone copy", Start = original.Start.AddMinutes(30), End = original.End.AddMinutes(30)
                    } };
                    Saved = current;
                }
                if (LastConditionalTag != current.ETag)
                {
                    RejectedTag = LastConditionalTag;
                    PreconditionFailures++;
                    return Json(new { }, HttpStatusCode.PreconditionFailed);
                }
                using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                var payload = json.RootElement;
                if (payload.EnumerateObject().Count() != 1 || !payload.TryGetProperty("summary", out var summary))
                    throw new InvalidOperationException("A reviewed title change should not overwrite time or unrelated fields.");
                Saved = current with { ETag = NewTag(), Fields = current.Fields! with { Title = summary.GetString()! } };
                WrittenPatches++;
                return Json(Remote(Saved));
            }
            AllRequestsScoped = false;
            throw new InvalidOperationException("Unexpected method or notification setting in fictional recovery check.");
        }

        private static GoogleEventFields ReadFields(JsonElement data) => new(
            data.GetProperty("summary").GetString()!,
            DateTimeOffset.Parse(data.GetProperty("start").GetProperty("dateTime").GetString()!, CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(data.GetProperty("end").GetProperty("dateTime").GetString()!, CultureInfo.InvariantCulture));

        private static object Remote(GoogleRemoteEvent row) => new
        {
            id = row.Id, etag = row.ETag, summary = row.Fields!.Title, status = "confirmed", eventType = "default",
            start = new { dateTime = row.Fields.Start.ToString("O", CultureInfo.InvariantCulture) },
            end = new { dateTime = row.Fields.End.ToString("O", CultureInfo.InvariantCulture) },
            extendedProperties = new { @private = new { dayperchMutationKey = row.MutationKey } }
        };

        private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
    }
}
