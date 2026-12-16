// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;

namespace Dayperch.App;

internal static class BackdropGalleryPolicy
{
    internal const int MaxPhotos = 8, MaxPickFiles = 8;
    internal static string[] Ids(string gallery) => gallery.Length == 0 ? [] : gallery.Split(';');
    internal static string Encode(IEnumerable<string> ids) => string.Join(';', ids);
    internal static bool Valid(string? gallery)
    {
        if (gallery == null || gallery.Length > MaxPhotos * 65 - 1) return false;
        var ids = Ids(gallery);
        return ids.Length <= MaxPhotos && ids.All(LocalBackdropStore.ValidId) &&
            ids.Distinct(StringComparer.Ordinal).Count() == ids.Length;
    }
}
