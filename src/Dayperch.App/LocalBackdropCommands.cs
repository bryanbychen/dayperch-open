// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dayperch.Core;
using Microsoft.Win32;

namespace Dayperch.App;

public partial class App
{
    private LocalBackdropStore? _backdropFiles;
    private string? _loadedBackdropId;
    private BitmapSource? _loadedBackdrop;

    internal void InitializeBackdropFiles(string profile)
    {
        _backdropFiles = new LocalBackdropStore(profile);
        _loadedBackdropId = null;
        _loadedBackdrop = null;
        Center?.PersonalizationPage.InvalidatePhotoThumbnails();
    }

    internal BitmapSource? ResolveBackdrop(string id)
    {
        if (!LocalBackdropStore.ValidId(id)) return null;
        if (Center?.TryPreparedBackdrop(id, out var preview) == true) return preview!.Image;
        if (_loadedBackdropId != id)
        {
            _loadedBackdropId = id;
            _loadedBackdrop = _backdropFiles?.Load(id);
        }
        return _loadedBackdrop;
    }

    internal BitmapSource? ResolveBackdropThumbnail(string id)
    {
        if (SystemParameters.HighContrast || ResolveBackdrop(id) is not { } original) return null;
        double scale = Math.Min(1, 192d / Math.Max(original.PixelWidth, original.PixelHeight));
        // Crop inside each deliberately small swatch, never inside the application's content panes.
        BitmapSource scaled = scale < 1 ? new TransformedBitmap(original, new ScaleTransform(scale, scale)) : original;
        var rgba = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
        int stride = rgba.PixelWidth * 4;
        var pixels = new byte[stride * rgba.PixelHeight];
        rgba.CopyPixels(pixels, stride, 0);
        var thumb = BitmapSource.Create(rgba.PixelWidth, rgba.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        thumb.Freeze();
        return thumb;
    }

    private BitmapSource? PictureFor(Options options) =>
        options.AppBackdrop == PanelBackdrop.LocalPhoto && !SystemParameters.HighContrast
            ? ResolveBackdrop(options.UserBackdropId) : null;

    internal void ForgetBackdrop(string id)
    {
        if (_loadedBackdropId != id) return;
        _loadedBackdropId = null;
        _loadedBackdrop = null;
    }

    internal void RememberBackdrop(PreparedBackdrop draft)
    {
        _loadedBackdropId = draft.Id;
        _loadedBackdrop = draft.Image;
    }
}

public partial class ControlCenter
{
    private readonly Dictionary<string, PreparedBackdrop> _preparedBackdrops = new(StringComparer.Ordinal);
    private bool HasPreparedBackdrops => _preparedBackdrops.Count != 0;
    internal bool TryPreparedBackdrop(string id, out PreparedBackdrop? prepared) => _preparedBackdrops.TryGetValue(id, out prepared);

    private void RetainPreparedBackdrops(string gallery)
    {
        var retained = new HashSet<string>(BackdropGalleryPolicy.Ids(gallery), StringComparer.Ordinal);
        foreach (var id in _preparedBackdrops.Keys.Where(id => !retained.Contains(id)).ToArray())
            _preparedBackdrops.Remove(id);
    }

    internal void DiscardBackdropDraft()
    {
        if (!HasPreparedBackdrops) return;
        foreach (var id in _preparedBackdrops.Keys) _app.ForgetBackdrop(id);
        _preparedBackdrops.Clear();
        PersonalizationPage.InvalidatePhotoThumbnails();
    }

    // The verification runner substitutes only the native file picker result; it
    // still uses the buttons, decoding, draft, persistence and render paths.
    internal Func<Window, string[]?>? PickBackdropPaths { private get; set; }

    private void ImportBackdropFile()
    {
        if (TourActive || _app.ScreenPrivacy || PersonalizationPage.BackdropHighContrast ||
            PersonalizationTab.IsChecked != true) return;
        try
        {
            string[]? paths;
            if (PickBackdropPaths != null) paths = PickBackdropPaths(this);
            else
            {
                var picker = new OpenFileDialog
                {
                    Title = L.T("Personalization.ImportPhotos"),
                    Filter = "PNG / JPG / JPEG|*.png;*.jpg;*.jpeg", RestoreDirectory = true,
                    AddToRecent = false, CheckFileExists = true, Multiselect = true
                };
                paths = picker.ShowDialog(this) == true ? picker.FileNames : null;
            }
            if (paths is not { Length: > 0 }) return;
            if (paths.Length > BackdropGalleryPolicy.MaxPickFiles) { ShowGalleryLimit(); return; }

            var ids = new List<string>(BackdropGalleryPolicy.Ids(Draft.BackdropGallery));
            var additions = new Dictionary<string, PreparedBackdrop>(StringComparer.Ordinal);
            string selected = "";
            foreach (var path in paths)
            {
                var prepared = LocalBackdropStore.Prepare(path);
                if (selected.Length == 0) selected = prepared.Id;
                if (!ids.Contains(prepared.Id))
                {
                    if (ids.Count >= BackdropGalleryPolicy.MaxPhotos) { ShowGalleryLimit(); return; }
                    ids.Add(prepared.Id);
                    additions[prepared.Id] = prepared;
                }
                else if (!_preparedBackdrops.ContainsKey(prepared.Id) && _app.ResolveBackdrop(prepared.Id) == null)
                    additions[prepared.Id] = prepared;
            }

            // Publish the draft only after every item was validated and the whole batch fits.
            foreach (var (id, photo) in additions) _preparedBackdrops[id] = photo;
            PersonalizationPage.ApplyPhotos(BackdropGalleryPolicy.Encode(ids), selected);
            UpdateStatus(null);
        }
        catch (Exception error) when (LocalBackdropStore.Expected(error))
        {
            UpdateStatus(L.T("Personalization.PhotoBatchFailed"));
        }
    }

    private void ShowGalleryLimit() => UpdateStatus(L.T("Personalization.PhotoGalleryFull", BackdropGalleryPolicy.MaxPhotos));

    private void RemoveBackdropFile(string id)
    {
        if (TourActive || _app.ScreenPrivacy || PersonalizationTab.IsChecked != true ||
            PersonalizationPage.BackdropHighContrast) return;
        _preparedBackdrops.Remove(id);
        PersonalizationPage.RemovePhoto(id);
    }

    internal void OnPhotoSaved(string selected)
    {
        if (_preparedBackdrops.TryGetValue(selected, out var draft)) _app.RememberBackdrop(draft);
        _preparedBackdrops.Clear();
    }
}
