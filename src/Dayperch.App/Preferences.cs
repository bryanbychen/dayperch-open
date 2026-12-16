// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dayperch.Core;

namespace Dayperch.App;

internal sealed class Preferences(string folder)
{
    // Persist required fields, even though the UI options have optional defaults.
    private sealed record LegacyDocument(int Version, ThemeChoice Choice, Placement Layer,
        string Cjk, string Latin, double Opacity, bool Locked, bool PassThrough, bool Month);

    private sealed record Document(int Version, ThemeChoice Choice, Placement Layer,
        string Cjk, string Latin, double Opacity, bool Locked, bool PassThrough, bool Month,
        ColorSet Colors, int Radius, int CardWidth, int CardHeight, int TextSize, int LineGap,
        bool Visible, bool ShowLocations, bool ShowProgress, bool QuietStart, DayOfWeek FirstDay, bool Compact,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RefreshMinutes = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ReminderMinutes = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ShowCompleted = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DefaultDuration = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CategoryRules = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? DeveloperModeEnabled = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? InterfaceFont = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? InterfaceTextSize = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PanelBackdrop? AppBackdrop = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? PanelOpacity = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UserBackdropId = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BackdropGallery = null);

    private const int AdvancedVersion = 4, DeveloperVersion = 5, PersonalizationVersion = 6, LocalBackdropVersion = 7, BackdropGalleryVersion = 8;
    private const int MaxBytes = 128 * 1024;
    private readonly string _path = Path.Combine(Path.GetFullPath(folder), "preferences.json");
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions Json = new()
    {
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 2,
        WriteIndented = true
    };

    public (Options Options, bool Month) Load() => ReadExisting() ??
        (new Options(Choice: ThemeChoice.Dark, Colors: ColorSet.Rust, AppBackdrop: PersonalizationPolicy.PreviewDefaultBackdrop,
            PanelOpacity: PersonalizationPolicy.PreviewDefaultOpacity), false);

    private (Options Options, bool Month)? ReadExisting()
    {
        try
        {
            using var input = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length is <= 0 or > MaxBytes) throw Invalid();
            byte[] bytes = new byte[(int)input.Length];
            input.ReadExactly(bytes);
            string text = Utf8.GetString(bytes);
            var root = JsonSerializer.Deserialize<JsonElement>(text, Json);
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Version", out var number) ||
                number.ValueKind != JsonValueKind.Number || !number.TryGetInt32(out int version)) throw Invalid();

