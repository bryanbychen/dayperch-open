// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
namespace Dayperch.App;
internal sealed class GoogleSyncEngine(string folder)
{
    private const int Limit = 5000;
    private readonly GoogleOutbox _store = new(folder);
    private readonly object _gate = new();
    private GoogleOutboxState _state = new(GoogleOutbox.StoreVersion, null, null, [], []);
    private bool _writable, _syncing;
    private GoogleLabelCheck _labelCheck;
    internal GoogleLabelCheck LabelCheck { get { lock (_gate) return _labelCheck; } }
    internal bool Writable { get { lock (_gate) return _writable; } }
    internal GoogleTarget? Target { get { lock (_gate) return _state.Target; } }
    internal GoogleCalendarColors? Colors { get { lock (_gate) return _state.Colors; } }
    internal string? ResolveEventColor(GoogleSyncRow row)
    {
        lock (_gate)
        {
            if (row.PendingLabelDefinition is { } draft) return draft.BackgroundColor;
            var labelId = row.PendingEventLabelId ?? row.Remote?.EventLabelId;
            var colors = _state.Colors;
            var color = colors?.Labels.FirstOrDefault(x => x.Id == labelId)?.BackgroundColor;
            if (color != null) return color;
            if (row.PendingEventLabelId == null && row.Remote?.LegacyColorId is { } legacy &&
                colors?.LegacyEventColors?.GetValueOrDefault(legacy) is { } old)
                return old;
            return colors?.CalendarColor;
        }
    }
    internal string? PendingCalendarMarker { get { lock (_gate) return _state.Target == null ? _state.Marker : null; } }
    internal IReadOnlyList<GoogleSyncRow> Rows
    {
        get
        {
            lock (_gate)
            {
                var pending = _state.Pending.ToDictionary(x => x.Id, StringComparer.Ordinal);
                var rows = _state.Cache.Where(x => !x.Cancelled && !pending.ContainsKey(x.Id))
                    .Select(x => new GoogleSyncRow(x.Id, null, x, x.Editable ? GoogleRowStatus.Synced : GoogleRowStatus.Unsupported));
                return rows.Concat(_state.Pending.Select(x => new GoogleSyncRow(x.Id, x.Local,
                    x.Status == GoogleRowStatus.Conflict ? x.Conflict : x.Original, x.Status,
                    x.EventLabelId, x.LabelDefinition, x.Failure))).ToArray();
            }
        }
    }
    // With the developer feature disabled, project the last confirmed provider snapshot
    // without surfacing offline drafts, queue statuses or conflict choices.
    internal IReadOnlyList<GoogleSyncRow> ConfirmedRows
    {
        get { lock (_gate) return _state.Cache.Where(row => !row.Cancelled)
            .Select(row => new GoogleSyncRow(row.Id, null, row, row.Editable ? GoogleRowStatus.Synced : GoogleRowStatus.Unsupported))
            .ToArray(); }
    }
    private static GoogleSyncException Error(GoogleFailure failure) => new(failure);
    private static bool Storage(Exception ex) => ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException;
    internal void Load()
    {
        lock (_gate)
        {
            if (_syncing) throw Error(GoogleFailure.Conflict);
            _writable = false;
            try { var next = _store.Load(); Validate(next); _state = next; _writable = true; }
            catch (Exception ex) when (Storage(ex) || ex is GoogleSyncException) { throw Error(GoogleFailure.Storage); }
        }
    }
    private static bool ValidText(string? x, int max) => !string.IsNullOrWhiteSpace(x) && x.Length <= max && !x.Any(char.IsControl);
    private static bool ValidFields(GoogleEventFields? x) =>
        x != null && ValidText(x.Title, 180) && x.End > x.Start;
    private static bool ValidTarget(GoogleTarget? x) =>
        x != null && ValidText(x.Id, 1024) && x.Id.Contains('@') && x.Name == GoogleProtocol.TestCalendarName && GoogleProtocol.ValidMarker(x.Marker);
    private static bool ValidEvent(GoogleRemoteEvent? x) =>
        x != null && ValidText(x.Id, 1024) && x.ETag is { Length: <= 1024 } && !x.ETag.Any(char.IsControl) &&
        (!x.Editable || !x.Cancelled && ValidText(x.ETag, 1024) && ValidFields(x.Fields)) &&
        (x.MutationKey == null || ValidText(x.MutationKey, 128)) &&
        (x.EventLabelId == null || ValidText(x.EventLabelId, 128)) &&
        (x.LegacyColorId == null || (x.LegacyColorId.Length is > 0 and <= 8 && x.LegacyColorId.All(char.IsAsciiDigit)));
    private static bool ValidLabelEdit(string? id, GoogleEventLabel? label) =>
        (id == null || id == "" || GoogleProtocol.ValidLabelId(id)) &&
        (label == null || (id == label.Id && GoogleProtocol.ValidLabel(label)));
    private static bool ValidColors(GoogleCalendarColors colors) =>
        colors.ETag is { Length: <= 512 } && !colors.ETag.Any(char.IsControl) &&
        (colors.AccessRole == null || ValidText(colors.AccessRole, 40)) &&
        (colors.CalendarColor == null || GoogleProtocol.ValidRgb(colors.CalendarColor)) &&
        colors.Labels is { Length: <= 200 } && colors.Labels.All(x => x != null && GoogleProtocol.ValidLabel(x)) &&
        colors.Labels.Select(x => x.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == colors.Labels.Length &&
        (colors.LegacyEventColors == null || (colors.LegacyEventColors.Count <= 64 && colors.LegacyEventColors.All(x =>
            x.Key.Length is > 0 and <= 8 && x.Key.All(char.IsAsciiDigit) && GoogleProtocol.ValidRgb(x.Value))));
    private static void Validate(GoogleOutboxState s)
    {
        if (s.Version != GoogleOutbox.StoreVersion || s.Cache == null || s.Pending == null ||
            (s.Marker != null && !GoogleProtocol.ValidMarker(s.Marker)) ||
            (s.Colors != null && (s.Target == null || !ValidColors(s.Colors))) ||
            (s.Target == null ? s.Pending.Length != 0 || s.Cache.Length != 0 : !ValidTarget(s.Target) || s.Target.Marker != s.Marker) ||
            s.Cache.Length > Limit || s.Cache.Any(x => !ValidEvent(x)) ||
            s.Cache.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != s.Cache.Length ||
            s.Pending.Length > Limit || s.Pending.Any(x => x == null || !ValidText(x.Id, 1024) ||
                x.Status is not (GoogleRowStatus.PendingCreate or GoogleRowStatus.PendingEdit or GoogleRowStatus.PendingDelete or GoogleRowStatus.Conflict) ||
                (x.Local != null && !ValidFields(x.Local)) ||
                !ValidLabelEdit(x.EventLabelId, x.LabelDefinition) ||
                (x.Status == GoogleRowStatus.PendingDelete && x.EventLabelId != null) ||
                (x.Original != null && (!ValidEvent(x.Original) || x.Original.Id != x.Id)) ||
                (x.Conflict != null && (!ValidEvent(x.Conflict) || x.Conflict.Id != x.Id)) ||
                (x.Status == GoogleRowStatus.PendingCreate && (x.Local == null || x.Key == null)) ||
                (x.Status == GoogleRowStatus.PendingEdit && (x.Local == null || x.Original == null)) ||
                (x.Status == GoogleRowStatus.PendingDelete && x.Original == null)) ||
            s.Pending.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != s.Pending.Length)
            throw Error(GoogleFailure.Invalid);
    }
    private void Commit(GoogleOutboxState s)
    {
        lock (_gate)
        {
            Validate(s);
            try { _store.Save(s); _state = s; }
            catch (Exception ex) when (Storage(ex)) { _writable = false; throw Error(GoogleFailure.Storage); }
        }
    }
    private void Ready(bool bound)
    {
        if (!_writable) throw Error(GoogleFailure.Storage);
        if (_syncing) throw Error(GoogleFailure.Conflict);
        if (bound && _state.Target == null) throw Error(GoogleFailure.Invalid);
    }
    internal string PrepareTargetCreation()
    {
        lock (_gate)
        {
            Ready(false);
            if (_state.Target != null) throw Error(GoogleFailure.Conflict);
            if (_state.Marker == null) Commit(_state with { Marker = "dp05-" + Guid.NewGuid().ToString("N") });
            return _state.Marker!;
        }
    }
    internal void Bind(GoogleTarget target)
    {
        lock (_gate)
        {
            Ready(false);
            if (!ValidTarget(target) || _state.Marker != target.Marker) throw Error(GoogleFailure.Invalid);
            if (_state.Target == target) return;
            if (_state.Target != null) throw Error(GoogleFailure.Conflict);
            Commit(_state with { Target = target });
        }
    }
    private GoogleOutboxItem? Pending(string id) => _state.Pending.FirstOrDefault(x => x.Id == id);
    private GoogleRemoteEvent? Current(string id) => _state.Cache.FirstOrDefault(x => x.Id == id && !x.Cancelled);
    private void SetPending(string id, GoogleOutboxItem? replacement)
    {
        var next = _state.Pending.Where(x => x.Id != id);
        Commit(_state with { Pending = replacement == null ? next.ToArray() : next.Append(replacement).ToArray() });
    }
    internal string Add(GoogleEventFields fields, string? eventLabelId = null, GoogleEventLabel? newLabel = null)
    {
        lock (_gate)
        {
            Ready(true);
            if (!ValidFields(fields) || !ValidLabelEdit(eventLabelId, newLabel)) throw Error(GoogleFailure.Invalid);
            string id = "d05" + Guid.NewGuid().ToString("N");
            SetPending(id, new(id, fields, null, GoogleRowStatus.PendingCreate, Guid.NewGuid().ToString("N"),
                EventLabelId: eventLabelId, LabelDefinition: newLabel));
            return id;
        }
    }
    internal void Edit(string id, GoogleEventFields fields, string? eventLabelId = null, GoogleEventLabel? newLabel = null)
    {
        lock (_gate)
        {
            Ready(true);
            if (!ValidFields(fields) || !ValidLabelEdit(eventLabelId, newLabel)) throw Error(GoogleFailure.Invalid);
            var pending = Pending(id);
            PutEdit(id, fields, pending, eventLabelId ?? pending?.EventLabelId,
                eventLabelId == null ? pending?.LabelDefinition : newLabel);
        }
    }
    // null drops only the queued label change; "" explicitly removes the provider label.
    internal void SetEventLabel(string id, string? eventLabelId, GoogleEventLabel? newLabel = null)
    {
        lock (_gate)
        {
            Ready(true);
            if (!ValidLabelEdit(eventLabelId, newLabel)) throw Error(GoogleFailure.Invalid);
            var pending = Pending(id);
            var fields = pending?.Local ?? Current(id)?.Fields;
            if (fields == null) throw Error(GoogleFailure.Denied);
            PutEdit(id, fields, pending, eventLabelId, newLabel);
        }
    }
    private void PutEdit(string id, GoogleEventFields fields, GoogleOutboxItem? pending,
        string? eventLabelId, GoogleEventLabel? label)
    {
        if (pending?.Status == GoogleRowStatus.PendingCreate)
        {
            if (pending.Attempted) throw Error(GoogleFailure.Conflict);
            SetPending(id, pending with { Local = fields, EventLabelId = eventLabelId, LabelDefinition = label });
            return;
        }
        if (pending != null && pending.Status != GoogleRowStatus.PendingEdit) throw Error(GoogleFailure.Conflict);
        var original = pending?.Original ?? Current(id);
        if (original is not { Editable: true }) throw Error(GoogleFailure.Denied);
        if (eventLabelId == null && pending?.EventLabelId != null && fields == original.Fields)
        {
            SetPending(id, null);
            return;
        }
        SetPending(id, new(id, fields, original, GoogleRowStatus.PendingEdit, EventLabelId: eventLabelId, LabelDefinition: label));
    }
    internal void Delete(string id)
    {
        lock (_gate)
        {
            Ready(true);
            var pending = Pending(id);
            if (pending?.Status == GoogleRowStatus.PendingCreate)
            {
                if (pending.Attempted) throw Error(GoogleFailure.Conflict);
                SetPending(id, null); return;
            }
            if (pending != null && pending.Status != GoogleRowStatus.PendingEdit) throw Error(GoogleFailure.Conflict);
            var original = pending?.Original ?? Current(id);
            if (original is not { Editable: true }) throw Error(GoogleFailure.Denied);
            SetPending(id, new(id, null, original, GoogleRowStatus.PendingDelete));
        }
    }
    private void Finish(string id, GoogleRemoteEvent? remote)
    {
        var cache = _state.Cache.Where(x => x.Id != id);
        Commit(_state with { Cache = remote == null || remote.Cancelled ? cache.ToArray() : cache.Append(remote).ToArray(),
            Pending = _state.Pending.Where(x => x.Id != id).ToArray() });
    }
    internal void UseRemote(string id)
    {
        lock (_gate)
        {
            Ready(true);
            if (Pending(id) is not { Status: GoogleRowStatus.Conflict }) throw Error(GoogleFailure.Invalid);
            // Cache may be fresher than the snapshot saved when the conflict occurred.
            Finish(id, Current(id));
        }
    }
    internal void UseReviewedRemote(GoogleSyncRow row)
    {
        lock (_gate)
        {
            Ready(true);
            var current = Current(row.Id);
            if (row.Status != GoogleRowStatus.Conflict || Pending(row.Id) is not { Status: GoogleRowStatus.Conflict } op ||
                op.Conflict != row.Remote || (row.Remote is { Cancelled: false } ? row.Remote : null) != current)
                throw Error(GoogleFailure.Conflict);
            Finish(row.Id, current);
        }
    }

    private static GoogleRemoteEvent Response(string id, GoogleRemoteEvent remote)
    {
        if (!ValidEvent(remote) || remote.Id != id || remote.Cancelled) throw Error(GoogleFailure.Invalid);
        return remote;
    }
    private async Task<GoogleCalendarColors?> RefreshColorsAsync(IGoogleCalendarApi api, GoogleTarget target, CancellationToken token)
    {
        try
        {
            var result = await api.ReadColorsAsync(target, token);
            lock (_gate)
            {
                if (result == null)
                {
                    _labelCheck = new(GoogleLabelAccess.MetadataUnavailable);
                    return _state.Colors;
                }
                if (!ValidColors(result))
                {
                    _labelCheck = new(GoogleLabelAccess.MetadataInvalid, GoogleFailure.Invalid);
                    return _state.Colors;
                }
                _labelCheck = GoogleLabelCheck.From(result);
                return result with
                {
                    LegacyEventColors = result.LegacyEventColors ?? _state.Colors?.LegacyEventColors,
                    CalendarColor = result.CalendarColor ?? _state.Colors?.CalendarColor
                };
            }
        }
        catch (GoogleSyncException error)
        {
            // Cached colors remain useful for display; stale roles do not enable new label edits.
            lock (_gate)
            {
                _labelCheck = new(error.Kind == GoogleFailure.Invalid ? GoogleLabelAccess.MetadataInvalid :
                    GoogleLabelAccess.MetadataUnavailable, error.Kind);
                return _state.Colors;
            }
        }
    }
    internal (DateTimeOffset? LastSuccess, GoogleFailure? LastFailure) Health
    {
        get { lock (_gate) return (_state.LastSuccess, _state.LastFailure); }
    }

    internal bool CanKeepLocal(GoogleSyncRow row)
    {
        lock (_gate) return row.Status == GoogleRowStatus.Conflict &&
            Pending(row.Id) is { Key: null } && row.Remote is { Editable: true } remote &&
            GoogleCalendarApi.SafeETag(remote.ETag) && remote == Current(row.Id);
    }

    internal void KeepLocal(GoogleSyncRow row)
    {
        lock (_gate)
        {
            Ready(true);
            if (!CanKeepLocal(row) || Pending(row.Id) is not { Status: GoogleRowStatus.Conflict } op ||
                op.Conflict != row.Remote || op.Local != row.Local)
                throw Error(GoogleFailure.Conflict);
            SetPending(row.Id, op with { Original = row.Remote, Conflict = null, Failure = null,
                Status = op.Local == null ? GoogleRowStatus.PendingDelete : GoogleRowStatus.PendingEdit });
        }
    }

    internal async Task VerifyReconnectBindingAsync(IGoogleCalendarApi candidate, CancellationToken token)
    {
        GoogleTarget? bound;
        lock (_gate) bound = _state.Target;
        if (bound == null) return;
        try
        {
            var recovered = await candidate.RecoverTargetAsync(bound.Id, bound.Marker, token).ConfigureAwait(false);
            if (recovered != bound) throw Error(GoogleFailure.Denied);
        }
        catch (GoogleSyncException error) when (error.Kind == GoogleFailure.Missing)
        {
            throw Error(GoogleFailure.Denied);
        }
    }

    internal void AcknowledgeReconnected()
    {
        lock (_gate)
            if (_state.LastFailure == GoogleFailure.Authorization)
                Commit(_state with { LastFailure = null });
    }

    internal async Task<GoogleSyncReport> SyncAsync(IGoogleCalendarApi api, CancellationToken token,
        string? onlyId = null, bool readOnly = false, bool allowLabelDefinitions = true)
    {
        GoogleTarget target;
        lock (_gate) { Ready(true); target = _state.Target!; _syncing = true; }
        try
        {
            var confirmed = await api.RecoverTargetAsync(target.Id, target.Marker, token);
            if (confirmed != target) throw Error(GoogleFailure.Denied);
            var snapshot = await api.ListAsync(target, token);
            if (snapshot == null || snapshot.Count > Limit) throw Error(GoogleFailure.Invalid);
            token.ThrowIfCancellationRequested();
            var colors = await RefreshColorsAsync(api, target, token);
            token.ThrowIfCancellationRequested();
            var remoteById = new Dictionary<string, GoogleRemoteEvent>(StringComparer.Ordinal);
            foreach (var remote in snapshot)
                if (!ValidEvent(remote) || !remoteById.TryAdd(remote.Id, remote)) throw Error(GoogleFailure.Invalid);
            var pending = (GoogleOutboxItem[])_state.Pending.Clone();
            for (int index = 0; index < pending.Length; index++)
            {
                var review = pending[index];
                if (review.Status != GoogleRowStatus.Conflict) continue;
                if (!remoteById.TryGetValue(review.Id, out var latest) && review.Conflict is { Cancelled: false })
                {
                    // Absence from a collection is not deletion. Confirm on the bound target before
                    // showing "deleted" or letting decisions be made against a different revision.
                    latest = await api.ReadAsync(target, review.Id, token);
                    if (latest != null)
                    {
                        if (!ValidEvent(latest) || latest.Id != review.Id) throw Error(GoogleFailure.Invalid);
                        remoteById.Add(review.Id, latest);
                    }
                }
                else if (latest == null && review.Conflict is { Cancelled: true } tombstone)
                    latest = tombstone;
                pending[index] = review with { Conflict = latest };
            }
            token.ThrowIfCancellationRequested();
            // Refresh only the provider side of the review. The local changes stay queued until
            // the user reviews the matching snapshot and explicitly chooses a version.
            Commit(_state with { Cache = remoteById.Values.ToArray(), Colors = colors, Pending = pending });
            if (readOnly)
                return new(0, _state.Pending.Count(x => x.Status == GoogleRowStatus.Conflict), 0);
            int pushed = 0, heldLabels = 0;
            bool labelCreated = false;
            foreach (var op in _state.Pending)
            {
                token.ThrowIfCancellationRequested();
                if (op.Status == GoogleRowStatus.Conflict || (onlyId != null && op.Id != onlyId)) continue;
                if ((!allowLabelDefinitions && op.LabelDefinition != null) || (op.EventLabelId != null && (!LabelCheck.CanAssign ||
                    (op.LabelDefinition != null && LabelCheck.Access is GoogleLabelAccess.ExistingOnly or GoogleLabelAccess.NoStrongValidator))))
                {
                    // Keep the whole edit intact; never silently upload its ordinary fields while dropping the color.
                    heldLabels++;
                    continue;
                }
                bool beganInsert = false;
                try
                {
                    GoogleRemoteEvent? remote = null;
                    switch (op.Status)
                    {
                        case GoogleRowStatus.PendingCreate:
                            if (op.LabelDefinition != null)
                            {
                                await api.EnsureLabelAsync(target, op.LabelDefinition, token);
                                labelCreated = true;
                            }
                            if (!op.Attempted)
                            {
                                SetPending(op.Id, op with { Attempted = true });
                                beganInsert = true;
                            }
                            try
                            {
                                remote = Response(op.Id, op.EventLabelId == null
                                    ? await api.InsertAsync(target, op.Id, op.Local!, op.Key!, token)
                                    : await api.InsertWithLabelAsync(target, op.Id, op.Local!, op.Key!, op.EventLabelId, token));
                            }
                            catch (GoogleSyncException ex) when (ex.Kind == GoogleFailure.Duplicate)
                            {
                                remote = await api.ReadAsync(target, op.Id, token);
                                if (remote == null || remote.Cancelled || remote.MutationKey != op.Key || remote.Fields != op.Local)
                                    throw Error(GoogleFailure.Conflict);
                                remote = Response(op.Id, remote);
                            }
                            if (remote.MutationKey != op.Key || (op.EventLabelId != null &&
                                !GoogleProtocol.LabelMatches(remote.EventLabelId, op.EventLabelId)))
                                throw Error(GoogleFailure.Conflict);
                            break;
                        case GoogleRowStatus.PendingEdit:
                            if (op.LabelDefinition != null)
                            {
                                var current = Current(op.Id);
                                if (current is not { Editable: true } || current.ETag != op.Original!.ETag)
                                    throw Error(GoogleFailure.Conflict); // Don't create an unused label for an already-stale edit.
                                await api.EnsureLabelAsync(target, op.LabelDefinition, token);
                                labelCreated = true;
                            }
                            remote = Response(op.Id, op.EventLabelId == null
                                ? await api.PatchAsync(target, op.Id, op.Original!.ETag, op.Local!, token)
                                : await api.PatchLabelAsync(target, op.Id, op.Original!.ETag,
                                    op.Local == op.Original.Fields ? null : op.Local, op.EventLabelId, token));
                            if (op.EventLabelId != null && !GoogleProtocol.LabelMatches(remote.EventLabelId, op.EventLabelId))
                                throw Error(GoogleFailure.Conflict);
                            break;
                        case GoogleRowStatus.PendingDelete:
                            await api.DeleteAsync(target, op.Id, op.Original!.ETag, token);
                            break;
                    }
                    lock (_gate) Finish(op.Id, remote);
                    pushed++;
                }
                catch (GoogleSyncException ex) when (op.EventLabelId != null && ex.LabelRoleCheck)
                {
                    lock (_gate)
                    {
                        // This typed failure can only be raised before sending the event write.
                        // Never clear an earlier attempt marker after a possibly successful older write.
                        if (beganInsert) SetPending(op.Id, op);
                        _labelCheck = new(GoogleLabelAccess.RoleUnavailable, ex.Kind, _labelCheck.LegacyPaletteFailure);
                    }
                    heldLabels++;
                }
                catch (GoogleSyncException ex) when (ex.Kind is GoogleFailure.Conflict or GoogleFailure.Missing or GoogleFailure.Duplicate)
                {
                    var latest = await api.ReadAsync(target, op.Id, token);
                    if (latest != null && (!ValidEvent(latest) || latest.Id != op.Id)) throw Error(GoogleFailure.Invalid);
                    lock (_gate)
                    {
                        if (op.Status == GoogleRowStatus.PendingDelete && (latest == null || latest.Cancelled))
                        { Finish(op.Id, null); pushed++; continue; }
                        var conflict = op with { Status = GoogleRowStatus.Conflict, Conflict = latest, Failure = null };
                        var cache = _state.Cache.Where(x => x.Id != op.Id);
                        Commit(_state with {
                            Cache = latest == null || latest.Cancelled ? cache.ToArray() : cache.Append(latest).ToArray(),
                            Pending = _state.Pending.Select(x => x.Id == op.Id ? conflict : x).ToArray() });
                    }
                }
                catch (GoogleSyncException ex) when (ex.Kind != GoogleFailure.Storage)
                {
                    lock (_gate)
                        if (Pending(op.Id) is { } existing) SetPending(op.Id, existing with { Failure = ex.Kind });
                    throw;
                }

            }
            if (labelCreated)
            {
                var latestColors = await RefreshColorsAsync(api, target, token);
                if (!ReferenceEquals(latestColors, _state.Colors)) Commit(_state with { Colors = latestColors });
            }
            int conflicts = _state.Pending.Count(x => x.Status == GoogleRowStatus.Conflict);
            Commit(_state with { LastFailure = null,
                LastSuccess = conflicts == 0 && heldLabels == 0 && _state.Pending.Length == 0
                    ? DateTimeOffset.UtcNow : _state.LastSuccess });
            return new(pushed, conflicts, heldLabels);
        }
        catch (GoogleSyncException ex) when (ex.Kind != GoogleFailure.Storage)
        {
            Commit(_state with { LastFailure = ex.Kind });
            throw;
        }
        finally { lock (_gate) _syncing = false; }
    }
}
