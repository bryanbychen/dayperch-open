// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace Dayperch.App;
internal static class GoogleSyncEngineChecks
{
    internal static void Run(string root, Action<bool,string> require)
    {
        var folder = Path.Combine(root, "synthetic-google-engine");
        var engine = new GoogleSyncEngine(folder);
        engine.Load();
        var marker = engine.PrepareTargetCreation();
        var api = new Fake(marker);
        var reload = new GoogleSyncEngine(folder);
        reload.Load();
        require(reload.PendingCalendarMarker == marker && reload.PrepareTargetCreation() == marker, "G05 target intent survives restart");
        engine.Bind(api.Target);
        var start = new DateTimeOffset(2026,12,15,8,0,0,TimeSpan.Zero);
        var fields = new GoogleEventFields("Synthetic private title", start, start.AddHours(2));
        var id = engine.Add(fields);
        require(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(folder,"google-test.dpapi"))).Contains(fields.Title),
            "G05 outbox is encrypted");
        static void Sync(GoogleSyncEngine e, IGoogleCalendarApi a) => e.SyncAsync(a, CancellationToken.None).GetAwaiter().GetResult();
        static bool Failed(Action call, GoogleFailure kind)
        { try { call(); return false; } catch (GoogleSyncException ex) { return ex.Kind == kind; } }
        reload.Load();
        require(Failed(() => reload.Bind(api.Target with { Id = "other@example.invalid" }), GoogleFailure.Conflict),
            "G05 queue never retargets");
        api.ListFault = GoogleFailure.Authorization;
        require(Failed(() => Sync(reload,api), GoogleFailure.Authorization) && reload.Rows.Single().Status == GoogleRowStatus.PendingCreate,
            "G05 expired token preserves queued create");
        api.ListFault = null;
        api.LoseReply = true;
        require(Failed(() => Sync(reload, api), GoogleFailure.Offline) && api.Events.Count == 1 &&
            reload.Rows.Single().Status == GoogleRowStatus.PendingCreate, "G05 lost response preserves create intent");
        engine.Load();
        Sync(engine,api);
        require(api.Events.Count == 1 && api.InsertCount == 2 && engine.Rows.Single().Status == GoogleRowStatus.Synced,
            "G05 retries a lost insert response by matching marker with no duplicate");

        var changed = fields with { Title = "Phone edit" };
        api.Update(id, changed, api.Events[id].MutationKey);
        Sync(engine,api);
        require(engine.Rows.Single().Remote?.Fields == changed, "G05 phone edit pulls into cache");
        var cached = engine.Rows.Single();
        api.ListFault = GoogleFailure.Unavailable;
        require(Failed(() => Sync(engine,api), GoogleFailure.Unavailable) && engine.Rows.Single() == cached,
            "G05 incomplete list preserves last good cache");
        api.ListFault = null;
        var local = fields with { Title = "Desktop edit" };
        engine.Edit(id,local);
        api.Update(id, changed with { Title = "Concurrent edit" }, api.Events[id].MutationKey);
        Sync(engine,api);
        var conflict = engine.Rows.Single();
        require(conflict.Status == GoogleRowStatus.Conflict && conflict.Local == local &&
            conflict.Remote?.Fields?.Title == "Concurrent edit", "G05 stale ETag stores both versions");
        int attempts = api.PatchCount;
        Sync(engine,api);
        require(api.PatchCount == attempts, "G05 no blind conflict retry");
        engine.UseRemote(id);
        require(engine.Rows.Single().Status == GoogleRowStatus.Synced, "G05 explicit use remote resolves conflict");
        engine.Edit(id,local);
        Sync(engine,api);
        require(api.Events[id].Fields == local, "G05 conditional edit updates remote");
        engine.Delete(id);
        Sync(engine,api);
        require(api.Events.Count == 0 && engine.Rows.Count == 0, "G05 conditional deletion round-trips");
        var collision = engine.Add(fields);
        api.Update(collision, fields, "not-ours");
        Sync(engine,api);
        require(engine.Rows.Single().Status == GoogleRowStatus.Conflict, "G05 event ID match alone is not enough");
        api.Events["unsupported"] = new("unsupported", "", null, false);
        Sync(engine,api);
        require(engine.Rows.Any(x => x.Id == "unsupported" && x.Status == GoogleRowStatus.Unsupported),
            "G05 items without a revision may appear read-only but cannot be edited");
        reload.Load();
        engine.UseRemote(collision);
        require(Failed(() => reload.Add(local), GoogleFailure.Storage), "G05 stale editor cannot overwrite encrypted state");

        var oldFolder = Path.Combine(root, "synthetic-google-labels-v1");
        var oldStore = new GoogleOutbox(oldFolder);
        _ = oldStore.Load();
        var oldMarker = "dp05-" + Guid.NewGuid().ToString("N");
        oldStore.Save(new GoogleOutboxState(1, oldMarker,
            new GoogleTarget("old-fixture@example.invalid", GoogleProtocol.TestCalendarName, oldMarker),
            [new GoogleRemoteEvent("legacyrecord", "v1", fields, true)], []));
        var migrated = new GoogleSyncEngine(oldFolder);
        migrated.Load();
        require(migrated.Rows.Single().Remote?.Fields == fields && migrated.Colors == null,
            "Google v1 local event data migrates without inventing a provider label");
        migrated.SetEventLabel("legacyrecord", "");
        var migratedAgain = new GoogleSyncEngine(oldFolder);
        migratedAgain.Load();
        require(migratedAgain.Rows.Single().PendingEventLabelId == "", "Google upgraded store keeps an explicit queued label change");

        var colorsFolder = Path.Combine(root, "synthetic-google-labels");
        var colors = new GoogleSyncEngine(colorsFolder);
        colors.Load();
        var colorsApi = new Fake(colors.PrepareTargetCreation());
        colors.Bind(colorsApi.Target);
        var label = new GoogleEventLabel("c356a172-ff79-4b3c-a97b-186f93abdabe", "#127F99", "Fixture project");
        var eventId = colors.Add(fields, label.Id, label);
        require(colors.ResolveEventColor(colors.Rows.Single()) == label.BackgroundColor,
            "Google queued custom label resolves locally before provider changes");
        colorsApi.LoseDefinitionReply = true;
        require(Failed(() => Sync(colors, colorsApi), GoogleFailure.Offline) && colorsApi.Events.Count == 0 &&
            colorsApi.Labels.Count == 1 && colors.Rows.Single().PendingEventLabelId == label.Id,
            "Google interrupted definition keeps the queued label and stable UUID, without creating an event");
        var restarted = new GoogleSyncEngine(colorsFolder);
        restarted.Load();
        colorsApi.LoseReply = true;
        require(Failed(() => Sync(restarted, colorsApi), GoogleFailure.Offline) && colorsApi.Labels.Count == 1 &&
            colorsApi.Events.Count == 1 && restarted.Rows.Single().PendingLabelDefinition == label,
            "Google interrupted labeled insert preserves the encrypted draft");
        var restored = new GoogleSyncEngine(colorsFolder);
        restored.Load();
        Sync(restored, colorsApi);
        require(colorsApi.Events.Count == 1 && colorsApi.Labels.Count == 1 &&
            restored.Rows.Single().Remote?.EventLabelId == label.Id &&
            restored.ResolveEventColor(restored.Rows.Single()) == label.BackgroundColor,
            "Google recovers labeled offline mutations without duplicate events or labels");
        restored.Edit(eventId, local);
        Sync(restored, colorsApi);
        require(colorsApi.Events[eventId].EventLabelId == label.Id && colorsApi.Events[eventId].Fields == local,
            "Google offline ordinary edits do not overwrite the current cloud label");
        restored.SetEventLabel(eventId, "");
        var afterClear = new GoogleSyncEngine(colorsFolder);
        afterClear.Load();
        colorsApi.ColorRoleFailure = GoogleFailure.Authorization;
        var ordinaryId = afterClear.Add(local with { Title = "Ordinary change after held label" });
        var held = afterClear.SyncAsync(colorsApi, CancellationToken.None).GetAwaiter().GetResult();
        require(held is { PushCount: 1, HeldLabelCount: 1 } && colorsApi.Events.ContainsKey(ordinaryId) &&
            afterClear.Rows.Single(x => x.Id == eventId).PendingEventLabelId == "" && colorsApi.Events[eventId].EventLabelId == label.Id &&
            afterClear.LabelCheck.Access == GoogleLabelAccess.RoleUnavailable,
            "a color-role 401 holds only the labeled change, keeps local intent and lets a subsequent ordinary change sync");
        colorsApi.ColorRoleFailure = null;
        Sync(afterClear, colorsApi);
        afterClear.Delete(ordinaryId);
        Sync(afterClear, colorsApi);
        require(colorsApi.Events[eventId].EventLabelId == null && colorsApi.Events[eventId].Fields == local,
            "Google explicit empty label survives restart and does not change event details");
        colorsApi.Events[eventId] = colorsApi.Events[eventId] with { EventLabelId = "unknown-provider-id", LegacyColorId = "1" };
        Sync(afterClear, colorsApi);
        require(afterClear.Rows.Single().Remote?.EventLabelId == "unknown-provider-id" &&
            afterClear.ResolveEventColor(afterClear.Rows.Single()) == "#8899AA",
            "Google retains an unknown remote label ID and displays the legacy color without rewriting it");

        colorsApi.PaletteMissing = true;
        Sync(afterClear, colorsApi);
        require(afterClear.ResolveEventColor(afterClear.Rows.Single()) == "#8899AA",
            "the cached legacy palette is still used when optional provider colors cannot be read");

        var midflight = afterClear.Add(fields, label.Id);
        var remainsPlain = afterClear.Add(fields with { Title = "Plain save while authorization changes" });
        colorsApi.LiveLabelRoleFailure = GoogleFailure.Authorization;
        held = afterClear.SyncAsync(colorsApi, CancellationToken.None).GetAwaiter().GetResult();
        require(held is { PushCount: 1, HeldLabelCount: 1 } && colorsApi.Events.ContainsKey(remainsPlain) &&
            !colorsApi.Events.ContainsKey(midflight) && afterClear.Rows.Single(x => x.Id == midflight).PendingEventLabelId == label.Id,
            "a role loss between the metadata read and the label write leaves the labeled item queued and continues ordinary sync");
        afterClear.Edit(midflight, fields with { Title = "The held item remains editable" });
        require(afterClear.Rows.Single(x => x.Id == midflight).Local?.Title == "The held item remains editable",
            "a confirmed pre-write role failure does not lock the queued draft as an uncertain event insert");
        colorsApi.LiveLabelRoleFailure = null;
        afterClear.SetEventLabel(midflight, null);
        Sync(afterClear, colorsApi);
        require(colorsApi.Events[midflight].EventLabelId == null,
            "an explicit drop ships ordinary changes without applying the queued color");

        var fallbackFolder = Path.Combine(root, "synthetic-google-no-provider-colors");
        var fallback = new GoogleSyncEngine(fallbackFolder);
        fallback.Load();
        var fallbackApi = new Fake(fallback.PrepareTargetCreation()) { PaletteMissing = true, ColorRoleFailure = GoogleFailure.Authorization };
        fallback.Bind(fallbackApi.Target);
        var fallbackId = fallback.Add(fields);
        Sync(fallback, fallbackApi);
        var overlay = ControlCenter.BuildGoogleOverlay(fallback.Target, fallback.Rows, start.LocalDateTime.Date, fallback.ResolveEventColor);
        require(fallback.ResolveEventColor(fallback.Rows.Single()) == null &&
            overlay is { Source.ColorHex: "#C35F4E" } && overlay.Calendar.ForDay(start.LocalDateTime.Date).Single().EventColorHex == null,
            "without provider or cached colors, the isolated overlay uses the application's default calendar color");
    }
    private sealed class Fake(string marker) : IGoogleCalendarApi
    {
        internal readonly GoogleTarget Target = new("secondary@example.invalid", GoogleProtocol.TestCalendarName, marker);
        internal readonly Dictionary<string,GoogleRemoteEvent> Events = new();
        internal GoogleFailure? ListFault;
        internal bool LoseReply, LoseDefinitionReply, PaletteMissing;
        internal GoogleFailure? ColorRoleFailure, LiveLabelRoleFailure;
        internal Dictionary<string, GoogleEventLabel> Labels { get; } = new();
        internal int InsertCount, PatchCount;
        private int _seq;
        internal GoogleRemoteEvent Update(string id, GoogleEventFields fields, string? key) =>
            Events[id] = new(id,"v" + ++_seq,fields,true,key);
        public Task<GoogleTarget> CreateTargetAsync(string marker, CancellationToken t) => Task.FromResult(Target);
        public Task<GoogleTarget> RecoverTargetAsync(string id, string marker, CancellationToken t) => Task.FromResult(Target);
        public Task<IReadOnlyList<GoogleRemoteEvent>> ListAsync(GoogleTarget target, CancellationToken t)
        {
            if (ListFault is { } f) throw new GoogleSyncException(f);
            return Task.FromResult<IReadOnlyList<GoogleRemoteEvent>>(Events.Values.ToArray());
        }
        public Task<GoogleRemoteEvent?> ReadAsync(GoogleTarget target,string id,CancellationToken t) => Task.FromResult(Events.GetValueOrDefault(id));
        public Task<GoogleRemoteEvent> InsertAsync(GoogleTarget target,string id,GoogleEventFields f,string key,CancellationToken t)
        {
            InsertCount++;
            if (Events.ContainsKey(id)) throw new GoogleSyncException(GoogleFailure.Duplicate);
            var x = Update(id,f,key);
            if (LoseReply) { LoseReply=false; throw new GoogleSyncException(GoogleFailure.Offline); }
            return Task.FromResult(x);
        }
        public Task<GoogleRemoteEvent> PatchAsync(GoogleTarget target,string id,string etag,GoogleEventFields f,CancellationToken t)
        {
            PatchCount++;
            var old = Version(id, etag);
            var updated = Update(id, f, old.MutationKey) with { EventLabelId = old.EventLabelId, LegacyColorId = old.LegacyColorId };
            return Task.FromResult(Events[id] = updated);
        }
        public Task<GoogleCalendarColors?> ReadColorsAsync(GoogleTarget target, CancellationToken ct) =>
            Task.FromResult<GoogleCalendarColors?>(new GoogleCalendarColors("\"fake-colors\"", ColorRoleFailure == null ? "owner" : null,
                Labels.Values.ToArray(), PaletteMissing ? null : "#118866",
                PaletteMissing ? null : new Dictionary<string, string> { ["1"] = "#8899AA" })
                { RoleReadFailure = ColorRoleFailure });
        public Task EnsureLabelAsync(GoogleTarget target, GoogleEventLabel label, CancellationToken ct)
        {
            if (LiveLabelRoleFailure is { } fault) throw new GoogleSyncException(fault, labelRoleCheck: true);
            if (Labels.TryGetValue(label.Id, out var old) && old != label) throw new GoogleSyncException(GoogleFailure.Conflict);
            Labels[label.Id] = label;
            if (LoseDefinitionReply) { LoseDefinitionReply = false; throw new GoogleSyncException(GoogleFailure.Offline); }
            return Task.CompletedTask;
        }
        public Task<GoogleRemoteEvent> InsertWithLabelAsync(GoogleTarget target, string id, GoogleEventFields fields, string key,
            string eventLabelId, CancellationToken ct)
        {
            if (LiveLabelRoleFailure is { } fault) throw new GoogleSyncException(fault, labelRoleCheck: true);
            InsertCount++;
            if (Events.ContainsKey(id)) throw new GoogleSyncException(GoogleFailure.Duplicate);
            var updated = Update(id, fields, key) with { EventLabelId = eventLabelId.Length == 0 ? null : eventLabelId };
            Events[id] = updated;
            if (LoseReply) { LoseReply = false; throw new GoogleSyncException(GoogleFailure.Offline); }
            return Task.FromResult(updated);
        }
        public Task<GoogleRemoteEvent> PatchLabelAsync(GoogleTarget target, string id, string etag, GoogleEventFields? fields,
            string eventLabelId, CancellationToken ct)
        {
            if (LiveLabelRoleFailure is { } fault) throw new GoogleSyncException(fault, labelRoleCheck: true);
            var old = Version(id, etag);
            var updated = Update(id, fields ?? old.Fields!, old.MutationKey) with { EventLabelId = eventLabelId.Length == 0 ? null : eventLabelId };
            return Task.FromResult(Events[id] = updated);
        }
        public Task DeleteAsync(GoogleTarget target,string id,string etag,CancellationToken t)
        { Version(id,etag); Events.Remove(id); return Task.CompletedTask; }
        private GoogleRemoteEvent Version(string id,string etag)
        {
            if (!Events.TryGetValue(id,out var x)) throw new GoogleSyncException(GoogleFailure.Missing);
            if (x.ETag != etag) throw new GoogleSyncException(GoogleFailure.Conflict);
            return x;
        }
    }
}
