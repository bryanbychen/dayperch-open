// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using Dayperch.Core;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Dayperch.App;

internal sealed record FeedInfo(string Address, string? ETag, DateTimeOffset? Modified, DateTimeOffset CheckedAt, Guid Revision)
{
    public override string ToString() => "Subscription";
}

internal sealed record CalendarSource(Guid Id, string Name, string? Path, string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FeedInfo? Feed = null,
    string Provider = "Other",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ColorHex = null)
{
    internal static bool ValidColor(string hex) => hex.Length == 7 && hex[0] == '#' &&
        hex.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;
    public override string ToString() => Id.ToString("N");
}

/// <summary>One versioned, user-bound document. The original ICS files are never written.</summary>
internal sealed class Vault(string folder)
{
    private sealed record Document(int Version, CalendarSource[] Sources);
    private const int Version = 3;
    private const int MaxSources = 8;
    private const int SourceLimit = 4 * 1024 * 1024;
    // A JSON escape can take six bytes per input byte. Allow metadata and DPAPI overhead.
    private const int FileLimit = MaxSources * SourceLimit * 6 + 3 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly byte[] Purpose = "Dayperch.Sources"u8.ToArray();
    private static readonly JsonSerializerOptions Json = new()
    {
        // Do not emit new fields for unstyled calendars. Earlier readers enforce the exact schema.
        TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(type =>
        {
            if (type.Type == typeof(CalendarSource))
                type.Properties.Single(p => p.Name == nameof(CalendarSource.Provider))
                    .ShouldSerialize = (_, value) => value is not "Other";
        }),
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 5
    };
    private readonly string _file = Path.Combine(Path.GetFullPath(folder), "sources.dpapi");

    public CalendarSource[] Load() => ReadExisting() ?? [];

    private CalendarSource[]? ReadExisting()
    {
        byte[] encrypted;
        try
        {
            using var stream = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > FileLimit) throw Invalid();
            encrypted = new byte[checked((int)stream.Length)];
            stream.ReadExactly(encrypted);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }

        try
        {
            byte[] clear = ProtectedData.Unprotect(encrypted, Purpose, DataProtectionScope.CurrentUser);
            try
            {
                _ = Utf8.GetCharCount(clear);
                var document = JsonSerializer.Deserialize<Document>(clear, Json);
                if (document is not { Version: 1 or 2 or Version }) throw Invalid();
                Validate(document.Sources);
                if (document.Version < RequiredVersion(document.Sources)) throw Invalid();
                return document.Sources;
            }
            finally { CryptographicOperations.ZeroMemory(clear); }
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or DecoderFallbackException)
        {
            throw Invalid();
        }
    }

    public void Save(CalendarSource[] sources, CalendarSource[]? expected = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (sources.Length > MaxSources) throw Invalid();
        var snapshot = (CalendarSource[])sources.Clone();
        Validate(snapshot);
        // A failed read must not be mistaken for an empty library on a later save.
        var current = ReadExisting();
        if (expected != null && !(current ?? []).SequenceEqual(expected))
            throw new InvalidDataException(L.T("Import.Changed"));
        bool replacing = current != null;
        byte[] clear = JsonSerializer.SerializeToUtf8Bytes(new Document(RequiredVersion(snapshot), snapshot), Json);
        byte[] encrypted;
        try { encrypted = ProtectedData.Protect(clear, Purpose, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(clear); }
        if (encrypted.Length > FileLimit) throw Invalid();

        string directory = Path.GetDirectoryName(_file)!;
        Directory.CreateDirectory(directory);
        string pending = Path.Combine(directory, $".sources-{Guid.NewGuid():N}.tmp");
        bool staged = false;
        try
        {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staged = true;
                stream.Write(encrypted);
                stream.Flush(flushToDisk: true);
            }
            if (replacing) File.Replace(pending, _file, null);
            else File.Move(pending, _file);
            staged = false;
        }
        finally
        {
            if (staged) File.Delete(pending);
        }
    }

    private static int RequiredVersion(CalendarSource[] sources) =>
        sources.Any(s => s.Provider != "Other" || s.ColorHex != null) ? Version :
        sources.Any(s => s.Feed != null) ? 2 : 1;

    private static void Validate(CalendarSource[] sources)
    {
        if (sources == null || sources.Length > MaxSources) throw Invalid();
        HashSet<Guid> seen = [];
        foreach (var source in sources)
        {
            if (source == null || source.Id == Guid.Empty || !seen.Add(source.Id) ||
                source.Provider is not ("Google" or "Apple" or "Outlook" or "Other") ||
                source.ColorHex != null && !CalendarSource.ValidColor(source.ColorHex) ||
                string.IsNullOrWhiteSpace(source.Name) || source.Name.Length > 256 ||
                string.IsNullOrWhiteSpace(source.Text) || source.Text.Length > SourceLimit ||
                Utf8.GetByteCount(source.Text) > SourceLimit) throw Invalid();
            _ = Utf8.GetByteCount(source.Name);
            if (source.Feed is { } feed)
            {
                if (source.Path != null || feed.Revision == Guid.Empty || feed.ETag?.Length > 4096 ||
                    feed.CheckedAt == default) throw Invalid();
                try { _ = FeedClient.Normalize(feed.Address); }
                catch (ArgumentException) { throw Invalid(); }
            }
            if (source.Path is { } path)
            {
                _ = Utf8.GetByteCount(path);
                // Do not open the tracked file here. Its cached copy must work offline.
                if (path.Length is < 4 or > 32767 || !char.IsAsciiLetter(path[0]) ||
                    path[1] != ':' || !Path.IsPathFullyQualified(path) ||
                    path.AsSpan(2).IndexOfAny(':', '\0') >= 0 ||
                    !path.EndsWith(".ics", StringComparison.OrdinalIgnoreCase) ||
                    new DriveInfo(path[..3]).DriveType == DriveType.Network) throw Invalid();
            }
            // Structural, recurrence and timezone checks belong to the importer.
            var text = source.Text.AsSpan().Trim().TrimStart('\uFEFF').Trim();
            const string begin = "BEGIN:VCALENDAR", end = "END:VCALENDAR";
            if (text.Length < begin.Length + end.Length + 1 ||
                !text.StartsWith(begin, StringComparison.OrdinalIgnoreCase) ||
                text[begin.Length] is not ('\n' or '\r') ||
                !text.EndsWith(end, StringComparison.OrdinalIgnoreCase) ||
                text[^(end.Length + 1)] is not ('\n' or '\r')) throw Invalid();
        }
    }

    private static InvalidDataException Invalid() => new("Invalid or unreadable calendar vault.");
}
