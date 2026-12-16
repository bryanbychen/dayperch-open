// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;

namespace Dayperch.App;

internal static class DesktopWorkflowChecks
{
    internal static void Run(string folder, Action<bool, string> require)
    {
        var area = System.Drawing.Rectangle.FromLTRB(-1920, 40, 0, 1080);
        require(DesktopHost.FittedPosition(area, 500, 400, -1914, 44, 15) == new System.Drawing.Point(-1920, 40),
            "widget snaps to the work-area edge on a negative-coordinate display");
        require(DesktopHost.FittedPosition(area, 500, 400, 99, 2000, 0) == new System.Drawing.Point(-500, 680),
            "off-screen widget position is clamped to reachable bounds");
        require(DesktopHost.FittedPosition(area, 500, 400, -1200, 245, 15) == new System.Drawing.Point(-1200, 245),
            "floating widget position is preserved away from edges");
        var target = Path.Combine(folder, "desktop-checks");
        var store = new DesktopState(target);
        require(store.Read() == default, "quick-add shortcut is off on a fresh profile");
        var state = new DesktopState.Value(-1820, 120, true);
        require(store.Write(state) && new DesktopState(target).Read() == state, "position and shortcut choice persist");
        File.WriteAllText(Path.Combine(target, "desktop-layout.json"), "not a valid layout");
        require(store.Read() == default, "damaged layout safely falls back to defaults");
    }
}
