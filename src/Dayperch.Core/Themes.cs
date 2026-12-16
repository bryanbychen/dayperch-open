// SPDX-License-Identifier: Apache-2.0
namespace Dayperch.Core;

public enum ThemeChoice { System, Light, Dark }
public enum ColorSet { Lagoon, Azure, Iris, Ember, Rose, Graphite, Rust }

public sealed record Palette(
    bool IsDark,
    string Background,
    string Surface,
    string Text,
    string Muted,
    string Accent,
    string Tint,
    string Border,
    string OnAccent);

public static class Themes
{
    private static readonly Palette Light = new(
        IsDark: false, Background: "#F7F8F6", Surface: "#FFFFFF",
        Text: "#192724", Muted: "#50655F", Accent: "#08695F",
        Tint: "#E1F1EC", Border: "#D5E2DD", OnAccent: "#FFFFFF");

    private static readonly Palette Dark = new(
        IsDark: true, Background: "#18201F", Surface: "#202D2B",
        Text: "#F0F5F3", Muted: "#ACC3BE", Accent: "#7BDBCA",
        Tint: "#26403B", Border: "#36514B", OnAccent: "#0B302A");

    private static readonly (Palette Day, Palette Night)[] Palettes =
    [
        (Light, Dark),
        (new(false, "#F3F7FD", "#FFFFFF", "#162438", "#455C79", "#245EC1", "#DEEBFF", "#CDD9E9", "#FFFFFF"),
         new(true, "#131F32", "#19283E", "#EFF5FF", "#ACC3DF", "#92BFFF", "#223E61", "#324C68", "#091E39")),
        (new(false, "#F8F6FE", "#FEFDFF", "#271F3B", "#615876", "#6741B3", "#EDE6FF", "#DED7EE", "#FFFFFF"),
         new(true, "#1F192F", "#2A223E", "#F7F0FF", "#C9BADA", "#CCB1FF", "#42345F", "#53446C", "#271449")),
        (new(false, "#FCF5E7", "#FFFCF6", "#362818", "#70583F", "#984317", "#F7E4C7", "#E3D3BA", "#FFFFFF"),
         new(true, "#261F1A", "#30261E", "#FFF3DE", "#D4BA9A", "#FFB578", "#543826", "#5E483A", "#341B08")),
        (new(false, "#FFF4F4", "#FFFCFC", "#392028", "#76505D", "#AE315F", "#FAE1EA", "#EDD4DC", "#FFFFFF"),
         new(true, "#281922", "#35222F", "#FFF2F6", "#DCB5C5", "#FFA5C1", "#552C43", "#634253", "#410E23")),
        (new(false, "#F4F4F3", "#FFFFFF", "#161819", "#55595F", "#282B30", "#E3E5E7", "#D4D7DA", "#FFFFFF"),
         new(true, "#141516", "#1D1E21", "#F6F6F7", "#BDBFC4", "#EEEEF0", "#383B40", "#47494C", "#101113")),
        (new(false, "#FCF3EF", "#FFFCFA", "#39251F", "#6E5149", "#A23D2D", "#F7E2DC", "#E9D3CC", "#FFFFFF"),
         new(true, "#241816", "#332320", "#FFF2EA", "#D6B8AE", "#FFA58C", "#502E25", "#664137", "#30130B"))
    ];

    public static Palette Resolve(ThemeChoice choice, bool systemDark, ColorSet colors)
    {
        var selected = Palettes[(int)colors];
        return Resolve(choice, systemDark).IsDark ? selected.Night : selected.Day;
    }

    // Only the host may observe the OS theme. The resolver has no provider or callback.
    public static Palette Resolve(ThemeChoice choice, bool systemDark) => choice switch
    {
        ThemeChoice.Light => Light,
        ThemeChoice.Dark => Dark,
        _ => systemDark ? Dark : Light
    };
}
