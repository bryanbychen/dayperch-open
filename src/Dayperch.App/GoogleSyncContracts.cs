// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Dayperch.App;

internal static class GoogleProtocol
{
    internal const string CalendarScope = "https://www.googleapis.com/auth/calendar.app.created";
    internal const string TestCalendarName = "Dayperch 0.5 - Test calendar";
    internal static string CalendarDescription(string marker) => "Dayperch app-created test calendar; do not use for personal or work data. " + marker;
    internal static bool LabelMatches(string? remote, string desired) => desired.Length == 0 ? string.IsNullOrEmpty(remote) : remote == desired;
    internal static bool ValidLabelId(string? id) => Guid.TryParseExact(id, "D", out _);
    internal static bool ValidRgb(string? rgb) => rgb is { Length: 7 } && rgb[0] == '#' &&
        Uri.IsHexDigit(rgb[1]) && Uri.IsHexDigit(rgb[2]) && Uri.IsHexDigit(rgb[3]) &&
        Uri.IsHexDigit(rgb[4]) && Uri.IsHexDigit(rgb[5]) && Uri.IsHexDigit(rgb[6]);
    internal static bool ValidLabel(GoogleEventLabel label) => ValidLabelId(label.Id) && ValidRgb(label.BackgroundColor) &&
        (label.Name == null || (label.Name.Length <= 50 && !System.Linq.Enumerable.Any(label.Name, char.IsControl)));
    internal static bool ValidMarker(string? marker) => marker is { Length: 37 } &&
        marker.StartsWith("dp05-", StringComparison.Ordinal) && Guid.TryParseExact(marker[5..], "N", out _);
}

internal enum GoogleFailure { Offline, Authorization, Denied, Missing, Conflict, Duplicate, Invalid, RateLimited, Unavailable, Storage }

internal sealed class GoogleSyncException(GoogleFailure kind, bool labelRoleCheck = false) : Exception(kind.ToString())
{
    internal GoogleFailure Kind { get; } = kind;
    internal bool LabelRoleCheck { get; } = labelRoleCheck;
}

internal sealed record GoogleTarget(string Id, string Name, string Marker);
internal sealed record GoogleEventFields(string Title, DateTimeOffset Start, DateTimeOffset End);
internal sealed record GoogleRemoteEvent(string Id, string ETag, GoogleEventFields? Fields, bool Editable,
    string? MutationKey = null, bool Cancelled = false, string? EventLabelId = null, string? LegacyColorId = null);
internal sealed record GoogleEventLabel(string Id, string BackgroundColor, string? Name = null);
internal sealed record GoogleCalendarColors(string ETag, string? AccessRole, GoogleEventLabel[] Labels,
    string? CalendarColor = null, Dictionary<string, string>? LegacyEventColors = null)
{
    internal bool CanAssign => AccessRole is "owner" or "writer" or "writerWithoutPrivateAccess";
    internal bool CanManage => AccessRole == "owner";
    // Diagnostic summaries are process-local; no new data enters the encrypted state schema.
    [JsonIgnore] internal GoogleFailure? RoleReadFailure { get; init; }
    [JsonIgnore] internal GoogleFailure? LegacyPaletteFailure { get; init; }
}

internal enum GoogleLabelAccess
{
    NotChecked, MetadataUnavailable, MetadataInvalid, RoleUnavailable, ReadOnly,
    ExistingOnly, NoStrongValidator, AtCapacity, CanCreate
}

internal readonly record struct GoogleLabelCheck(GoogleLabelAccess Access, GoogleFailure? Failure = null,
    GoogleFailure? LegacyPaletteFailure = null)
{
    internal bool CanAssign => Access is GoogleLabelAccess.ExistingOnly or GoogleLabelAccess.NoStrongValidator or
        GoogleLabelAccess.AtCapacity or GoogleLabelAccess.CanCreate;
    internal static GoogleLabelCheck From(GoogleCalendarColors colors)
    {
        var access = string.IsNullOrEmpty(colors.AccessRole) ? GoogleLabelAccess.RoleUnavailable :
            !colors.CanAssign ? GoogleLabelAccess.ReadOnly :
            !colors.CanManage ? GoogleLabelAccess.ExistingOnly :
            !GoogleCalendarApi.SafeETag(colors.ETag) ? GoogleLabelAccess.NoStrongValidator :
            colors.Labels.Length >= 200 ? GoogleLabelAccess.AtCapacity : GoogleLabelAccess.CanCreate;
        return new(access, colors.RoleReadFailure, colors.LegacyPaletteFailure);
    }
}

internal interface IGoogleCalendarApi
{
    Task<GoogleTarget> CreateTargetAsync(string marker, CancellationToken cancellationToken);
    Task<GoogleTarget> RecoverTargetAsync(string id, string marker, CancellationToken cancellationToken);
    Task<IReadOnlyList<GoogleRemoteEvent>> ListAsync(GoogleTarget target, CancellationToken cancellationToken);
    Task<GoogleRemoteEvent?> ReadAsync(GoogleTarget target, string id, CancellationToken cancellationToken);
    Task<GoogleRemoteEvent> InsertAsync(GoogleTarget target, string id, GoogleEventFields fields, string mutationKey,
        CancellationToken cancellationToken);
    Task<GoogleRemoteEvent> PatchAsync(GoogleTarget target, string id, string etag, GoogleEventFields fields,
        CancellationToken cancellationToken);
    // A null field in an ordinary edit must never be sent as an explicit label removal.
    Task<GoogleCalendarColors?> ReadColorsAsync(GoogleTarget target, CancellationToken cancellationToken) =>
        Task.FromResult<GoogleCalendarColors?>(null);
    Task EnsureLabelAsync(GoogleTarget target, GoogleEventLabel label, CancellationToken cancellationToken) =>
        Task.FromException(new GoogleSyncException(GoogleFailure.Denied));
    Task<GoogleRemoteEvent> InsertWithLabelAsync(GoogleTarget target, string id, GoogleEventFields fields, string mutationKey,
        string eventLabelId, CancellationToken cancellationToken) =>
        Task.FromException<GoogleRemoteEvent>(new GoogleSyncException(GoogleFailure.Denied));
    Task<GoogleRemoteEvent> PatchLabelAsync(GoogleTarget target, string id, string etag, GoogleEventFields? fields,
        string eventLabelId, CancellationToken cancellationToken) =>
        Task.FromException<GoogleRemoteEvent>(new GoogleSyncException(GoogleFailure.Denied));
    Task DeleteAsync(GoogleTarget target, string id, string etag, CancellationToken cancellationToken);
}

internal enum GoogleRowStatus { Synced, PendingCreate, PendingEdit, PendingDelete, Conflict, Unsupported }
internal sealed record GoogleSyncRow(string Id, GoogleEventFields? Local, GoogleRemoteEvent? Remote, GoogleRowStatus Status, string? PendingEventLabelId = null, GoogleEventLabel? PendingLabelDefinition = null, GoogleFailure? Failure = null);
internal sealed record GoogleSyncReport(int PushCount, int ConflictCount, int HeldLabelCount);
