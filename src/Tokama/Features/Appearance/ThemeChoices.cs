using Tokama.Shared.Web.Styling;

namespace Tokama.Features.Appearance;

internal sealed record ThemeChoice(string Name, string Label, string Icon);

internal static class ThemeChoices
{
    /// <summary>In menu order. A theme file with no line here is not offered.</summary>
    private static readonly ThemeChoice[] _all =
    [
        new(ThemeCookie.Default, "Match my device", "monitor"),
        new("light", "Light", "sun"),
        new("dark", "Night", "moon"),
    ];

    /// <summary>The choices whose theme the bundle has.</summary>
    public static IReadOnlyList<ThemeChoice> In(StyleBundle styles) =>
        [.. _all.Where(choice => styles.Themes.Contains(choice.Name, StringComparer.Ordinal))];
}
