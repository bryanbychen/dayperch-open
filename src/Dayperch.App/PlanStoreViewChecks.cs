// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Dayperch.Core;
namespace Dayperch.App;
internal static class PlanStoreViewChecks
{
    internal static void Run(string root, Action<bool,string> require)
    {
        var map = new CategoryMap();
        var defaults = map.Keys([]);
        require(defaults.Length == 7 && defaults.Contains("builtin:work") && defaults.All(k => map.Color(k) != null),
            "seven built-in categories have stable IDs and default colors");
        string code = L.Code;
        try
        {
            L.Select("en");
            require(map.DisplayName("builtin:work") == "Work" && map.ResolveLabel("Work") == "builtin:work",
                "English category selection resolves to the stable ID");
            L.Select("zh-CN");
            require(map.DisplayName("builtin:work") == "工作" && map.ResolveLabel("工作") == "builtin:work",
                "localized categories resolve to the same stable ID");
        }
        finally { L.Select(code); }
        require(CategoryMap.TryNormalizeColor("rgb(25, 80, 205)", out var custom) && custom == "#1950CD" &&
            !CategoryMap.TryNormalizeColor("rgb(256, 0, 0)", out _), "custom color supports full hexadecimal and RGB values");
        map.Set("builtin:work", false, custom);
        require(map.Delete("builtin:work", []), "built-in category can be deleted without deleting plans");
        map = new CategoryMap(map.Encode());
        require(map.IsDeleted("builtin:work") && !map.Keys(["builtin:work"]).Contains("builtin:work") &&
            map.Visible("builtin:work") && map.Color("builtin:work") == custom && map.DisplayName("builtin:work") != "builtin:work",
            "deleted category stays omitted but old events retain their label, visibility and color after reload");
        string raw = new string('X', 65);
        require(map.Delete(raw, [raw]) && new CategoryMap(map.Encode()).DisplayName(raw) == raw,
            "deleting an imported category preserves its full long label");

        var path = Path.Combine(root, "plan-view-store");
        var store = new PlanStore(path);
        var day = new DateTime(2026,12,15);
        var task = new PlanEntry(Guid.NewGuid(),day,"Synthetic task",null,true,false, PlannedMinutes:30, LoggedExtraSeconds:24);
        var evt = new PlanEntry(Guid.NewGuid(),day,"Synthetic event",TimeSpan.FromHours(8),false,false,day.AddHours(9));
        int Schema()
        {
            var encrypted = File.ReadAllBytes(Path.Combine(path,"plans.dpapi"));
            var clear = ProtectedData.Unprotect(encrypted,"Dayperch.Plans"u8.ToArray(),DataProtectionScope.CurrentUser);
            try { using var doc = JsonDocument.Parse(clear);return doc.RootElement.GetProperty("Version").GetInt32(); }
            finally { CryptographicOperations.ZeroMemory(clear); }
        }
        static bool Rejected(Action run)
        { try { run(); return false; } catch(InvalidDataException) { return true; } }
        store.Load(); store.Put(task); store.Put(evt);
        require(Schema() == 4, "ordinary edits retain task-seconds v4 format");
        var bytes = File.ReadAllBytes(Path.Combine(path,"plans.dpapi"));
        require(Rejected(() => store.Put(evt with { EventColorHex = "#FFFFFF00" })) &&
            Rejected(() => store.Put(task with { EventColorHex = custom })) &&
            Rejected(() => store.Put(evt with { Repeat = CalendarRepeat.Weekly, RepeatUntil = day.AddDays(-1) })) &&
            bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(path,"plans.dpapi"))),
            "malformed colors, task colors and invalid repeats cannot change the saved file");
        store.Put(evt with { EventColorHex = "#1950cd", Category = "builtin:work", Repeat = CalendarRepeat.Weekly, RepeatUntil = day.AddDays(21) });
        var loaded = new PlanStore(path); loaded.Load();
        require(Schema() == 5 && loaded.Snapshot.Single(x => x.Id == evt.Id) is { EventColorHex:"#1950CD", Repeat:CalendarRepeat.Weekly } &&
            loaded.Snapshot.Single(x => x.Id == task.Id).LoggedExtraSeconds == 24,
            "v5 stores normalized event color and recurrence without losing older task seconds");
        var next = PersonalAgenda.ForDay(loaded.Snapshot,day.AddDays(7)).Single();
        require(next.EventColorHex == custom && next.IsRepeating && next.Start == day.AddDays(7).AddHours(8),
            "later recurrence projects the same explicit event color");
    }
}
