// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;

namespace Dayperch.App;

internal static class CategoryAdminChecks
{
    internal static void Run(string root, Action<bool, string> check)
    {
        var map = new CategoryMap();
        check(map.Manage(null, "Office", false, []), "create a category without a plan or calendar");
        var key = map.Keys([]).Single(x => x.StartsWith("cat:", StringComparison.Ordinal));
        map.Set(key, false, "#123456");
        check(map.Manage(key, "Office work", false, []), "rename a category without changing its stable identity");
        var restored = new CategoryMap(map.Encode());
        check(restored.ResolveLabel("Office work") == key && !restored.Visible(key) && restored.Color(key) == "#123456",
            "rename preserves existing entries, visibility and color after restarting");
        check(restored.Manage(key, "Office work", true, []) && new CategoryMap(restored.Encode()).IsArchived(key) &&
            restored.DisplayName(key) == "Office work", "archive does not erase existing category references");
        restored.ClearStyles();
        check(restored.IsArchived(key) && restored.Color(key) == null && restored.Visible(key),
            "reset styles keeps archived category definitions");
        check(!restored.Manage(null, "Office work", false, []) && restored.Manage(key, "Office work", false, []),
            "category labels are unique and archiving is reversible");
        var legacy = new CategoryMap();
        legacy.Set("old", true, "#654321");
        var migrated = new CategoryMap(legacy.Encode());
        check(migrated.Manage("old", "Renamed", false, ["old"]) && migrated.ResolveLabel("Renamed") == "old" &&
            migrated.Color("old") == "#654321", "legacy category names and style rules migrate without rewriting plans");
    }
}