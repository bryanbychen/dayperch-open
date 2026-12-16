// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Dayperch.App;

internal sealed class GoogleCalendarApi : IGoogleCalendarApi, IDisposable
{
    private const string Endpoint = "https://www.googleapis.com/calendar/v3/";
    private const string PrivateKey = "dayperchMutationKey";
    private const int MaxBody = 2 * 1024 * 1024;
    private readonly HttpClient _http;
    private readonly Func<CancellationToken, Task<string>> _token;

    internal GoogleCalendarApi(Func<CancellationToken, Task<string>> getAccessToken)
        : this(getAccessToken, new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { }

    internal GoogleCalendarApi(Func<CancellationToken, Task<string>> getAccessToken, HttpMessageHandler handler)
    {
        _token = getAccessToken;
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public void Dispose() => _http.Dispose();

    public async Task<GoogleTarget> CreateTargetAsync(string marker, CancellationToken ct)
    {
        CheckMarker(marker);
        using var json = await Send(HttpMethod.Post, "calendars", new
        {
            summary = GoogleProtocol.TestCalendarName,
            description = GoogleProtocol.CalendarDescription(marker)
        }, null, ct);
        return ParseTarget(json.RootElement, null, marker);
    }

    public async Task<GoogleTarget> RecoverTargetAsync(string id, string marker, CancellationToken ct)
    {
        CheckMarker(marker);
        using var json = await Send(HttpMethod.Get, Calendar(id), null, null, ct);
        return ParseTarget(json.RootElement, id, marker);
    }

    public async Task<IReadOnlyList<GoogleRemoteEvent>> ListAsync(GoogleTarget target, CancellationToken ct)
    {
        var path = await VerifiedEvents(target, ct);
        var rows = new List<GoogleRemoteEvent>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        string token = "";
        for (int i = 0; i < 40; i++)
        {
            var cursor = token.Length == 0 ? "" : "&pageToken=" + Uri.EscapeDataString(token);
            using var json = await Send(HttpMethod.Get, path + "?maxResults=250&showDeleted=true&singleEvents=false" + cursor, null, null, ct);
            var root = json.RootElement;
            if (String(root, "kind") != "calendar#events") throw Fail(GoogleFailure.Invalid);
            if (root.TryGetProperty("items", out var items))
            {
                if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > 250) throw Fail(GoogleFailure.Invalid);
                foreach (var item in items.EnumerateArray())
                {
                    var row = ParseEvent(item);
                    if (!ids.Add(row.Id)) throw Fail(GoogleFailure.Invalid);
                    rows.Add(row);
                }
            }
            if (!root.TryGetProperty("nextPageToken", out var more)) return rows;
            token = more.ValueKind == JsonValueKind.String ? more.GetString() ?? "" : "";
            if (token.Length is < 1 or > 4096 || !tokens.Add(token)) throw Fail(GoogleFailure.Invalid);
        }
        throw Fail(GoogleFailure.Invalid);
    }

    public async Task<GoogleRemoteEvent?> ReadAsync(GoogleTarget target, string id, CancellationToken ct)
    {
        var path = await VerifiedEvents(target, ct);
        return await ReadEvent(path, id, ct);
    }

    private async Task<GoogleRemoteEvent?> ReadEvent(string path, string id, CancellationToken ct)
    {
        try
        {
            using var json = await Send(HttpMethod.Get, Event(path, id), null, null, ct);
            return ParseEvent(json.RootElement, id);
        }
        catch (GoogleSyncException ex) when (ex.Kind == GoogleFailure.Missing) { return null; }
    }

    public Task<GoogleRemoteEvent> InsertAsync(GoogleTarget target, string id, GoogleEventFields fields, string mutationKey,
        CancellationToken ct) => InsertCoreAsync(target, id, fields, mutationKey, null, ct);

    public Task<GoogleRemoteEvent> InsertWithLabelAsync(GoogleTarget target, string id, GoogleEventFields fields, string mutationKey,
        string eventLabelId, CancellationToken ct) => InsertCoreAsync(target, id, fields, mutationKey, eventLabelId, ct);

    private async Task<GoogleRemoteEvent> InsertCoreAsync(GoogleTarget target, string id, GoogleEventFields fields,
        string mutationKey, string? eventLabelId, CancellationToken ct)
    {
        if (id.Length is < 5 or > 1024 || id.Any(c => !(c is >= '0' and <= '9' or >= 'a' and <= 'v'))
            || mutationKey.Length is < 1 or > 128 || mutationKey.Any(char.IsControl))
            throw Fail(GoogleFailure.Invalid);
        CheckFields(fields);
        var path = await VerifiedEvents(target, ct);
        if (eventLabelId != null) await CheckWritableLabel(target, eventLabelId, ct);
        var payload = EventPayload(fields, eventLabelId);
        payload["id"] = id;
        payload["extendedProperties"] = new { @private = new Dictionary<string, string> { [PrivateKey] = mutationKey } };
        using var json = await Send(HttpMethod.Post, path + EventQuery(eventLabelId), payload, null, ct);
        var row = ParseEvent(json.RootElement, id);
        if (!row.Editable || !string.Equals(row.MutationKey, mutationKey, StringComparison.Ordinal))
            throw Fail(GoogleFailure.Invalid);
        if (eventLabelId != null && !GoogleProtocol.LabelMatches(row.EventLabelId, eventLabelId)) throw Fail(GoogleFailure.Conflict);
        return row;
    }

    public Task<GoogleRemoteEvent> PatchAsync(GoogleTarget target, string id, string etag, GoogleEventFields fields, CancellationToken ct) =>
        PatchCoreAsync(target, id, etag, fields, null, ct);

    public Task<GoogleRemoteEvent> PatchLabelAsync(GoogleTarget target, string id, string etag, GoogleEventFields? fields,
        string eventLabelId, CancellationToken ct) => PatchCoreAsync(target, id, etag, fields, eventLabelId, ct);

    private async Task<GoogleRemoteEvent> PatchCoreAsync(GoogleTarget target, string id, string etag,
        GoogleEventFields? fields, string? eventLabelId, CancellationToken ct)
    {
        if (fields != null) CheckFields(fields);
        if (fields == null && eventLabelId == null) throw Fail(GoogleFailure.Invalid);
        var path = await VerifiedEvents(target, ct);
        var (current, raw) = await CheckWrite(path, id, etag, ct);
        if (eventLabelId != null) await CheckWritableLabel(target, eventLabelId, ct);
        var payload = EventPayload(fields, eventLabelId, current.Fields, raw);
        if (payload.Count == 0) return current;
        using var json = await Send(HttpMethod.Patch, Event(path, id) + EventQuery(eventLabelId), payload, etag, ct);
        var row = ParseEvent(json.RootElement, id);
        if (!row.Editable || (eventLabelId != null && !GoogleProtocol.LabelMatches(row.EventLabelId, eventLabelId)))
            throw Fail(GoogleFailure.Conflict);
        return row;
    }

    private static string EventQuery(string? label) => label == null ? "?sendUpdates=none" : "?sendUpdates=none&eventLabelVersion=1";

    private static Dictionary<string, object> EventPayload(GoogleEventFields? fields, string? label,
        GoogleEventFields? previous = null, JsonElement raw = default)
    {
        var payload = new Dictionary<string, object>();
        if (fields != null)
        {
            if (fields.Title != previous?.Title) payload["summary"] = fields.Title;
            if (fields.Start != previous?.Start) payload["start"] = ReplaceTime(raw, "start", fields.Start);
            if (fields.End != previous?.End) payload["end"] = ReplaceTime(raw, "end", fields.End);
        }
        if (label != null) payload["eventLabelId"] = label;
        return payload;
    }

    public async Task DeleteAsync(GoogleTarget target, string id, string etag, CancellationToken ct)
    {
        var path = await VerifiedEvents(target, ct);
        await CheckWrite(path, id, etag, ct);
        using var _ = await Send(HttpMethod.Delete, Event(path, id) + "?sendUpdates=none", null, etag, ct, true);
    }

    private async Task<(GoogleRemoteEvent Row, JsonElement Raw)> CheckWrite(string path, string id, string etag, CancellationToken ct)
    {
        if (!SafeETag(etag)) throw Fail(GoogleFailure.Invalid);
        using var json = await Send(HttpMethod.Get, Event(path, id), null, null, ct);
        var current = ParseEvent(json.RootElement, id);
        if (current.Cancelled) throw Fail(GoogleFailure.Missing);
        if (!current.Editable || !string.Equals(current.ETag, etag, StringComparison.Ordinal))
            throw Fail(GoogleFailure.Conflict);
        return (current, json.RootElement.Clone());
    }

    private async Task<string> VerifiedEvents(GoogleTarget target, CancellationToken ct)
    {
        if (target.Name != GoogleProtocol.TestCalendarName ||
            await RecoverTargetAsync(target.Id, target.Marker, ct) != target)
            throw Fail(GoogleFailure.Denied);
        return Calendar(target.Id) + "/events";
    }

    public async Task<GoogleCalendarColors?> ReadColorsAsync(GoogleTarget target, CancellationToken ct)
    {
        using var calendar = await ReadVerifiedCalendar(target, ct);
        // CalendarList permissions can differ from the permissions of the actual calendar.
        // Only the bound calendar's Events.list role authorizes event or label operations.
        var (role, roleFailure) = await ReadLabelRole(target, ct);
        var calendarColor = await ReadOptionalCalendarColor(target, ct);
        var palette = new Dictionary<string, string>(StringComparer.Ordinal);
        GoogleFailure? paletteFailure = null;
        try
        {
            using var result = await Send(HttpMethod.Get, "colors", null, null, ct);
            if (Object(result.RootElement, "event", out var events))
                foreach (var color in events.EnumerateObject())
                    if (SafeColorId(color.Name) && String(color.Value, "background") is { } rgb && GoogleProtocol.ValidRgb(rgb))
                        palette.TryAdd(color.Name, rgb);
        }
        catch (GoogleSyncException e)
        {
            // This optional legacy palette can fail (including authorization on this endpoint)
            // without invalidating a role or label dictionary that we already verified.
            paletteFailure = e.Kind;
        }
        return new(String(calendar.RootElement, "etag") ?? "", role, ReadLabelDefinitions(calendar.RootElement),
            calendarColor, palette.Count > 0 ? palette : null)
        {
            RoleReadFailure = roleFailure, LegacyPaletteFailure = paletteFailure
        };
    }

    private async Task<JsonDocument> ReadVerifiedCalendar(GoogleTarget target, CancellationToken ct)
    {
        CheckMarker(target.Marker);
        if (target.Name != GoogleProtocol.TestCalendarName) throw Fail(GoogleFailure.Denied);
        var calendar = await Send(HttpMethod.Get, Calendar(target.Id), null, null, ct);
        try
        {
            if (String(calendar.RootElement, "summary") != target.Name ||
                ParseTarget(calendar.RootElement, target.Id, target.Marker) != target)
                throw Fail(GoogleFailure.Denied);
            return calendar;
        }
        catch { calendar.Dispose(); throw; }
    }

    // Call only after verifying the marker and exact calendar ID on Google's Calendar resource.
    private async Task<(string? Role, GoogleFailure? Failure)> ReadLabelRole(GoogleTarget target, CancellationToken ct)
    {
        try
        {
            using var result = await Send(HttpMethod.Get, Calendar(target.Id) + "/events?fields=accessRole&maxResults=1",
                null, null, ct, smallMetadata: true);
            var body = result.RootElement;
            if (body.ValueKind != JsonValueKind.Object) throw Fail(GoogleFailure.Invalid);
            var properties = body.EnumerateObject();
            if (!properties.MoveNext() || !properties.Current.NameEquals("accessRole") ||
                properties.Current.Value.ValueKind != JsonValueKind.String)
                throw Fail(GoogleFailure.Invalid);
            var role = properties.Current.Value.GetString();
            if (properties.MoveNext() ||
                role is not ("none" or "freeBusyReader" or "reader" or "writerWithoutPrivateAccess" or "writer" or "owner"))
                throw Fail(GoogleFailure.Invalid);
            return (role, null);
        }
        catch (GoogleSyncException e) { return (null, e.Kind); }
    }

    private async Task<string?> ReadOptionalCalendarColor(GoogleTarget target, CancellationToken ct)
    {
        try
        {
            using var result = await Send(HttpMethod.Get, "users/me/calendarList/" + Segment(target.Id) +
                "?fields=id%2CbackgroundColor", null, null, ct, smallMetadata: true);
            if (String(result.RootElement, "id") != target.Id) return null;
            var color = String(result.RootElement, "backgroundColor");
            return GoogleProtocol.ValidRgb(color) ? color : null;
        }
        catch (GoogleSyncException) { return null; }
    }

    private async Task CheckWritableLabel(GoogleTarget target, string eventLabelId, CancellationToken ct)
    {
        if (eventLabelId.Length != 0 && !GoogleProtocol.ValidLabelId(eventLabelId)) throw Fail(GoogleFailure.Invalid);
        var (role, roleFailure) = await ReadLabelRole(target, ct);
        if (role is not ("owner" or "writer" or "writerWithoutPrivateAccess"))
            throw new GoogleSyncException(roleFailure ?? GoogleFailure.Denied, labelRoleCheck: true);
        if (eventLabelId.Length == 0) return;
        using var calendar = await ReadVerifiedCalendar(target, ct);
        if (!ReadLabelDefinitions(calendar.RootElement).Any(x => x.Id == eventLabelId)) throw Fail(GoogleFailure.Denied);
    }

    public async Task EnsureLabelAsync(GoogleTarget target, GoogleEventLabel label, CancellationToken ct)
    {
        if (!GoogleProtocol.ValidLabel(label)) throw Fail(GoogleFailure.Invalid);
        using var calendar = await ReadVerifiedCalendar(target, ct);
        var (role, roleFailure) = await ReadLabelRole(target, ct);
        if (role != "owner")
            throw new GoogleSyncException(roleFailure ?? GoogleFailure.Denied, labelRoleCheck: true);
        var etag = String(calendar.RootElement, "etag") ?? "";
        if (!SafeETag(etag)) throw Fail(GoogleFailure.Denied);
        var definitions = ReadLabelDefinitions(calendar.RootElement);
        var existing = definitions.FirstOrDefault(x => string.Equals(x.Id, label.Id, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            if (!SameLabel(existing, label)) throw Fail(GoogleFailure.Conflict);
            return;             // A retry after an uncertain PATCH must not duplicate a label.
        }
        if (definitions.Length >= 200) throw Fail(GoogleFailure.Denied);
        var props = new Dictionary<string, object>(StringComparer.Ordinal);
        var items = new List<object>();
        if (Object(calendar.RootElement, "labelProperties", out var oldProperties))
        {
            foreach (var property in oldProperties.EnumerateObject()) props[property.Name] = property.Value.Clone();
            if (Prop(oldProperties, "eventLabels", out var oldLabels))
                foreach (var item in oldLabels.EnumerateArray()) items.Add(item.Clone());
        }
        var entry = new Dictionary<string, string> { ["id"] = label.Id, ["backgroundColor"] = label.BackgroundColor };
        if (label.Name != null) entry["name"] = label.Name;
        items.Add(entry);
        props["eventLabels"] = items; // Google replaces the list, so copy every untouched raw entry.
        using var response = await Send(HttpMethod.Patch, Calendar(target.Id),
            new { labelProperties = props }, etag, ct);
        if (ParseTarget(response.RootElement, target.Id, target.Marker) != target ||
            !ReadLabelDefinitions(response.RootElement).Any(x => SameLabel(x, label)))
            throw Fail(GoogleFailure.Conflict);
    }

    private static bool SameLabel(GoogleEventLabel a, GoogleEventLabel b) =>
        a.Id == b.Id && string.Equals(a.BackgroundColor, b.BackgroundColor, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(a.Name ?? "", b.Name ?? "", StringComparison.Ordinal);

    private static GoogleEventLabel[] ReadLabelDefinitions(JsonElement calendar)
    {
        if (!Prop(calendar, "labelProperties", out var props)) return [];
        if (props.ValueKind != JsonValueKind.Object) throw Fail(GoogleFailure.Invalid);
        if (!Prop(props, "eventLabels", out var labels)) return [];
        if (labels.ValueKind != JsonValueKind.Array || labels.GetArrayLength() > 200) throw Fail(GoogleFailure.Invalid);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<GoogleEventLabel>();
        foreach (var item in labels.EnumerateArray())
        {
            var definition = new GoogleEventLabel(String(item, "id") ?? "", String(item, "backgroundColor") ?? "", String(item, "name"));
            if (!GoogleProtocol.ValidLabel(definition) || !ids.Add(definition.Id)) throw Fail(GoogleFailure.Invalid);
            result.Add(definition);
        }
        return result.ToArray();
    }

    private static bool SafeColorId(string? text) =>
        text is { Length: > 0 and <= 8 } && text.All(char.IsAsciiDigit);

    private static GoogleTarget ParseTarget(JsonElement item, string? expectedId, string marker)
    {
        var id = String(item, "id");
        if (id == null || (expectedId != null && !string.Equals(id, expectedId, StringComparison.Ordinal)) ||
            id.Equals("primary", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(String(item, "description"), GoogleProtocol.CalendarDescription(marker), StringComparison.Ordinal))
            throw Fail(GoogleFailure.Denied);
        _ = Calendar(id);
        return new GoogleTarget(id, String(item, "summary") ?? GoogleProtocol.TestCalendarName, marker);
    }

    private static GoogleRemoteEvent ParseEvent(JsonElement item, string? expectedId = null)
    {
        var id = String(item, "id") ?? throw Fail(GoogleFailure.Invalid);
        _ = Segment(id);
        if (expectedId != null && !string.Equals(id, expectedId, StringComparison.Ordinal)) throw Fail(GoogleFailure.Invalid);
        var etag = String(item, "etag") ?? "";
        var cancelled = String(item, "status") == "cancelled";
        string? mutation = null;
        if (Object(item, "extendedProperties", out var extended) && Object(extended, "private", out var privateValues))
            mutation = String(privateValues, PrivateKey);
        GoogleEventFields? fields = null;
        var title = String(item, "summary");
        if (title != null && TryOffset(item, "start", out var start) && TryOffset(item, "end", out var end) && start < end)
            fields = new GoogleEventFields(title, start, end);
        var status = String(item, "status");
        var type = String(item, "eventType");
        bool editable = !cancelled && status is "confirmed" or "tentative" && type is null or "default" &&
            fields is not null && ValidTitle(fields.Title) && SafeETag(etag) &&
            !HasProperty(item, "recurringEventId") && !HasProperty(item, "originalStartTime") &&
            !HasElements(item, "recurrence") && !HasElements(item, "attendees") && !True(item, "attendeesOmitted") &&
            !HasProperty(item, "conferenceData") && !HasProperty(item, "hangoutLink") &&
            !True(item, "locked") && !True(item, "endTimeUnspecified") &&
            (!Object(item, "organizer", out var organizer) || True(organizer, "self"));
        var label = String(item, "eventLabelId");
        var legacy = String(item, "colorId");
        return new GoogleRemoteEvent(id, etag, fields, editable, mutation, cancelled,
            label is { Length: > 0 and <= 128 } && !label.Any(char.IsControl) ? label : null,
            SafeColorId(legacy) ? legacy : null);
    }

    private static bool TryOffset(JsonElement item, string key, out DateTimeOffset value)
    {
        value = default;
        if (!Object(item, key, out var part) || HasProperty(part, "date")) return false;
        var text = String(part, "dateTime");
        return text is { Length: > 0 and < 65 } && Regex.IsMatch(text, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)) &&
            DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    private static object ReplaceTime(JsonElement row, string key, DateTimeOffset time)
    {
        var payload = new Dictionary<string, object>(StringComparer.Ordinal);
        if (Object(row, key, out var old))
            foreach (var property in old.EnumerateObject()) payload[property.Name] = property.Value.Clone();
        payload["dateTime"] = time.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffzzz", CultureInfo.InvariantCulture);
        return payload;
    }
    private static bool ValidTitle(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 180 && !value.Any(char.IsControl);
    private static void CheckFields(GoogleEventFields fields)
    {
        if (!ValidTitle(fields.Title) || fields.Start >= fields.End) throw Fail(GoogleFailure.Invalid);
    }

    private static bool Prop(JsonElement obj, string key, out JsonElement property)
    {
        property = default;
        return obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out property);
    }
    private static bool Object(JsonElement obj, string key, out JsonElement property) => Prop(obj, key, out property) && property.ValueKind == JsonValueKind.Object;
    private static string? String(JsonElement obj, string key) => Prop(obj, key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static bool True(JsonElement obj, string key) => Prop(obj, key, out var value) && value.ValueKind == JsonValueKind.True;
    private static bool HasProperty(JsonElement obj, string key) => Prop(obj, key, out _);
    private static bool HasElements(JsonElement obj, string key) => Prop(obj, key, out var value) && (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 0);
    internal static bool SafeETag(string value) => value.Length is > 2 and <= 512 && EntityTagHeaderValue.TryParse(value, out var tag) && tag is { IsWeak: false } && tag.Tag != "*";
    private static void CheckMarker(string marker) { if (!GoogleProtocol.ValidMarker(marker)) throw Fail(GoogleFailure.Invalid); }
    private static GoogleSyncException Fail(GoogleFailure kind) => new(kind);

    private static string Segment(string value)
    {
        if (value.Length is < 1 or > 1024 || value is "." or ".." || value.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '@' or '.' or '_' or '-' or '+')))
            throw Fail(GoogleFailure.Invalid);
        return Uri.EscapeDataString(value);
    }

    private static string Calendar(string id)
    {
        if (id.Equals("primary", StringComparison.OrdinalIgnoreCase)) throw Fail(GoogleFailure.Denied);
        return "calendars/" + Segment(id);
    }
    private static string Event(string path, string id) => path + "/" + Segment(id);

    private async Task<JsonDocument> Send(HttpMethod method, string path, object? body, string? etag,
        CancellationToken cancellationToken, bool noBody = false, bool smallMetadata = false)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var ct = timeout.Token;
        try
        {
            ct.ThrowIfCancellationRequested();
            using var request = new HttpRequestMessage(method, Endpoint + path);
            var token = await _token(ct);
            if (string.IsNullOrWhiteSpace(token) || token.Length > 8192 || token.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
                throw Fail(GoogleFailure.Authorization);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (body != null) request.Content = JsonContent.Create(body);
            if (etag != null) request.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(etag));
            ct.ThrowIfCancellationRequested();
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
            {
                var kind = response.StatusCode switch
                {
                    HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => GoogleFailure.Invalid,
                    HttpStatusCode.Unauthorized => GoogleFailure.Authorization,
                    HttpStatusCode.Forbidden => !smallMetadata && await IsRateLimit(response.Content, ct) ? GoogleFailure.RateLimited : GoogleFailure.Denied,
                    HttpStatusCode.NotFound or HttpStatusCode.Gone => GoogleFailure.Missing,
                    HttpStatusCode.Conflict when method == HttpMethod.Post && body != null && path.Contains("/events?", StringComparison.Ordinal) => GoogleFailure.Duplicate,
                    HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict => GoogleFailure.Conflict,
                    HttpStatusCode.TooManyRequests => GoogleFailure.RateLimited,
                    _ => GoogleFailure.Unavailable
                };
                throw Fail(kind);
            }
            if (noBody) return JsonDocument.Parse("{}");
            return await Parse(response.Content, smallMetadata ? 2048 : MaxBody, ct);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { throw Fail(GoogleFailure.Unavailable); }
        catch (HttpRequestException) { throw Fail(GoogleFailure.Offline); }
        catch (IOException) { throw Fail(GoogleFailure.Offline); }
        catch (JsonException) { throw Fail(GoogleFailure.Invalid); }
    }

    private static async Task<bool> IsRateLimit(HttpContent content, CancellationToken ct)
    {
        try
        {
            using var json = await Parse(content, 16 * 1024, ct);
            return Object(json.RootElement, "error", out var obj) && Prop(obj, "errors", out var errors) &&
                errors.ValueKind == JsonValueKind.Array && errors.EnumerateArray().Any(error =>
                    String(error, "reason") is "userRateLimitExceeded" or "rateLimitExceeded" or "quotaExceeded");
        }
        catch (Exception ex) when (ex is JsonException or GoogleSyncException) { return false; }
    }

    private static async Task<JsonDocument> Parse(HttpContent content, int limit, CancellationToken ct)
    {
        if (content.Headers.ContentLength > limit) throw Fail(GoogleFailure.Invalid);
        await using var stream = await content.ReadAsStreamAsync(ct);
        using var data = new MemoryStream();
        var buffer = new byte[8192];
        int n;
        while ((n = await stream.ReadAsync(buffer.AsMemory(), ct)) != 0)
        {
            if (data.Length + n > limit) throw Fail(GoogleFailure.Invalid);
            data.Write(buffer, 0, n);
        }
        data.Position = 0;
        return await JsonDocument.ParseAsync(data, new JsonDocumentOptions { MaxDepth = 32 }, ct);
    }
}