            if (version == 1)
            {
                // Project the old data into defaults in memory. Only an explicit Save upgrades the file.
                var legacy = root.Deserialize<LegacyDocument>(Json) ?? throw Invalid();
                if (legacy.Opacity < .5) throw Invalid();
                var migrated = new Options(legacy.Choice, legacy.Layer, legacy.Cjk, legacy.Latin,
                    legacy.Opacity, legacy.Locked, legacy.PassThrough);
                Validate(migrated);
                return (migrated, legacy.Month);
            }
            if (version is not (2 or 3 or AdvancedVersion or DeveloperVersion or PersonalizationVersion or LocalBackdropVersion or BackdropGalleryVersion)) throw Invalid();
            var doc = root.Deserialize<Document>(Json) ?? throw Invalid();
            if (version == 2 ? doc.RefreshMinutes != null || doc.ReminderMinutes != null :
                doc.RefreshMinutes == null || doc.ReminderMinutes == null) throw Invalid();
            if (version < AdvancedVersion
                ? doc.ShowCompleted != null || doc.DefaultDuration != null || doc.CategoryRules != null
                : doc.ShowCompleted == null || doc.DefaultDuration == null || doc.CategoryRules == null) throw Invalid();
            if (version >= DeveloperVersion ? doc.DeveloperModeEnabled is null : root.TryGetProperty("DeveloperModeEnabled", out _)) throw Invalid();
            bool hasPhoto = root.TryGetProperty("UserBackdropId", out _);
            bool hasGallery = root.TryGetProperty("BackdropGallery", out _);
            if (version == BackdropGalleryVersion)
            {
                if (!BackdropGalleryPolicy.Valid(doc.BackdropGallery) || BackdropGalleryPolicy.Ids(doc.BackdropGallery!).Length < 2 ||
                    (doc.AppBackdrop == PanelBackdrop.LocalPhoto ? !LocalBackdropStore.ValidId(doc.UserBackdropId) : hasPhoto)) throw Invalid();
            }
            else if (hasGallery || (version == LocalBackdropVersion ? !LocalBackdropStore.ValidId(doc.UserBackdropId) : hasPhoto)) throw Invalid();
            string gallery = version == LocalBackdropVersion ? doc.UserBackdropId! : doc.BackdropGallery ?? "";
            if (version >= PersonalizationVersion
                ? doc.InterfaceFont is null || doc.InterfaceTextSize is null || doc.AppBackdrop is null || doc.PanelOpacity is null
                : root.TryGetProperty("InterfaceFont", out _) || root.TryGetProperty("InterfaceTextSize", out _) ||
                  root.TryGetProperty("AppBackdrop", out _) || root.TryGetProperty("PanelOpacity", out _)) throw Invalid();
            var options = new Options(doc.Choice, doc.Layer, doc.Cjk, doc.Latin,
                doc.Opacity, doc.Locked, doc.PassThrough, Colors: doc.Colors, Radius: doc.Radius,
                CardWidth: doc.CardWidth, CardHeight: doc.CardHeight, TextSize: doc.TextSize,
                LineGap: doc.LineGap, Visible: doc.Visible, ShowLocations: doc.ShowLocations,
                ShowProgress: doc.ShowProgress, QuietStart: doc.QuietStart, FirstDay: doc.FirstDay, Compact: doc.Compact,
                RefreshMinutes: SubscriptionRefresh.FromSaved(doc.RefreshMinutes), ReminderMinutes: doc.ReminderMinutes ?? -1,
                ShowCompleted: doc.ShowCompleted ?? false, DefaultDuration: doc.DefaultDuration ?? 0, CategoryRules: doc.CategoryRules ?? "",
                DeveloperModeEnabled: doc.DeveloperModeEnabled ?? false, InterfaceFont: doc.InterfaceFont ?? "",
                InterfaceTextSize: doc.InterfaceTextSize ?? PersonalizationPolicy.DefaultTextSize,
                AppBackdrop: doc.AppBackdrop ?? PanelBackdrop.Plain, PanelOpacity: doc.PanelOpacity ?? PersonalizationPolicy.DefaultPanelOpacity,
                UserBackdropId: doc.AppBackdrop == PanelBackdrop.LocalPhoto ? doc.UserBackdropId ?? "" : "", BackdropGallery: gallery);
            Validate(options);
            return (options, doc.Month);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException or EndOfStreamException)
        {
            throw Invalid();
        }
    }

    public void Save(Options options, bool month)
    {
        Validate(options);
        var photoIds = BackdropGalleryPolicy.Ids(options.BackdropGallery);
        bool localBackdrop = photoIds.Length != 0;
        bool gallery = photoIds.Length > 1;
        bool personalization = localBackdrop || options.InterfaceFont.Length != 0 || options.InterfaceTextSize != PersonalizationPolicy.DefaultTextSize ||
            options.AppBackdrop != PanelBackdrop.Plain || options.PanelOpacity != PersonalizationPolicy.DefaultPanelOpacity;
        bool advanced = personalization || options.DeveloperModeEnabled || options.ShowCompleted || options.DefaultDuration != 0 || options.CategoryRules.Length > 0;
        bool customSchedule = advanced || options.RefreshMinutes != SubscriptionRefresh.DefaultMinutes || options.ReminderMinutes != -1;
        var doc = new Document(gallery ? BackdropGalleryVersion : localBackdrop ? LocalBackdropVersion : personalization ? PersonalizationVersion : options.DeveloperModeEnabled ? DeveloperVersion : advanced ? AdvancedVersion : customSchedule ? 3 : 2, options.Choice, options.Layer, options.Cjk,
            options.Latin, options.Opacity, options.Locked, options.PassThrough, month,
            options.Colors, options.Radius, options.CardWidth, options.CardHeight, options.TextSize,
            options.LineGap, options.Visible, options.ShowLocations, options.ShowProgress, options.QuietStart,
            options.FirstDay, options.Compact, customSchedule ? options.RefreshMinutes : null,
            customSchedule ? options.ReminderMinutes : null, advanced ? options.ShowCompleted : null,
            advanced ? options.DefaultDuration : null, advanced ? options.CategoryRules : null,
            personalization || options.DeveloperModeEnabled ? options.DeveloperModeEnabled : null,
            personalization ? options.InterfaceFont : null, personalization ? options.InterfaceTextSize : null,
            personalization ? options.AppBackdrop : null, personalization ? options.PanelOpacity : null,
            gallery ? (options.UserBackdropId.Length > 0 ? options.UserBackdropId : null) : photoIds.FirstOrDefault(),
            gallery ? options.BackdropGallery : null);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(doc, Json);
        // Never replace a damaged, unreadable, or newer file with the UI's fallback values.
        bool replacing = ReadExisting().HasValue;
        string directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);
        string staged = Path.Combine(directory, $".preferences-{Guid.NewGuid():N}.tmp");
        bool owned = false;
        try
        {
            using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owned = true;
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            if (replacing) File.Replace(staged, _path, null);
            else File.Move(staged, _path);
            owned = false;
        }
        finally
        {
            if (owned) File.Delete(staged);
        }
    }

    private static void Validate(Options options)
    {
        if (options == null || !Enum.IsDefined(options.Choice) || !Enum.IsDefined(options.Layer) ||
            !Enum.IsDefined(options.Colors) || !Enum.IsDefined(options.FirstDay) || !Enum.IsDefined(options.AppBackdrop) ||
            !PersonalizationPolicy.KnownFont(options.InterfaceFont) ||
            !BackdropGalleryPolicy.Valid(options.BackdropGallery) || options.UserBackdropId == null ||
            (options.AppBackdrop == PanelBackdrop.LocalPhoto ?
                !LocalBackdropStore.ValidId(options.UserBackdropId) ||
                !BackdropGalleryPolicy.Ids(options.BackdropGallery).Contains(options.UserBackdropId, StringComparer.Ordinal)
                : options.UserBackdropId.Length != 0) ||
            options.InterfaceTextSize is < PersonalizationPolicy.MinTextSize or > PersonalizationPolicy.MaxTextSize ||
            options.PanelOpacity is < PersonalizationPolicy.MinPanelOpacity or > PersonalizationPolicy.DefaultPanelOpacity ||
            options.DefaultDuration is not (0 or 15 or 30 or 45 or 60 or 90 or 120) ||
            !CategoryMap.Valid(options.CategoryRules) ||
            SubscriptionRefresh.IndexOf(options.RefreshMinutes) < 0 ||
            options.ReminderMinutes is not (-1 or 0 or 5 or 10 or 15 or 30 or 60) ||
            options.Radius is < 0 or > 28 ||
            options.CardWidth is < 340 or > 560 || options.CardHeight is < 420 or > 760 ||
            options.TextSize is < 12 or > 22 || options.LineGap is < 0 or > 16 ||
            !double.IsFinite(options.Opacity) || options.Opacity is < .2 or > 1 ||
            (options.PassThrough && !options.Locked)) throw Invalid();

        // Match ControlCenter's supported names without querying fonts installed on this PC.
        if (options.Cjk is not ("Microsoft YaHei UI" or "Microsoft YaHei" or "SimSun" or "SimHei"
            or "DengXian" or "KaiTi" or "Noto Sans CJK SC" or "Global User Interface")) throw Invalid();
        if (options.Latin is not ("Segoe UI" or "Segoe UI Variable" or "Arial" or "Verdana"
            or "Georgia" or "Consolas" or "Calibri" or "Global User Interface")) throw Invalid();
    }

    private static InvalidDataException Invalid() => new(L.T("Shell.BadPreferences"));
}
