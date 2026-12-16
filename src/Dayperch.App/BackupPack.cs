// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Dayperch.App;

internal static class BackupPack
{
    internal const string Settings = "preferences.json", Plans = "plans.dpapi";
    private const int SettingsLimit = 128 * 1024, PlansLimit = 8 * 1024 * 1024;
    private static readonly byte[] Magic = "DAYPERCH-BACKUP-1\n"u8.ToArray();

    internal sealed class Pack(byte[] settings, byte[] plans)
    {
        internal bool HasSettings => settings.Length != 0;
        internal bool HasPlans => plans.Length != 0;
        internal void WriteTo(string folder)
        {
            if (HasSettings) File.WriteAllBytes(Path.Combine(folder, Settings), settings);
            if (HasPlans) File.WriteAllBytes(Path.Combine(folder, Plans), plans);
        }
    }

    internal static void Export(string source, string archive)
    {
        var settings = ReadLocal(source, Settings, SettingsLimit);
        var plans = ReadLocal(source, Plans, PlansLimit);
        if (settings.Length == 0 && plans.Length == 0) throw Invalid();
        var pack = new Pack(settings, plans);
        Verify(pack);
        string temp = archive + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
                writer.Write(Magic);
                Write(writer, settings);
                Write(writer, plans);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, archive, overwrite: false);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static Pack Inspect(string archive)
    {
        using var stream = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > Magic.Length + SettingsLimit + PlansLimit + 72) throw Invalid();
        using var reader = new BinaryReader(stream);
        if (!reader.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic)) throw Invalid();
        var pack = new Pack(Read(reader, SettingsLimit), Read(reader, PlansLimit));
        if (stream.Position != stream.Length || (!pack.HasPlans && !pack.HasSettings)) throw Invalid();
        Verify(pack);
        return pack;
    }

    internal static void Restore(Pack inspected, string output)
    {
        output = Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output)) throw new IOException("Destination already exists.");
        string parent = Path.GetDirectoryName(output) ?? throw Invalid();
        if (!Directory.Exists(parent)) throw Invalid();
        WithStaging(parent, stage =>
        {
            inspected.WriteTo(stage);
            ValidateFiles(stage, inspected);
            Directory.Move(stage, output);
        });
    }

    private static void Verify(Pack pack) => WithStaging(Path.GetTempPath(), folder =>
    {
        pack.WriteTo(folder);
        ValidateFiles(folder, pack);
    });

    private static void ValidateFiles(string folder, Pack pack)
    {
        if (pack.HasSettings) _ = new Preferences(folder).Load();
        if (pack.HasPlans)
        {
            var store = new PlanStore(folder);
            store.Load();
            if (!store.Writable) throw Invalid();
        }
    }

    private static void WithStaging(string parent, Action<string> perform)
    {
        string stage = Path.Combine(parent, ".dayperch-stage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try { perform(stage); }
        finally
        {
            if (Directory.Exists(stage))
            {
                File.Delete(Path.Combine(stage, Settings));
                File.Delete(Path.Combine(stage, Plans));
                Directory.Delete(stage);
            }
        }
    }

    private static byte[] ReadLocal(string folder, string name, int max)
    {
        try
        {
            using var stream = new FileStream(Path.Combine(folder, name), FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 || stream.Length > max) throw Invalid();
            var data = new byte[(int)stream.Length];
            stream.ReadExactly(data);
            return data;
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
    }

    private static void Write(BinaryWriter writer, byte[] data)
    {
        writer.Write(data.Length);
        writer.Write(SHA256.HashData(data));
        writer.Write(data);
    }

    private static byte[] Read(BinaryReader reader, int limit)
    {
        int length = reader.ReadInt32();
        if (length < 0 || length > limit) throw Invalid();
        byte[] hash = reader.ReadBytes(32);
        byte[] data = reader.ReadBytes(length);
        if (data.Length != length || !CryptographicOperations.FixedTimeEquals(hash, SHA256.HashData(data))) throw Invalid();
        return data;
    }

    private static InvalidDataException Invalid() => new("Invalid or unreadable Dayperch backup.");
}
