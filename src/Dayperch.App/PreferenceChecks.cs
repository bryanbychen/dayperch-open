// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Dayperch.Core;

namespace Dayperch.App;

internal static class PreferenceChecks
{
    internal static void Run(string root, Action<bool, string> require)
    {
        string folder = Path.Combine(Path.GetFullPath(root), $"preferences-{Guid.NewGuid():N}");
        string path = Path.Combine(folder, "preferences.json");
        var store = new Preferences(folder);
        var custom = new Options(ThemeChoice.Dark, Placement.Topmost, "KaiTi", "Consolas", .5, true, true);

        static bool Rejected(Action operation)
        {
            try { operation(); return false; }
            catch (InvalidDataException) { return true; }
        }

        void CheckDamaged(byte[] bytes, string reason)
        {
            File.WriteAllBytes(path, bytes);
            require(Rejected(() => store.Load()) &&
                Rejected(() => new Preferences(folder).Save(custom, true)) &&
                File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes) &&
                Directory.GetFileSystemEntries(folder).Length == 1,
                $"preferences reject and preserve {reason}");
        }

        try
        {
            var fresh = store.Load();
            require(fresh == (new Options(Choice: ThemeChoice.Dark, Colors: ColorSet.Rust, AppBackdrop: PanelBackdrop.WarmGlow, PanelOpacity: 75), false) && !Directory.Exists(folder) &&
                Themes.Resolve(fresh.Options.Choice, false, fresh.Options.Colors).IsDark,
                "a fresh profile uses Dark and Rust even under light Windows, without writing preferences");
            Directory.CreateDirectory(folder);
            byte[] legacy = Encoding.UTF8.GetBytes("""
                {"Version":1,"Choice":2,"Layer":2,"Cjk":"KaiTi","Latin":"Consolas",
                 "Opacity":0.5,"Locked":true,"PassThrough":true,"Month":true}
                """);
            File.WriteAllBytes(path, legacy);
            var migrated = store.Load();
            require(migrated == (custom, true) && migrated.Options.FirstDay == DayOfWeek.Monday &&
                migrated.Options.Visible && !migrated.Options.QuietStart && migrated.Options.Colors == ColorSet.Lagoon &&
                File.ReadAllBytes(path).AsSpan().SequenceEqual(legacy),
                "v1 preserves all previous preferences and supplies widget defaults without writing");
            store.Save(migrated.Options, migrated.Month);
            var upgraded = File.ReadAllBytes(path);
            require(JsonNode.Parse(upgraded)!["Version"]!.GetValue<int>() == 2 &&
                new Preferences(folder).Load() == migrated,
                "the next explicit save upgrades v1 to a readable v2 document");
            store.Save(custom, true);
            require(new Preferences(folder).Load() == (custom, true) &&
                File.ReadAllBytes(path).AsSpan().SequenceEqual(upgraded),
                "repeated saves preserve the same canonical v2 data and month selection");

            File.WriteAllBytes(path, Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(legacy).Replace("0.5", "0.92")));
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var existing = store.Load();
                store.Save(existing.Options, existing.Month);
                require(store.Load() == (custom with { Opacity = .92 }, true), "v1 at 92% opacity and month view survives repeated upgrade");
            }
            require(fresh.Options.RefreshMinutes == 10,
                "missing-profile refresh defaults to ten minutes");
            require(new Preferences(folder).Load().Options.RefreshMinutes == 10,
                "a legacy document without an explicit interval takes the ten-minute default");
            foreach (int interval in SubscriptionRefresh.Choices)
            {
                var edited = custom with { RefreshMinutes = interval };
                store.Save(edited, false);
                require(new Preferences(folder).Load().Options.RefreshMinutes == interval,
                    $"explicit {interval}-minute selection survives the first save and a new preferences reader");
            }
            store.Save(custom with { RefreshMinutes = 30 }, false);
            var oldInterval = JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
            foreach (int prior in new[] { 0, 15, 30, 60 })
            {
                oldInterval["RefreshMinutes"] = prior;
                byte[] fixture = Encoding.UTF8.GetBytes(oldInterval.ToJsonString());
                File.WriteAllBytes(path, fixture);
                var old = store.Load();
                int expected = prior == 15 ? 30 : prior;
                require(old.Options.RefreshMinutes == expected && File.ReadAllBytes(path).AsSpan().SequenceEqual(fixture),
                    $"explicit old {prior}-minute interval reads as {expected} without touching the saved file");
                store.Save(old.Options, old.Month);
                require(JsonNode.Parse(File.ReadAllBytes(path))!["RefreshMinutes"]!.GetValue<int>() == expected,
                    $"an explicit save after loading old interval {prior} persists {expected}");
            }
            var schedule = custom with { RefreshMinutes = 0, ReminderMinutes = 10 };
            store.Save(schedule, true);
            require(new Preferences(folder).Load() == (schedule, true), "manual refresh and reminders persist alongside month view");
            var compact = custom with
            {
                Colors = ColorSet.Graphite, Radius = 0, CardWidth = 340, CardHeight = 420,
                TextSize = 12, LineGap = 0, Opacity = .2, Visible = false, QuietStart = true,
                ShowLocations = false, ShowProgress = false, FirstDay = DayOfWeek.Sunday, Compact = true
            };
            store.Save(compact, false);
            require(new Preferences(folder).Load() == (compact, false),
                "minimum widget dimensions and hidden tray-only startup survive reload");
            var large = custom with
            {
                Colors = ColorSet.Ember, Radius = 28, CardWidth = 560, CardHeight = 760,
                TextSize = 22, LineGap = 16, Opacity = 1, ShowProgress = false
            };
            foreach (var day in Enum.GetValues<DayOfWeek>())
            {
                var variant = large with { FirstDay = day };
                store.Save(variant, true);
                require(new Preferences(folder).Load() == (variant, true),
                    $"maximum widget settings and a week starting on {day} survive reload");
            }
            foreach (var color in Enum.GetValues<ColorSet>())
            {
                var variant = custom with { Colors = color, ShowLocations = false };
                store.Save(variant, false);
                require(new Preferences(folder).Load() == (variant, false),
                    $"widget color {color} persists independently of location and progress toggles");
            }

            var savedTheme = custom with { Choice = ThemeChoice.System, Colors = ColorSet.Azure };
            store.Save(savedTheme, false);
            require(new Preferences(folder).Load() == (savedTheme, false), "a stored System theme and Azure color override fresh defaults");

            var fallback = new Options(ThemeChoice.Light, Placement.Normal, "Global User Interface",
                "Global User Interface", 1, true, false);
            store.Save(fallback, false);
            require(new Preferences(folder).Load() == (fallback, false) &&
                Directory.GetFileSystemEntries(folder).Length == 1,
                "atomic replacement persists fallback fonts and week view without leftover files");
            store.Save(new Options(), false);
            var valid = File.ReadAllBytes(path);
            require(store.Load() == (new Options(), false), "default preferences round-trip");

            var developer = custom with { ShowCompleted = true, DefaultDuration = 45, DeveloperModeEnabled = true };
            var normal = developer with { DeveloperModeEnabled = false };
            store.Save(normal, true);
            var v4 = File.ReadAllBytes(path);
            var oldAdvanced = new Preferences(folder).Load();
            require(oldAdvanced == (normal, true) && File.ReadAllBytes(path).AsSpan().SequenceEqual(v4),
                "v4 advanced settings load with developer mode off without migration writes");
            store.Save(developer, true);
            var enabled = File.ReadAllBytes(path);
            var v5 = JsonNode.Parse(enabled)!.AsObject();
            require(v5["Version"]!.GetValue<int>() == 5 && v5["DeveloperModeEnabled"]!.GetValue<bool>() &&
                new Preferences(folder).Load() == (developer, true),
                "v5 saves the explicit developer opt-in without changing other settings");
            v5["DeveloperModeEnabled"] = 1;
            CheckDamaged(Encoding.UTF8.GetBytes(v5.ToJsonString()), "a nonboolean developer mode setting");
            File.WriteAllBytes(path, enabled);
            store.Save(normal, true);
            require(new Preferences(folder).Load() == (normal, true) && File.ReadAllBytes(path).AsSpan().SequenceEqual(v4),
                "turning developer mode off preserves v4 settings and restores downgrade compatibility");
            File.WriteAllBytes(path, valid);

            (string Reason, Options Draft)[] invalid =
            [
                ("unsupported refresh interval", custom with { RefreshMinutes = 2 }),
                ("unsupported reminder offset", custom with { ReminderMinutes = 2 }),
                ("unknown theme", custom with { Choice = (ThemeChoice)99 }),
                ("unknown placement", custom with { Layer = (Placement)(-1) }),
                ("Latin font in CJK slot", custom with { Cjk = "Consolas" }),
                ("CJK font in Latin slot", custom with { Latin = "KaiTi" }),
                ("unknown font", custom with { Latin = "Unknown" }),
                ("NaN opacity", custom with { Opacity = double.NaN }),
                ("infinite opacity", custom with { Opacity = double.PositiveInfinity }),
                ("opacity below minimum", custom with { Opacity = .199 }),
                ("opacity above maximum", custom with { Opacity = 1.001 }),
                ("unknown color set", custom with { Colors = (ColorSet)999 }),
                ("invalid first day", custom with { FirstDay = (DayOfWeek)7 }),
                ("negative radius", custom with { Radius = -1 }),
                ("excessive radius", custom with { Radius = 29 }),
                ("width below minimum", custom with { CardWidth = 339 }),
                ("width above maximum", custom with { CardWidth = 561 }),
                ("height below minimum", custom with { CardHeight = 419 }),
                ("height above maximum", custom with { CardHeight = 761 }),
                ("text size below minimum", custom with { TextSize = 11 }),
                ("text size above maximum", custom with { TextSize = 23 }),
                ("negative line gap", custom with { LineGap = -1 }),
                ("excessive line gap", custom with { LineGap = 17 }),
                ("unlocked click-through", custom with { Locked = false })
            ];
            foreach (var (reason, item) in invalid)
                require(Rejected(() => store.Save(item, true)) &&
                    File.ReadAllBytes(path).AsSpan().SequenceEqual(valid),
                    $"preference draft with {reason} rejected without changing disk");

            byte[] Modified(Action<JsonObject> change)
            {
                var json = JsonNode.Parse(valid)!.AsObject();
                change(json);
                return Encoding.UTF8.GetBytes(json.ToJsonString());
            }

            CheckDamaged(valid[..(valid.Length / 2)], "truncated JSON");
            CheckDamaged([0xff, 0xfe, 0xff], "invalid UTF-8");
            CheckDamaged(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(legacy).Replace("0.5", "0.49")),
                "a v1 opacity below its original minimum");
            CheckDamaged(Modified(doc => doc["Version"] = 1), "v2 fields mislabeled as v1");
            CheckDamaged(Modified(doc => doc["Version"] = "2"), "a nonnumeric version");
            CheckDamaged(Modified(doc => doc["Version"] = 99), "a future version");
            CheckDamaged(Modified(doc => doc.Remove("Month")), "a missing required field");
            CheckDamaged(Modified(doc => doc.Remove("QuietStart")), "an incomplete v2 settings document");
            CheckDamaged(Modified(doc => doc["Visible"] = 1), "a nonboolean visibility setting");
            CheckDamaged(Modified(doc => doc["CardHeight"] = 419), "an invalid widget height");
            CheckDamaged(Modified(doc => doc["Colors"] = 100), "an unknown color set");
            CheckDamaged(Modified(doc => doc["FirstDay"] = -1), "an invalid week start");
            CheckDamaged(Modified(doc => doc["Choice"] = 100), "an unknown theme");
            CheckDamaged(Modified(doc => doc["Layer"] = -1), "an unknown placement");
            CheckDamaged(Modified(doc => doc["Latin"] = "KaiTi"), "a font from the wrong list");
            CheckDamaged(Modified(doc => doc["Opacity"] = 1.5), "out-of-range opacity");
            CheckDamaged(Modified(doc => doc["PassThrough"] = true), "unlocked click-through");
            CheckDamaged(Encoding.UTF8.GetBytes("{\"Version\":2," + Encoding.UTF8.GetString(valid)[1..]),
                "a repeated JSON property");
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                File.Delete(path);
                Directory.Delete(folder);
            }
        }
    }
}
