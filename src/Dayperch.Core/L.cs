// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;

namespace Dayperch.Core;

public static class L
{
    public sealed record LanguageOption(string Code, string Label)
    {
        public override string ToString() => Label;
    }

    public static IReadOnlyList<LanguageOption> Languages { get; } = Array.AsReadOnly(new LanguageOption[]
    {
        new("en", "English"), new("zh-CN", "简体中文"), new("ja-JP", "日本語"), new("ko-KR", "한국어"),
        new("fr-FR", "Français"), new("de-DE", "Deutsch"), new("it-IT", "Italiano"), new("ru-RU", "Русский"),
        new("es-ES", "Español"), new("pt-BR", "Português (Brasil)")
    });

    private static readonly Dictionary<string, FrozenDictionary<string,string>> Catalogs = Load();
    private static volatile string _code = "en";
    public static string Code => _code;
    public static bool English => Code == "en";
    public static bool Chinese => Code == "zh-CN";
    public static CultureInfo Culture => ForCulture(Code);
    public static IReadOnlyDictionary<string,string> Strings => Catalogs[Code];
    public static bool IsSupported(string? code) => code != null && Catalogs.ContainsKey(code);
    public static bool HasNativeKey(string code, string key) => Catalogs.TryGetValue(code, out var catalog) && catalog.ContainsKey(key);
    public static int NativeKeyCount(string code) => Catalogs.TryGetValue(code, out var catalog) ? catalog.Count : 0;
    private static CultureInfo ForCulture(string code) => CultureInfo.GetCultureInfo(code == "en" ? "en-US" : code);

    public static void Select(string code)
    {
        if (!IsSupported(code)) throw new ArgumentOutOfRangeException(nameof(code));
        _code = code;
    }

    public static string T(string key, params object[] values)
    {
        string language = Code;
        if (!Catalogs[language].TryGetValue(key, out string? text)) text = Catalogs["en"][key];
        return values.Length == 0 ? text : string.Format(ForCulture(language), text, values);
    }

    public static IEnumerable<KeyValuePair<string, string>> CurrentResources()
    {
        var language = Catalogs[Code];
        foreach (var (key, fallback) in Catalogs["en"])
            yield return new(key, language.TryGetValue(key, out var translation) ? translation : fallback);
    }

    private static Dictionary<string, FrozenDictionary<string,string>> Load()
    {
        var data = Languages.ToDictionary(x => x.Code, _ => new Dictionary<string, string>(StringComparer.Ordinal), StringComparer.Ordinal);
        var assembly = typeof(L).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("Dayperch.Strings.", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var doc = JsonDocument.Parse(stream);
            foreach (var language in doc.RootElement.EnumerateObject())
                foreach (var entry in language.Value.EnumerateObject())
                    data[language.Name].Add(entry.Name, entry.Value.GetString() ?? throw new InvalidDataException(entry.Name));
        }
        const string prefix = "Dayperch.Locale.";
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)))
        {
            string code = name[prefix.Length..^5];
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var doc = JsonDocument.Parse(stream);
            foreach (var item in doc.RootElement.EnumerateObject())
            {
                var localized = item.Value.GetString();
                if (!data["en"].TryGetValue(item.Name, out var original) || string.IsNullOrWhiteSpace(localized) ||
                    System.Text.CompositeFormat.Parse(localized).MinimumArgumentCount !=
                    System.Text.CompositeFormat.Parse(original).MinimumArgumentCount)
                    throw new InvalidDataException("Invalid localized key: " + code + "/" + item.Name);
                data[code].Add(item.Name, localized);
            }
        }
        return data.ToDictionary(pair => pair.Key, pair => pair.Value.ToFrozenDictionary(StringComparer.Ordinal), StringComparer.Ordinal);
    }
}
