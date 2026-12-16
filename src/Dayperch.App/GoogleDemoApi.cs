// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Dayperch.App;

// An explicit offline tutorial. It does not delegate to the live provider or accept credentials.
internal sealed class GoogleDemoApi : IGoogleCalendarApi
{
    private readonly Dictionary<string, GoogleRemoteEvent> _events = new(StringComparer.Ordinal);
    private GoogleTarget? _target;
    private readonly Dictionary<string, GoogleEventLabel> _labels = new(StringComparer.Ordinal)
    {
        ["09b813c9-04cf-4a3f-a89b-7197ceb3c06e"] = new("09b813c9-04cf-4a3f-a89b-7197ceb3c06e", "#3C83A6", "Design review"),
        ["7b1cad82-7163-4f7e-86a2-0389ddd79712"] = new("7b1cad82-7163-4f7e-86a2-0389ddd79712", "#8266AF", "Focus time")
    };
    private const string DemoLabel = "09b813c9-04cf-4a3f-a89b-7197ceb3c06e";
    private int _sequence;
    private string NextTag() => $"\"demo-{++_sequence}\"";

    public Task<GoogleTarget> CreateTargetAsync(string marker, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_target != null || !GoogleProtocol.ValidMarker(marker)) throw new GoogleSyncException(GoogleFailure.Invalid);
        _target = new GoogleTarget("fictional-demo-calendar@example.invalid", GoogleProtocol.TestCalendarName, marker);
        var start = DateTimeOffset.Now.AddHours(1);
        _events.Add("fictionalmeeting", new GoogleRemoteEvent("fictionalmeeting", NextTag(),
            new GoogleEventFields("Sample event from the phone", start, start.AddHours(1)), true, EventLabelId: DemoLabel));
        return Task.FromResult(_target);
    }

    public Task<GoogleTarget> RecoverTargetAsync(string id, string marker, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Check(new GoogleTarget(id, "", marker), cancellationToken);
        return Task.FromResult(_target!);
    }

    private void Check(GoogleTarget target, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_target == null || _target.Id != target.Id || _target.Marker != target.Marker)
            throw new GoogleSyncException(GoogleFailure.Denied);
    }

    public Task<IReadOnlyList<GoogleRemoteEvent>> ListAsync(GoogleTarget target, CancellationToken cancellationToken)
    {
        Check(target, cancellationToken);
        return Task.FromResult<IReadOnlyList<GoogleRemoteEvent>>(_events.Values.ToArray());
    }

    public Task<GoogleRemoteEvent?> ReadAsync(GoogleTarget target, string id, CancellationToken cancellationToken)
    {
        Check(target, cancellationToken);
        return Task.FromResult(_events.GetValueOrDefault(id));
    }

    public Task<GoogleRemoteEvent> InsertAsync(GoogleTarget target, string id, GoogleEventFields fields, string mutationKey,
        CancellationToken cancellationToken)
    {
        Check(target, cancellationToken);
        if (_events.ContainsKey(id)) throw new GoogleSyncException(GoogleFailure.Duplicate);
        var item = new GoogleRemoteEvent(id, NextTag(), fields, true, mutationKey);
        _events.Add(id, item);
        return Task.FromResult(item);
    }

    public Task<GoogleCalendarColors?> ReadColorsAsync(GoogleTarget target, CancellationToken ct)
    {
        Check(target, ct);
        return Task.FromResult<GoogleCalendarColors?>(new GoogleCalendarColors("\"demo-colors\"", "owner", _labels.Values.ToArray(),
            "#41806F", new Dictionary<string, string> { ["1"] = "#778AC6" }));
    }

    public Task EnsureLabelAsync(GoogleTarget target, GoogleEventLabel label, CancellationToken ct)
    {
        Check(target, ct);
        if (!GoogleProtocol.ValidLabel(label)) throw new GoogleSyncException(GoogleFailure.Invalid);
        if (_labels.TryGetValue(label.Id, out var existing))
        {
            if (existing != label) throw new GoogleSyncException(GoogleFailure.Conflict);
        }
        else
        {
            if (_labels.Count >= 200) throw new GoogleSyncException(GoogleFailure.Denied);
            _labels.Add(label.Id, label);
        }
        return Task.CompletedTask;
    }

    public async Task<GoogleRemoteEvent> InsertWithLabelAsync(GoogleTarget target, string id, GoogleEventFields fields,
        string mutationKey, string eventLabelId, CancellationToken ct)
    {
        Check(target, ct);
        CheckLabel(eventLabelId);
        var item = (await InsertAsync(target, id, fields, mutationKey, ct)) with
        { EventLabelId = eventLabelId.Length == 0 ? null : eventLabelId };
        _events[id] = item;
        return item;
    }

    public Task<GoogleRemoteEvent> PatchLabelAsync(GoogleTarget target, string id, string etag, GoogleEventFields? fields,
        string eventLabelId, CancellationToken ct)
    {
        Check(target, ct);
        CheckLabel(eventLabelId);
        var old = Match(id, etag);
        var item = old with { ETag = NextTag(), Fields = fields ?? old.Fields,
            EventLabelId = eventLabelId.Length == 0 ? null : eventLabelId };
        _events[id] = item;
        return Task.FromResult(item);
    }

    private void CheckLabel(string id)
    {
        if (id.Length != 0 && !_labels.ContainsKey(id)) throw new GoogleSyncException(GoogleFailure.Denied);
    }

    private GoogleRemoteEvent Match(string id, string etag)
    {
        if (!_events.TryGetValue(id, out var row)) throw new GoogleSyncException(GoogleFailure.Missing);
        if (row.ETag != etag) throw new GoogleSyncException(GoogleFailure.Conflict);
        return row;
    }

    public Task<GoogleRemoteEvent> PatchAsync(GoogleTarget target, string id, string etag, GoogleEventFields fields,
        CancellationToken cancellationToken)
    {
        Check(target, cancellationToken);
        var updated = Match(id, etag) with { Fields = fields, ETag = NextTag() };
        _events[id] = updated;
        return Task.FromResult(updated);
    }

    public Task DeleteAsync(GoogleTarget target, string id, string etag, CancellationToken cancellationToken)
    {
        Check(target, cancellationToken);
        _ = Match(id, etag);
        _events.Remove(id);
        return Task.CompletedTask;
    }

    internal void MoveFromPhone(string id)
    {
        if (!_events.TryGetValue(id, out var row) || row.Fields == null) return;
        _events[id] = row with
        {
            Fields = row.Fields with { Start = row.Fields.Start.AddMinutes(30), End = row.Fields.End.AddMinutes(30) },
            ETag = NextTag()
        };
    }
}
