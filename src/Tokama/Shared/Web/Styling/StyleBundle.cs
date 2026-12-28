using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Tokama.Shared.Web.Styling;

/// <summary>
/// All stylesheets of <c>src/Tokama/Styles/</c> as one stylesheet: tokens, base, components, then the features that
/// are enabled in this host. Built once at startup; the hash in <see cref="Href"/> changes with the content.
/// </summary>
public sealed class StyleBundle
{
    private const string _lightSelector = ":root[data-theme=\"light\"]";
    private const string _systemSelector = ":root[data-theme=\"system\"], :root:not([data-theme])";
    private const string _themesFolder = "Styles/Shared/Tokens/Themes/";
    private const string _lightPath = _themesFolder + "light.css";

    private StyleBundle(string css, IReadOnlyList<string> themes)
    {
        Css = css;
        Themes = themes;
        Hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(css)))[..16];
        Href = string.Create(CultureInfo.InvariantCulture, $"/styles/{Hash}/app.css");
    }

    public string Css { get; }

    /// <summary>The first 16 hex characters of the SHA-256 of the UTF-8 bytes of <see cref="Css"/>.</summary>
    public string Hash { get; }

    public string Href { get; }

    /// <summary><c>system</c>, then the file names in <c>Tokens/Themes</c> without extension, in ordinal order.</summary>
    public IReadOnlyList<string> Themes { get; }

    /// <summary>Reads every embedded <c>Styles/**.css</c> resource of <paramref name="assembly"/>.</summary>
    public static StyleBundle Load(Assembly assembly, Func<string, bool> featureEnabled)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var files = new List<StyleFile>();
        foreach (var resource in assembly.GetManifestResourceNames())
        {
            var path = resource.Replace('\\', '/');
            if (!path.StartsWith("Styles/", StringComparison.Ordinal) || !path.EndsWith(".css", StringComparison.Ordinal))
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"Embedded resource '{resource}' cannot be read.");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            files.Add(new StyleFile(path, reader.ReadToEnd()));
        }

        return Compose(files, featureEnabled);
    }

    public static StyleBundle Compose(IReadOnlyList<StyleFile> files, Func<string, bool> featureEnabled)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(featureEnabled);

        var tokens = new List<StyleFile>();
        var themes = new List<StyleFile>();
        var baseFiles = new List<StyleFile>();
        var components = new List<StyleFile>();
        var features = new List<StyleFile>();

        foreach (var file in files)
        {
            var path = file.Path;
            if (path.StartsWith(_themesFolder, StringComparison.Ordinal) && IsDirectChild(path, _themesFolder))
            {
                themes.Add(file);
            }
            else if (path.StartsWith("Styles/Shared/Tokens/", StringComparison.Ordinal) && IsDirectChild(path, "Styles/Shared/Tokens/"))
            {
                tokens.Add(file);
            }
            else if (path.StartsWith("Styles/Shared/Base/", StringComparison.Ordinal) && IsDirectChild(path, "Styles/Shared/Base/"))
            {
                baseFiles.Add(file);
            }
            else if (path.StartsWith("Styles/Shared/Components/", StringComparison.Ordinal))
            {
                components.Add(file);
            }
            else if (FeatureName(path) is { } name)
            {
                if (featureEnabled(name))
                {
                    features.Add(file);
                }
            }
            else
            {
                throw new InvalidOperationException($"Style file '{path}' is outside the styles tree.");
            }
        }

        var byPath = Comparer<StyleFile>.Create((a, b) => string.CompareOrdinal(a.Path, b.Path));
        tokens.Sort(byPath);
        themes.Sort(byPath);
        baseFiles.Sort(byPath);
        components.Sort(byPath);
        features.Sort(byPath);

        var css = new StringBuilder("@layer tokens, base, components, features;\n");
        foreach (var file in tokens.Concat(themes))
        {
            AppendLayer(css, "tokens", file.Path, file.Css);
        }

        if (themes.Find(f => f.Path == _lightPath) is { } light)
        {
            var at = light.Css.IndexOf(_lightSelector, StringComparison.Ordinal);
            if (at < 0)
            {
                throw new InvalidOperationException($"'{_lightPath}' has no rule for {_lightSelector}.");
            }

            var system = string.Concat(light.Css.AsSpan(0, at), _systemSelector, light.Css.AsSpan(at + _lightSelector.Length));
            AppendLayer(css, "tokens", "system: " + _lightPath, "@media (prefers-color-scheme: light) {\n" + system.TrimEnd() + "\n}");
        }

        foreach (var file in baseFiles)
        {
            AppendLayer(css, "base", file.Path, file.Css);
        }

        foreach (var file in components)
        {
            AppendLayer(css, "components", file.Path, file.Css);
        }

        foreach (var file in features)
        {
            AppendLayer(css, "features", file.Path, file.Css);
        }

        var themeNames = themes
            .Select(f => System.IO.Path.GetFileNameWithoutExtension(f.Path))
            .Order(StringComparer.Ordinal);
        return new StyleBundle(css.ToString(), ["system", .. themeNames]);
    }

    private static bool IsDirectChild(string path, string folder) => path.IndexOf('/', folder.Length) < 0;

    /// <summary>The feature folder of <c>Styles/Features/&lt;Name&gt;/…</c>, or null for any other path.</summary>
    private static string? FeatureName(string path)
    {
        const string prefix = "Styles/Features/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var slash = path.IndexOf('/', prefix.Length);
        return slash > prefix.Length ? path[prefix.Length..slash] : null;
    }

    private static void AppendLayer(StringBuilder css, string layer, string path, string text) =>
        css.Append("@layer ").Append(layer).Append(" {\n/* ").Append(path).Append(" */\n").Append(text).Append("\n}\n");
}
