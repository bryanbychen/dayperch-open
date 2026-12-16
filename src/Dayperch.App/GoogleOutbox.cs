// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
namespace Dayperch.App;
internal sealed record GoogleOutboxItem(string Id, GoogleEventFields? Local, GoogleRemoteEvent? Original, GoogleRowStatus Status, string? Key = null, bool Attempted = false, GoogleRemoteEvent? Conflict = null, string? EventLabelId = null, GoogleEventLabel? LabelDefinition = null, GoogleFailure? Failure = null);
internal sealed record GoogleOutboxState(int Version, string? Marker, GoogleTarget? Target, GoogleRemoteEvent[] Cache, GoogleOutboxItem[] Pending, GoogleCalendarColors? Colors = null, System.DateTimeOffset? LastSuccess = null, GoogleFailure? LastFailure = null);
internal sealed class GoogleOutbox(string folder)
{
    internal const int StoreVersion = 2;
    private const int MaxBytes = 12 * 1024 * 1024;
    private static readonly byte[] Purpose = "Dayperch.GoogleSync.05"u8.ToArray();
    private readonly string _file = Path.Combine(Path.GetFullPath(folder), "google-test.dpapi");
    private byte[]? _revision;
    private byte[]? Read()
    {
        try
        {
            using var stream = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length <= 0 || stream.Length > MaxBytes) throw new IOException("Invalid data");
            byte[] bytes = new byte[checked((int)stream.Length)];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
    internal GoogleOutboxState Load()
    {
        var bytes = Read();
        if (bytes == null) { _revision = null; return new(StoreVersion, null, null, [], []); }
        var clear = ProtectedData.Unprotect(bytes, Purpose, DataProtectionScope.CurrentUser);
        try
        {
            var state = JsonSerializer.Deserialize<GoogleOutboxState>(clear) ?? throw new IOException("Invalid data");
            _revision = SHA256.HashData(bytes);
            // v1 stored only event details. Upgrade on the next successful save; older
            // clients then reject the v2 file instead of erasing unsent label operations.
            return state.Version == 1 && state.Colors == null &&
                state.Cache?.All(x => x is not null && x.EventLabelId == null && x.LegacyColorId == null) == true &&
                state.Pending?.All(x => x is not null && x.EventLabelId == null && x.LabelDefinition == null) == true
                ? state with { Version = StoreVersion } : state;
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }
    internal void Save(GoogleOutboxState next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        using var guard = new FileStream(_file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var current = Read();
        if (current == null ? _revision != null : _revision == null ||
            !SHA256.HashData(current).AsSpan().SequenceEqual(_revision)) throw new IOException("Storage has changed");
        var clear = JsonSerializer.SerializeToUtf8Bytes(next);
        byte[] encrypted;
        try { encrypted = ProtectedData.Protect(clear, Purpose, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(clear); }
        if (encrypted.Length > MaxBytes) throw new IOException("Storage limit");
        string stage = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(encrypted); stream.Flush(true); }
            if (current == null) File.Move(stage, _file); else File.Replace(stage, _file, null);
            _revision = SHA256.HashData(encrypted);
        }
        finally { File.Delete(stage); }
    }
}
