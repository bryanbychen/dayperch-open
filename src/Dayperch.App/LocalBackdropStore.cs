// SPDX-License-Identifier: Apache-2.0
using System;
using System.Buffers.Binary;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dayperch.App;

internal sealed record PreparedBackdrop(string Id, BitmapSource Image, byte[] Encoded);

internal sealed class LocalBackdropStore(string profile)
{
    internal const int MaxBytes = 12 * 1024 * 1024;
    // At most eight live files. Allow the old and new albums to coexist during an atomic prefs save,
    // but prevent orphaned copies or failed deletion from growing storage without bound.
    private const long MaxOnDiskBytes = 2L * BackdropGalleryPolicy.MaxPhotos * MaxBytes;
    private const int MaxSide = 6000, MaxArea = 18_000_000, StoredSide = 2048;
    private readonly string _folder = Path.Combine(LocalPath(profile), "background-images");
    private static ReadOnlySpan<byte> Png => [137,80,78,71,13,10,26,10];
    internal static bool ValidId(string? id) => id is { Length: 64 } && id.AsSpan().IndexOfAnyExcept("0123456789ABCDEF") < 0;
    private static string Digest(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    private string Asset(string id) => Path.Combine(_folder, id + ".png");
    private static InvalidDataException Invalid() => new("Unsupported or invalid local background image.");

    private static string LocalPath(string input)
    {
        var path = Path.GetFullPath(input);
        if (path.Length < 3 || path[1] != ':' || path.AsSpan(2).Contains(':') ||
            new DriveInfo(Path.GetPathRoot(path)!).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
            throw Invalid();
        return path;
    }

    // Do not traverse a junction or a symlink at any level of either path.
    private static void NoRedirect(string path)
    {
        for (string? item = path; item != null; item = Path.GetDirectoryName(item))
        {
            try
            {
                if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0) throw Invalid();
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    private static byte[] Read(string path)
    {
        NoRedirect(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is < 12 or > MaxBytes) throw Invalid();
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static (bool IsPng, int Width, int Height) Inspect(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith(Png))
        {
            if (data.Length < 33 || BinaryPrimitives.ReadUInt32BigEndian(data[8..]) != 13 ||
                !data[12..16].SequenceEqual("IHDR"u8)) throw Invalid();
            return (true, BinaryPrimitives.ReadInt32BigEndian(data[16..]), BinaryPrimitives.ReadInt32BigEndian(data[20..]));
        }
        if (data.Length < 4 || data[0] != 0xff || data[1] != 0xd8) throw Invalid();
        int pos = 2;
        while (pos < data.Length)
        {
            if (data[pos++] != 0xff) break;
            while (pos < data.Length && data[pos] == 0xff) pos++;
            if (pos + 3 > data.Length) break;
            byte marker = data[pos++];
            if (marker is 0 or 0xd9 or 0xda || marker is >= 0xd0 and <= 0xd8) break;
            int len = BinaryPrimitives.ReadUInt16BigEndian(data[pos..]);
            if (len < 2 || len > data.Length - pos) break;
            if (marker is 0xc0 or 0xc1 or 0xc2)
            {
                if (len < 8) break;
                return (false, BinaryPrimitives.ReadUInt16BigEndian(data[(pos+5)..]),
                    BinaryPrimitives.ReadUInt16BigEndian(data[(pos+3)..]));
            }
            pos += len;
        }
        throw Invalid();
    }

    private static BitmapFrame Decode(byte[] data, int side, bool stored = false)
    {
        var (png, w, h) = Inspect(data);
        if ((stored && !png) || w <= 0 || h <= 0 || w > side || h > side || (long)w * h > MaxArea) throw Invalid();
        using var stream = new MemoryStream(data, writable: false);
        BitmapDecoder decoder = png ? new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad) :
            new JpegBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count != 1) throw Invalid();
        var frame = decoder.Frames[0];
        if (frame.PixelWidth != w || frame.PixelHeight != h) throw Invalid();
        frame.Freeze();
        return frame;
    }

    internal static PreparedBackdrop Prepare(string pickedPath)
    {
        var path = LocalPath(pickedPath);
        string extension = Path.GetExtension(path).ToUpperInvariant();
        if (extension is not (".PNG" or ".JPG" or ".JPEG")) throw Invalid();
        var source = Read(path);
        if (Inspect(source).IsPng != (extension == ".PNG")) throw Invalid();
        BitmapSource bitmap = Decode(source, MaxSide);
        double scale = Math.Min(1, (double)StoredSide / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight));
        if (scale < 1) bitmap = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
        var formatted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        int stride = checked(formatted.PixelWidth * 4);
        var pixels = new byte[checked(stride * formatted.PixelHeight)];
        formatted.CopyPixels(pixels, stride, 0);
        // A newly constructed pixel buffer carries no original metadata or path.
        var clean = BitmapSource.Create(formatted.PixelWidth, formatted.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        clean.Freeze();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(clean));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        if (stream.Length > MaxBytes) throw Invalid();
        var encoded = stream.ToArray();
        return new(Digest(encoded), clean, encoded);
    }

    internal BitmapSource? Load(string id)
    {
        if (!ValidId(id)) return null;
        try
        {
            var bytes = Read(Asset(id));
            return Digest(bytes) == id ? Decode(bytes, StoredSide, stored: true) : null;
        }
        catch (Exception e) when (Expected(e)) { return null; }
    }

    internal bool Install(PreparedBackdrop draft)
    {
        if (!ValidId(draft.Id) || draft.Encoded.Length > MaxBytes || Digest(draft.Encoded) != draft.Id) throw Invalid();
        _ = Decode(draft.Encoded, StoredSide, stored: true);
        NoRedirect(_folder);
        Directory.CreateDirectory(_folder);
        string target = Asset(draft.Id);
        NoRedirect(target);
        if (File.Exists(target))
        {
            if (Load(draft.Id) == null) throw Invalid();
            return false;
        }
        long total = draft.Encoded.Length;
        foreach (var asset in Directory.EnumerateFiles(_folder, "*.png"))
        {
            if (!ValidId(Path.GetFileNameWithoutExtension(asset))) continue;
            NoRedirect(asset);
            total += new FileInfo(asset).Length;
            if (total > MaxOnDiskBytes) throw Invalid();
        }
        string stage = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".tmp");
        bool owned = false;
        try
        {
            using (var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owned = true;
                file.Write(draft.Encoded);
                file.Flush(flushToDisk: true);
            }
            NoRedirect(target);
            File.Move(stage, target);
            owned = false;
            return true;
        }
        finally
        {
            if (owned) try { NoRedirect(stage); File.Delete(stage); } catch (Exception e) when (Expected(e)) { }
        }
    }

    internal bool Remove(string id)
    {
        if (!ValidId(id)) return false;
        try
        {
            var path = Asset(id);
            NoRedirect(path);
            File.Delete(path);
            return true;
        }
        catch (Exception e) when (Expected(e)) { return false; }
    }

    internal static bool Expected(Exception e) => e is InvalidDataException or IOException or UnauthorizedAccessException or SecurityException or
        ArgumentException or NotSupportedException or FormatException or System.Runtime.InteropServices.COMException or InvalidOperationException;
}
