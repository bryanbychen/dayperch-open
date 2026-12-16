// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using Dayperch.Core;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace Dayperch.App;

internal sealed partial class CategoryMap
{
    internal sealed record Definition(string Key, string Name, bool Archived, bool Deleted = false, bool Localized = false);
    private static readonly (string Key, string Token, string Color)[] Defaults =
    [
        ("builtin:study", "Study", "#3D65D2"), ("builtin:food", "Food", "#B55722"),
        ("builtin:sport", "Sport", "#247F62"), ("builtin:work", "Work", "#7247AA"),
        ("builtin:life", "Life", "#167A8C"), ("builtin:important", "Important", "#BE3158"),
        ("builtin:leisure", "Leisure", "#A37719")
    ];
    private static string? BuiltInLabel(string key)
    {
        var token = Defaults.FirstOrDefault(x => Same(x.Key, key)).Token;
        return token == null ? null : L.T("Settings.CategoryDefault" + token);
    }
    internal static string? DefaultColor(string key) => Defaults.FirstOrDefault(x => Same(x.Key, key)).Color;
    private readonly Dictionary<string, Definition> _catalog = new(StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions CatalogJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static Definition[] DecodeCatalog(string value) =>
        value.Length == 0 ? [] : JsonSerializer.Deserialize<Definition[]>(Convert.FromBase64String(value), CatalogJson)
            ?? throw new JsonException();
    private static string EncodeCatalog(IEnumerable<Definition> values) =>
        Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(values.OrderBy(x => x.Key, StringComparer.Ordinal), CatalogJson));
    private static bool Same(string a, string b) => StringComparer.OrdinalIgnoreCase.Equals(a, b);
    private static bool ValidName(string? s, int max) => s != null && s.Length > 0 && s.Length <= max &&
        s == s.Trim() && !s.Any(char.IsControl);
    private static bool ValidCatalog(string value)
    {
        if (value.Length > 36 * 1024) return false;
        try
        {
            var list = DecodeCatalog(value);
            return list.Length <= 128 && list.All(x => x != null && ValidName(x.Key, 100) && ValidName(x.Name, x.Deleted ? 100 : 48)) &&
                list.Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() == list.Length &&
                list.Where(x => !x.Deleted).Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == list.Count(x => !x.Deleted);
        }
        catch (Exception e) when (e is FormatException or JsonException) { return false; }
    }

    internal string DisplayName(string key) => _catalog.TryGetValue(key, out var category) && !category.Localized
        ? category.Name : BuiltInLabel(key) ?? key;
    internal bool IsDeleted(string key) => _catalog.GetValueOrDefault(key)?.Deleted == true;
    internal bool IsArchived(string key) => IsDeleted(key) || _catalog.GetValueOrDefault(key)?.Archived == true;
    internal string[] Keys(IEnumerable<string> observed) => observed.Concat(_catalog.Keys).Concat(Defaults.Select(x => x.Key))
        .Where(x => !IsDeleted(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(DisplayName, StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal string ResolveLabel(string name) => _catalog.Values.FirstOrDefault(x => !x.Deleted && Same(DisplayName(x.Key), name))?.Key ??
        Defaults.Select(x => x.Key).FirstOrDefault(key => !IsDeleted(key) && Same(DisplayName(key), name)) ?? name;

    internal bool Delete(string key, IEnumerable<string> observed)
    {
        if (!Keys(observed).Any(x => Same(x, key))) return false;
        var label = DisplayName(key);
        var def = _catalog.GetValueOrDefault(key) ?? new Definition(key, label, false, false, BuiltInLabel(key) != null);
        var removed = def with { Deleted = true, Archived = false };
        if (!ValidCatalog(EncodeCatalog(_catalog.Values.Where(x => !Same(x.Key, key)).Append(removed)))) return false;
        if (!Set(key, true, ExplicitColor(key))) return false;
        _catalog[key] = removed;
        return true;
    }

    internal bool Manage(string? key, string name, bool archived, IEnumerable<string> observed)
    {
        name = name.Trim();
        if (!ValidName(name, 48) || Keys(observed).Any(other => !Same(other, key ?? "") &&
            (Same(DisplayName(other), name) || Same(other, name)))) return false;
        key ??= "cat:" + Guid.NewGuid().ToString("N");
        if (!ValidName(key, 100)) return false;
        if (IsDeleted(key)) return false;
        string? localizedLabel = BuiltInLabel(key);
        bool localized = localizedLabel != null && Same(localizedLabel, name) &&
            (!_catalog.TryGetValue(key, out var current) || current.Localized);
        var updated = new Definition(key, localized ? Defaults.First(x => Same(x.Key, key)).Token : name, archived, false, localized);
        if (!ValidCatalog(EncodeCatalog(_catalog.Values.Where(x => !Same(x.Key, key)).Append(updated)))) return false;
        _catalog[key] = updated;
        return true;
    }

    internal void ClearStyles() => _rules.Clear();
}