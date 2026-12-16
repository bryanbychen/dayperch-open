// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Dayperch.App;

internal static class GoogleCalendarApiChecks
{
    private const string Marker = "dp05-0123456789abcdef0123456789abcdef";
    private const string TargetId = "dayperch-fixture@example.invalid";
    private const string Id = "abcdef0123456789";
    private const string Tag = "\"abc-v1\"";
    private const string Key = "check-only-key";
    private static readonly GoogleTarget Target = new(TargetId, GoogleProtocol.TestCalendarName, Marker);
    private static readonly GoogleEventFields Fields = new("Synthetic", new DateTimeOffset(2026, 12, 15, 8, 0, 0, TimeSpan.FromHours(8)),
        new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(8)));
    private static string Calendar(string marker = Marker) => JsonSerializer.Serialize(new
    {
        id = TargetId, summary = GoogleProtocol.TestCalendarName, description = GoogleProtocol.CalendarDescription(marker)
    });
    private const string LabelOne = "d277da02-2f51-46e3-9891-f7a2948c3009";
    private const string LabelTwo = "ceba147d-6a45-4fb8-a4b5-5155f0a86b42";
    private static readonly GoogleEventLabel Custom = new(LabelTwo, "#995533", "Fictional design");
    private static string CalendarWithLabels(bool includeCustom = false, string? etag = Tag)
    {
        var labels = new List<object> { new { id = LabelOne, backgroundColor = "#4050AA", name = "Keep",
            futureProviderField = new { value = "do not replace" } } };
        if (includeCustom) labels.Add(new { id = LabelTwo, backgroundColor = Custom.BackgroundColor, name = Custom.Name });
        return JsonSerializer.Serialize(new { id = TargetId, summary = GoogleProtocol.TestCalendarName,
            description = GoogleProtocol.CalendarDescription(Marker), etag,
            labelProperties = new { eventLabels = labels, futurePreference = true } });
    }
    private static string Role(string role = "owner") => JsonSerializer.Serialize(new { accessRole = role });
    private static string OptionalCalendarColor() => JsonSerializer.Serialize(new { id = TargetId, backgroundColor = "#005577" });
    private static string LabeledRow(string label) => Row(suffix: ",\"eventLabelId\":" + JsonSerializer.Serialize(label) + ",\"colorId\":\"1\"");
    private static string Row(string id = Id, string suffix = "") =>
        "{\"id\":\"" + id + "\",\"etag\":\"\\\"abc-v1\\\"\",\"summary\":\"Synthetic\",\"status\":\"confirmed\",\"eventType\":\"default\",\"start\":{\"dateTime\":\"2026-12-15T08:00:00+08:00\"},\"end\":{\"dateTime\":\"2026-12-15T10:00:00+08:00\"}" + suffix + "}";
    private static string Page(string rows = "", string more = "") =>
        "{\"kind\":\"calendar#events\",\"items\":[" + rows + "]" + more + "}";

    private sealed record Seen(HttpMethod Method, Uri Uri, string? Authorization, string? ETag, string Body);
    private sealed class Fake : HttpMessageHandler
    {
        internal Queue<(HttpStatusCode Status, string Body)> Queue { get; } = new();
        internal List<Seen> Requests { get; } = [];
        internal void Reply(string json, HttpStatusCode code = HttpStatusCode.OK) => Queue.Enqueue((code, json));
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(new Seen(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(),
                request.Headers.IfMatch.SingleOrDefault()?.ToString(), request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct)));
            var (status, json) = Queue.Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    internal static void Run(string root, Action<bool, string> require)
    {
        var ct = CancellationToken.None;
        using var fake = new Fake();
        using var api = new GoogleCalendarApi(_ => Task.FromResult("synthetic-token"), fake);
        static T Get<T>(Task<T> task) => task.GetAwaiter().GetResult();
        static bool Failure(Task task, GoogleFailure kind)
        {
            try { task.GetAwaiter().GetResult(); return false; }
            catch (GoogleSyncException e) { return e.Kind == kind && e.Message == kind.ToString(); }
        }

        using (var cancelled = new CancellationTokenSource())
        using (var halted = new Fake())
        {
            int authCalls = 0;
            using var haltedApi = new GoogleCalendarApi(_ => { authCalls++; return Task.FromResult("fake"); }, halted);
            cancelled.Cancel();
            bool Cancelled(Task task)
            {
                try { task.GetAwaiter().GetResult(); return false; }
                catch (OperationCanceledException) { return true; }
            }
            require(Cancelled(haltedApi.RecoverTargetAsync(TargetId, Marker, cancelled.Token)) &&
                authCalls == 0 && halted.Requests.Count == 0,
                "Google transport refuses a canceled action before obtaining a token or sending a request");
            using var afterAuth = new CancellationTokenSource();
            using var guardedApi = new GoogleCalendarApi(_ =>
            {
                afterAuth.Cancel();
                return Task.FromResult("fake");
            }, halted);
            require(Cancelled(guardedApi.CreateTargetAsync(Marker, afterAuth.Token)) && halted.Requests.Count == 0,
                "cancellation while resolving authorization prevents the next cloud write");
        }

        fake.Reply(Calendar());
        require(Get(api.CreateTargetAsync(Marker, ct)) == Target &&
            fake.Requests[0].Method == HttpMethod.Post && fake.Requests[0].Uri.AbsolutePath == "/calendar/v3/calendars" &&
            fake.Requests[0].Body.Contains(GoogleProtocol.CalendarDescription(Marker), StringComparison.Ordinal), "Google creates a secondary calendar with an exact recovery marker");
        int before = fake.Requests.Count;
        require(Failure(api.RecoverTargetAsync("PRIMARY", Marker, ct), GoogleFailure.Denied) &&
            Failure(api.RecoverTargetAsync("https://example.invalid", Marker, ct), GoogleFailure.Invalid) &&
            fake.Requests.Count == before, "Google refuses primary and non-identifier targets before sending");
        fake.Reply(Calendar("dp05-ffffffffffffffffffffffffffffffff"));
        require(Failure(api.ListAsync(Target, ct), GoogleFailure.Denied) && fake.Requests.Count == before + 1,
            "Google checks the marker before any events request");
        fake.Reply(Calendar());
        fake.Reply(Page(Row(), ",\"nextPageToken\":\"x&y\""));
        fake.Reply(Page(Row("eventguest", ",\"attendees\":[{\"email\":\"fixture@example.invalid\"}]") + "," +
            Row("eventrepeat", ",\"recurrence\":[\"RRULE:FREQ=DAILY\"]") + ",{\"id\":\"canceled\",\"status\":\"cancelled\"}"));
        var rows = Get(api.ListAsync(Target, ct));
        require(rows.Count == 4 && rows[0].Editable && rows[0].Fields == Fields &&
            !rows[1].Editable && !rows[2].Editable && rows[3].Cancelled && !rows[3].Editable &&
            fake.Requests[^1].Uri.Query.Contains("pageToken=x%26y", StringComparison.Ordinal), "Google paginates atomically and keeps guests, recurrence and canceled records out of editable rows");
        fake.Reply(Calendar());
        fake.Reply(Page(Row(), ",\"nextPageToken\":\"next\""));
        fake.Reply("{\"error\":\"synthetic secret\"}", HttpStatusCode.TooManyRequests);
        require(Failure(api.ListAsync(Target, ct), GoogleFailure.RateLimited), "Google never returns a partial list when page two fails");
        fake.Reply(Calendar());
        fake.Reply("{}");
        require(Failure(api.ListAsync(Target, ct), GoogleFailure.Invalid), "Google rejects an unrecognized list envelope instead of treating it as an empty snapshot");

        fake.Reply(Calendar());
        fake.Reply(Row(suffix: ",\"extendedProperties\":{\"private\":{\"dayperchMutationKey\":\"" + Key + "\"}}"));
        require(Get(api.InsertAsync(Target, Id, Fields, Key, ct)).MutationKey == Key &&
            fake.Requests[^1].Body.Contains(Key, StringComparison.Ordinal) && fake.Requests[^1].Body.Contains(Id, StringComparison.Ordinal) &&
            !fake.Requests[^1].Body.Contains("attendees", StringComparison.Ordinal) &&
            fake.Requests[^1].Uri.Query == "?sendUpdates=none", "Google writes stable IDs and private mutation keys without sending invitations");
        fake.Reply(Calendar());
        fake.Reply("{}", HttpStatusCode.Conflict);
        require(Failure(api.InsertAsync(Target, Id, Fields, Key, ct), GoogleFailure.Duplicate), "Google classifies duplicate insert for retry adoption");

        fake.Reply(Calendar());
        fake.Reply(LabeledRow(LabelOne));
        fake.Reply(LabeledRow(LabelOne));
        require(Get(api.PatchAsync(Target, Id, Tag, Fields with { Title = "Edited title" }, ct)).EventLabelId == LabelOne &&
            fake.Requests[^1].Method == HttpMethod.Patch && fake.Requests[^1].ETag == Tag &&
            fake.Requests[^1].Uri.Query == "?sendUpdates=none" &&
            fake.Requests[^1].Body == "{\"summary\":\"Edited title\"}",
            "Google title-only PATCH preserves remote labels, event times and unknown properties");
        fake.Reply(Calendar());
        fake.Reply(Row());
        fake.Reply("{}", HttpStatusCode.PreconditionFailed);
        require(Failure(api.DeleteAsync(Target, Id, Tag, ct), GoogleFailure.Conflict) && fake.Requests[^1].ETag == Tag &&
            fake.Requests[^1].Method == HttpMethod.Delete, "Google preserves server 412 as a concurrent delete conflict");
        fake.Reply(Calendar());
        fake.Reply(Row(suffix: ",\"attendeesOmitted\":true"));
        require(Failure(api.DeleteAsync(Target, Id, Tag, ct), GoogleFailure.Conflict) && fake.Requests[^1].Method == HttpMethod.Get,
            "Google fails closed on an attendee list change before delete");
        fake.Reply(Calendar());
        fake.Reply("{}", HttpStatusCode.Gone);
        require(Get(api.ReadAsync(Target, Id, ct)) == null, "Google distinguishes a deleted event response from a successful fetch");
        fake.Reply(Calendar());
        fake.Reply("{\"error\":{\"errors\":[{\"reason\":\"userRateLimitExceeded\"}]}}", HttpStatusCode.Forbidden);
        require(Failure(api.ListAsync(Target, ct), GoogleFailure.RateLimited), "Google distinguishes quota-related 403 errors from access denial");
        fake.Reply(CalendarWithLabels());
        fake.Reply(Role());
        fake.Reply(OptionalCalendarColor());
        fake.Reply("{\"event\":{\"1\":{\"background\":\"#AABBCC\"}}}");
        var colors = Get(api.ReadColorsAsync(Target, ct));
        require(colors is { CanManage: true } && colors.Labels.Single().Id == LabelOne && colors.CalendarColor == "#005577" &&
            colors.LegacyEventColors?["1"] == "#AABBCC" && fake.Requests[^3].Method == HttpMethod.Get &&
            fake.Requests[^3].Uri.AbsolutePath.EndsWith("/events", StringComparison.Ordinal) &&
            fake.Requests[^3].Uri.Query == "?fields=accessRole&maxResults=1" && fake.Requests[^3].Body == "" &&
            fake.Requests[^2].Uri.Query == "?fields=id%2CbackgroundColor",
            "Google separates the role-only projection from optional calendar and legacy palette colors");

        fake.Reply(CalendarWithLabels());
        fake.Reply(Role());
        fake.Reply("{}", HttpStatusCode.Unauthorized);
        fake.Reply("{\"event\":{\"1\":{\"background\":\"#AABBCC\"}}}");
        var noCalendarColor = Get(api.ReadColorsAsync(Target, ct));
        require(noCalendarColor is { CanManage: true, CalendarColor: null } &&
            noCalendarColor.LegacyEventColors?["1"] == "#AABBCC" &&
            GoogleLabelCheck.From(noCalendarColor).Access == GoogleLabelAccess.CanCreate,
            "the actual CalendarList 401 does not disable the verified owner or the existing label dictionary");

        fake.Reply(CalendarWithLabels());
        fake.Reply(Role());
        fake.Reply(OptionalCalendarColor());
        fake.Reply("{\"error\":{\"message\":\"synthetic private detail\"}}", HttpStatusCode.Unauthorized);
        var noPalette = Get(api.ReadColorsAsync(Target, ct));
        require(noPalette is { CanManage: true, LegacyPaletteFailure: GoogleFailure.Authorization, LegacyEventColors: null } &&
            noPalette.Labels.Single().Id == LabelOne && GoogleLabelCheck.From(noPalette).Access == GoogleLabelAccess.CanCreate,
            "optional palette 401 does not mask a verified owner or a usable label dictionary");

        fake.Reply(Calendar());
        fake.Reply(Role());
        fake.Reply(OptionalCalendarColor());
        fake.Reply("{}");
        var emptyOptional = Get(api.ReadColorsAsync(Target, ct));
        require(emptyOptional is { Labels.Length: 0 } && GoogleLabelCheck.From(emptyOptional).Access == GoogleLabelAccess.NoStrongValidator,
            "an omitted label dictionary is empty, and missing calendar ETag limits new definitions without hiding verified roles");

        foreach (var missingRole in new[]
        {
            ("{}", HttpStatusCode.Forbidden, GoogleFailure.Denied), ("{}", HttpStatusCode.Unauthorized, GoogleFailure.Authorization),
            ("{}", HttpStatusCode.OK, GoogleFailure.Invalid),
            ("{\"accessRole\":\"owner\",\"items\":[]}", HttpStatusCode.OK, GoogleFailure.Invalid),
            ("{\"accessRole\":\"owner\",\"accessRole\":\"reader\"}", HttpStatusCode.OK, GoogleFailure.Invalid),
            ("{\"accessRole\":\"mystery\"}", HttpStatusCode.OK, GoogleFailure.Invalid)
        })
        {
            fake.Reply(CalendarWithLabels());
            fake.Reply(missingRole.Item1, missingRole.Item2);
            fake.Reply("{\"id\":\"" + TargetId + "\",\"accessRole\":\"owner\",\"backgroundColor\":\"#005577\"}");
            fake.Reply("{}");
            var unknownRole = Get(api.ReadColorsAsync(Target, ct));
            require(unknownRole is { CanAssign: false, CanManage: false, CalendarColor: "#005577" } &&
                unknownRole.RoleReadFailure == missingRole.Item3 && GoogleLabelCheck.From(unknownRole).Access == GoogleLabelAccess.RoleUnavailable,
                "a denied, unknown or malformed Events.list role stays failed closed even when optional calendar metadata claims ownership");
        }

        before = fake.Requests.Count;
        fake.Reply(Calendar("dp05-ffffffffffffffffffffffffffffffff"));
        require(Failure(api.ReadColorsAsync(Target, ct), GoogleFailure.Denied) &&
            Failure(api.ReadColorsAsync(Target with { Id = "Primary" }, ct), GoogleFailure.Denied) &&
            fake.Requests.Count == before + 1,
            "label capabilities reject the primary target and do not fetch roles for a wrong marker");

        fake.Reply(Calendar());
        fake.Reply("{}", HttpStatusCode.Unauthorized);
        require(Failure(api.ListAsync(Target, ct), GoogleFailure.Authorization),
            "a required event-read 401 still reports authorization failure rather than optional palette degradation");

        require(GoogleLabelCheck.From(new GoogleCalendarColors(Tag, "writer", [])).Access == GoogleLabelAccess.ExistingOnly &&
            GoogleLabelCheck.From(new GoogleCalendarColors(Tag, "reader", [])).Access == GoogleLabelAccess.ReadOnly &&
            GoogleLabelCheck.From(new GoogleCalendarColors("W/" + Tag, "owner", [])).Access == GoogleLabelAccess.NoStrongValidator,
            "sanitized label capability separates writer, reader and owner without a strong revision");

        fake.Reply(Calendar());
        fake.Reply(LabeledRow("new-provider-id"));
        fake.Reply(Role("writerWithoutPrivateAccess"));
        fake.Reply(CalendarWithLabels());
        fake.Reply(LabeledRow(LabelOne));
        var patched = Get(api.PatchLabelAsync(Target, Id, Tag, null, LabelOne, ct));
        require(patched.EventLabelId == LabelOne && patched.LegacyColorId == "1" && fake.Requests[^1].ETag == Tag &&
            fake.Requests[^1].Uri.Query.Contains("eventLabelVersion=1", StringComparison.Ordinal) &&
            fake.Requests[^1].Body == "{\"eventLabelId\":\"" + LabelOne + "\"}",
            "Google explicit label-only PATCH uses v1, the ETag and just the requested label field");
        fake.Reply(Calendar());
        fake.Reply(LabeledRow(LabelOne));
        fake.Reply(Role());
        fake.Reply(Row());
        require(Get(api.PatchLabelAsync(Target, Id, Tag, null, "", ct)).EventLabelId == null &&
            fake.Requests[^1].Body == "{\"eventLabelId\":\"\"}", "Google clears a label only when an explicit empty value is sent");

        fake.Reply(Calendar());
        fake.Reply(Row(suffix: ",\"originalStartTime\":{\"dateTime\":\"2026-12-15T08:00:00+08:00\"}"));
        require(Failure(api.PatchLabelAsync(Target, Id, Tag, null, LabelOne, ct), GoogleFailure.Conflict) &&
            fake.Requests[^1].Method == HttpMethod.Get, "Google does not recolor a recurring exception through the single-event path");

        before = fake.Requests.Count;
        fake.Reply(Calendar());
        fake.Reply("{}", HttpStatusCode.Unauthorized);
        require(Failure(api.InsertWithLabelAsync(Target, Id, Fields, Key, LabelOne, ct), GoogleFailure.Authorization) &&
            fake.Requests.Skip(before).All(r => r.Method == HttpMethod.Get) && fake.Requests.Count == before + 2,
            "a fresh role 401 prevents the actual labeled create without trying a stronger scope");
        before = fake.Requests.Count;
        fake.Reply(CalendarWithLabels());
        fake.Reply("{}");
        require(Failure(api.EnsureLabelAsync(Target, Custom, ct), GoogleFailure.Invalid) &&
            fake.Requests.Skip(before).All(r => r.Method == HttpMethod.Get) && fake.Requests.Count == before + 2,
            "a missing role prevents replacing even an app-owned label dictionary before any write");

        fake.Reply(CalendarWithLabels());
        fake.Reply(Role("writer"));
        require(Failure(api.EnsureLabelAsync(Target, Custom, ct), GoogleFailure.Denied) && fake.Requests[^1].Method == HttpMethod.Get,
            "Google requires owner access to define a calendar label");
        fake.Reply(CalendarWithLabels(etag: null));
        fake.Reply(Role());
        require(Failure(api.EnsureLabelAsync(Target, Custom, ct), GoogleFailure.Denied) && fake.Requests[^1].Method == HttpMethod.Get,
            "Google declines to replace a label dictionary without an authoritative ETag");

        fake.Reply(CalendarWithLabels());
        fake.Reply(Role());
        fake.Reply(CalendarWithLabels(includeCustom: true));
        api.EnsureLabelAsync(Target, Custom, ct).GetAwaiter().GetResult();
        var written = fake.Requests[^1];
        using (var body = JsonDocument.Parse(written.Body))
        {
            var props = body.RootElement.GetProperty("labelProperties");
            var entries = props.GetProperty("eventLabels");
            require(written.Method == HttpMethod.Patch && written.ETag == Tag && props.GetProperty("futurePreference").GetBoolean() &&
                entries.GetArrayLength() == 2 && entries[0].GetProperty("id").GetString() == LabelOne &&
                entries[0].GetProperty("futureProviderField").GetProperty("value").GetString() == "do not replace" &&
                entries[1].GetProperty("id").GetString() == LabelTwo && !body.RootElement.TryGetProperty("summary", out _),
                "Google conditionally appends one UUID without losing other labels or fields");
        }
        before = fake.Requests.Count;
        fake.Reply(CalendarWithLabels(includeCustom: true));
        fake.Reply(Role());
        api.EnsureLabelAsync(Target, Custom, ct).GetAwaiter().GetResult();
        require(fake.Requests.Count == before + 2 && fake.Requests[^1].Method == HttpMethod.Get,
            "Google reuses the already-created stable label UUID after an uncertain response");
        fake.Reply(CalendarWithLabels());
        fake.Reply(Role());
        fake.Reply("{}", HttpStatusCode.PreconditionFailed);
        require(Failure(api.EnsureLabelAsync(Target, Custom, ct), GoogleFailure.Conflict) && fake.Requests[^1].ETag == Tag,
            "Google preserves concurrent dictionary edits instead of retrying an unguarded replacement");

        fake.Reply("{}", HttpStatusCode.Redirect);
        require(Failure(api.RecoverTargetAsync(TargetId, Marker, ct), GoogleFailure.Unavailable) &&
            fake.Queue.Count == 0 && fake.Requests.All(x => x.Uri.Scheme == "https" && x.Uri.Host == "www.googleapis.com" &&
                x.Authorization == "Bearer synthetic-token"),
            "Google keeps authentication on the fixed HTTPS origin and does not treat redirects as successful");
    }
}
