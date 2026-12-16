// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dayperch.App;

internal static class LocalBackdropStoreChecks
{
    internal static void Run(string root, Action<bool,string> require)
    {
        string fixture = Path.Combine(root, "local-image-fixture");
        Directory.CreateDirectory(fixture);
        var source = Path.Combine(fixture, "fictional-private-path.png");
        var profile = Path.Combine(fixture, "isolated");
        var store = new LocalBackdropStore(profile);
        var pixel = BitmapSource.Create(24, 16, 96, 96, PixelFormats.Bgra32, null, new byte[24*16*4], 24*4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(pixel));
        using (var file = File.Create(source)) encoder.Save(file);
        var draft = LocalBackdropStore.Prepare(source);
        require(draft.Image.IsFrozen && LocalBackdropStore.ValidId(draft.Id) &&
            !Encoding.UTF8.GetString(draft.Encoded).Contains("fictional-private-path", StringComparison.Ordinal) &&
            !Directory.Exists(profile), "preparing a local background produces frozen content without storing a path or writing the profile");
        require(store.Install(draft) && !store.Install(draft), "install atomically stores one content-addressed background");
        File.Delete(source);
        require(new LocalBackdropStore(profile).Load(draft.Id) is { PixelWidth: 24, PixelHeight: 16, IsFrozen: true },
            "the background survives removing the original and recreating the profile reader");
        string invalid = Path.Combine(fixture, "fake.png");
        File.WriteAllBytes(invalid, new byte[64]);
        bool rejected = false;
        try { _ = LocalBackdropStore.Prepare(invalid); }
        catch (Exception e) when (LocalBackdropStore.Expected(e)) { rejected = true; }
        require(rejected && store.Load("../bad") == null && !store.Remove("../bad"),
            "invalid image bytes and noncanonical asset IDs are rejected");
        using (var file = File.Create(invalid)) file.SetLength(LocalBackdropStore.MaxBytes + 1L);
        rejected = false;
        try { _ = LocalBackdropStore.Prepare(invalid); }
        catch (Exception e) when (LocalBackdropStore.Expected(e)) { rejected = true; }
        require(rejected, "oversized input is rejected before image decoding");
        string jpeg = Path.Combine(fixture, "fictional-metadata.jpg");
        var metadata = new BitmapMetadata("jpg") { Comment = "synthetic-private-metadata" };
        var jpegEncoder = new JpegBitmapEncoder();
        jpegEncoder.Frames.Add(BitmapFrame.Create(pixel, null, metadata, null));
        using (var file = File.Create(jpeg)) jpegEncoder.Save(file);
        var normalized = LocalBackdropStore.Prepare(jpeg);
        require(normalized.Encoded[0] == 137 && normalized.Image.PixelWidth == 24 &&
            !Encoding.UTF8.GetString(normalized.Encoded).Contains("synthetic-private-metadata", StringComparison.Ordinal),
            "local JPEG raster is re-encoded as a PNG with no original comment metadata");
        byte[] oversizedPngHeader = (byte[])normalized.Encoded.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(oversizedPngHeader.AsSpan(16), 60_000);
        File.WriteAllBytes(invalid, oversizedPngHeader);
        rejected = false;
        try { _ = LocalBackdropStore.Prepare(invalid); }
        catch (Exception e) when (LocalBackdropStore.Expected(e)) { rejected = true; }
        require(rejected, "forged PNG pixel dimensions are rejected before calling WPF decoder");
        File.WriteAllBytes(Path.Combine(profile, "background-images", draft.Id + ".png"), new byte[64]);
        require(store.Load(draft.Id) == null && store.Remove(draft.Id) && store.Load(draft.Id) == null,
            "a corrupt stored asset falls back, and explicit removal clears only its owned filename");
    }
}
