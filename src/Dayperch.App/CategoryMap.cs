// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using Dayperch.Core;

namespace Dayperch.App;

// Store only non-default rules. Imported names must not become plaintext in preferences.
internal sealed partial class CategoryMap
{
    private readonly Dictionary<string, string> _rules = new();
    private readonly Dictionary<string, string> _keys = new(StringComparer.OrdinalIgnoreCase);
    private static string Hash(string name) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name.ToUpperInvariant())));
    private string Key(string name)
    {
        if (_keys.TryGetValue(name, out var value)) return value;
        if (_keys.Count >= 4096) _keys.Clear();
        return _keys[name] = Hash(name);
    }
    private static IEnumerable<string> Lines(string encoded) => encoded.Length == 0 ? [] : encoded.Split(';');
    internal static bool Valid(string encoded)
    {
        var pieces = encoded.Split('|');
        if (pieces.Length > 2 || pieces[0].Length > 73 * 1024 ||
            pieces.Length == 2 && !ValidCatalog(pieces[1])) return false;
        encoded = pieces[0];
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in Lines(encoded))
            if (line.Length is not (65 or 72) || !line.Take(64).All(Uri.IsHexDigit) ||
                !keys.Add(line[..64]) || keys.Count > 1024 || line[64] is not ('0' or '1') ||
                line.Length == 72 && !CalendarSource.ValidColor(line[65..])) return false;
        return true;
    }

    public CategoryMap(string encoded = "")
    {
        if (!Valid(encoded)) throw new ArgumentException(nameof(encoded));
        var pieces = encoded.Split('|');
        foreach (var line in Lines(pieces[0])) _rules[line[..64].ToUpperInvariant()] = line[64..];
        if (pieces.Length == 2)
            foreach (var category in DecodeCatalog(pieces[1])) _catalog.Add(category.Key, category);
    }
    public string Encode() => string.Join(';', _rules.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + x.Value)) + (_catalog.Count == 0 ? "" : "|" + EncodeCatalog(_catalog.Values));
    public bool Set(string name, bool visible, string? color)
    {
        var key = Key(name);
        if (visible && color == null) _rules.Remove(key);
        else if (_rules.Count == 1024 && !_rules.ContainsKey(key)) return false;
        else _rules[key] = (visible ? "1" : "0") + color;
        return true;
    }
    private string? Get(string name) => _rules.Count == 0 || name.Length == 0 ? null : _rules.GetValueOrDefault(Key(name));
    public bool Visible(string name) => Get(name)?[0] != '0';
    public bool Visible(AgendaItem item) => _rules.Count == 0 || item.Categories.All(Visible);
    private string? ExplicitColor(string name) => Get(name) is { Length: 8 } rule ? rule[1..] : null;
    public string? Color(string name) => ExplicitColor(name) ?? DefaultColor(name);
    internal static bool TryNormalizeColor(string input, out string? color)
    {
        color = null;
        input = input.Trim();
        if (input.Length == 0) return true;
        if (CalendarSource.ValidColor(input)) { color = input.ToUpperInvariant(); return true; }
        if (!input.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) || !input.EndsWith(')')) return false;
        var p = input[4..^1].Split(',');
        static bool Rgb(string channel, out byte value) => byte.TryParse(channel.Trim(), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out value);
        if (p.Length != 3 || !Rgb(p[0], out byte r) || !Rgb(p[1], out byte g) || !Rgb(p[2], out byte b)) return false;
        color = $"#{r:X2}{g:X2}{b:X2}";
        return true;
    }
    public string? Color(AgendaItem item)
    {
        if (item.EventColorHex is { } explicitColor) return explicitColor;
        foreach (var name in item.Categories)
            if (Color(name) is { } color) return color;
        return item.ColorHex;
    }
    internal static Brush? Swatch(string? hex)
    {
        if (hex == null || !CalendarSource.ValidColor(hex)) return null;
        var brush = new SolidColorBrush((System.Windows.Media.Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
