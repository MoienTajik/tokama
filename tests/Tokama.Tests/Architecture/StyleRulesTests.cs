using System.Text.RegularExpressions;

namespace Tokama.Tests.Architecture;

/// <summary>
/// The rules for CSS and views. Each rule is a pure check over a path and its text, so the
/// known-bad and known-good tables prove that a check bites without touching the repository.
/// </summary>
public sealed partial class StyleRulesTests
{
    private const string _styles = "src/Tokama/Styles/";
    private const string _layout = "src/Tokama/Shared/Web/_Layout.cshtml";

    /// <summary>Path prefixes of C# files that may mention a style, each with its reason.</summary>
    private static readonly string[] _inlineStyleAllowList =
    [
        "src/Tokama/Features/Notifications/Content/", // email HTML needs inline CSS
    ];

    private static readonly string[] _skippedFolders = ["bin", "obj", "node_modules"];

    private static readonly Lazy<string> _root = new(RepoRoot);

    // ---- The rules, one fact each ----------------------------------------------------------------------------

    [global::Xunit.Fact]
    public void Rule1_views_have_no_inline_style_script_or_raw_colour() =>
        AssertNoFailures(Files("src", ".cshtml").SelectMany(f => CheckViews(f, Read(f))));

    [global::Xunit.Fact]
    public void Rule2_code_and_scripts_set_no_style()
    {
        var failures = Files("src/Tokama", ".cs").SelectMany(f => CheckCode(f, Read(f)))
            .Concat(Files("src/Tokama/wwwroot", ".js").SelectMany(f => CheckScript(f, Read(f))));
        AssertNoFailures(failures);
    }

    [global::Xunit.Fact]
    public void Rule3_raw_values_only_in_tokens() =>
        AssertNoFailures(StyleFiles().SelectMany(f => CheckRawValues(f, Read(f))));

    [global::Xunit.Fact]
    public void Rule4_css_lives_only_in_the_styles_tree() =>
        AssertNoFailures(CheckCssLocation(Files("src", ".css", ".scss", ".less")));

    [global::Xunit.Fact]
    public void Rule5_the_trees_mirror_each_other()
    {
        var failures = CheckMirror(
            Folders("src/Tokama/Features"),
            Folders("src/Tokama/Styles/Features"),
            Folders("src/Tokama/Shared/Web/Components"),
            Folders("src/Tokama/Styles/Shared/Components"),
            StyleFiles());
        AssertNoFailures(failures);
    }

    [global::Xunit.Fact]
    public void Rule6_selectors_are_namespaced() =>
        AssertNoFailures(
            StyleFiles().SelectMany(f => CheckSelectors(f, Read(f)))
                .Concat(CheckNameClashes(Folders("src/Tokama/Features"), Folders("src/Tokama/Styles/Shared/Components"))));

    [global::Xunit.Fact]
    public void Rule7_themes_are_complete_and_every_variable_is_defined()
    {
        var files = StyleFiles().ToDictionary(f => f, Read);
        AssertNoFailures(CheckThemes(files).Concat(files.SelectMany(f => CheckVariables(f.Key, f.Value, DefinedVariables(files)))));
    }

    [global::Xunit.Fact]
    public void Rule8_views_use_classes_that_exist_in_scope()
    {
        var defined = DefinedClasses(StyleFiles().ToDictionary(f => f, Read));
        AssertNoFailures(Files("src", ".cshtml").SelectMany(f => CheckViewClasses(f, Read(f), defined)));
    }

    // ---- Tables that prove the checks bite --------------------------------------------------------------------

    [global::Xunit.Theory]
    [global::Xunit.InlineData(1, "view", "src/Tokama/Features/X/Index.cshtml", "<p style=\"color:red\">x</p>")]
    [global::Xunit.InlineData(1, "view", "src/Tokama/Features/X/Index.cshtml", "<style>a { }</style>")]
    [global::Xunit.InlineData(1, "view", "src/Tokama/Features/X/Index.cshtml", "<script>alert(1)</script>")]
    [global::Xunit.InlineData(1, "view", "src/Tokama/Features/X/Index.cshtml", "<button onclick=\"go()\">x</button>")]
    [global::Xunit.InlineData(1, "view", "src/Tokama/Features/X/Index.cshtml", "<span>#1F5BFF</span>")]
    [global::Xunit.InlineData(1, "view", "src/Tokama/Features/X/Index.cshtml", "<link rel=\"stylesheet\" href=\"/x.css\">")]
    [global::Xunit.InlineData(2, "code", "src/Tokama/Features/X/Thing.cs", "var x = \"style\";")]
    [global::Xunit.InlineData(2, "script", "src/Tokama/wwwroot/x.js", "el.style.color = x;")]
    [global::Xunit.InlineData(3, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", ".card { color: #fff; }")]
    [global::Xunit.InlineData(3, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", ".card { color: red; }")]
    [global::Xunit.InlineData(3, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", ".card { background: rgba(0, 0, 0, 0.5); }")]
    [global::Xunit.InlineData(3, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", ".card { padding: 12px; }")]
    [global::Xunit.InlineData(3, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", ".card { gap: var(--space-3) 4px; }")]
    [global::Xunit.InlineData(3, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", ".card { font-size: 13px; }")]
    [global::Xunit.InlineData(3, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", ".card { font: 13px sans-serif; }")]
    [global::Xunit.InlineData(3, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", ".card { border-radius: 4px; }")]
    [global::Xunit.InlineData(3, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", "@media (max-width: 720px) { .card { padding: 12px; } }")]
    [global::Xunit.InlineData(6, "css", "src/Tokama/Styles/Shared/Components/Nav/nav.css", ".nav__link .icon { display: none; }")]
    [global::Xunit.InlineData(6, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", ".other { color: var(--color-text); }")]
    [global::Xunit.InlineData(6, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", "h1 { margin: 0; }")]
    [global::Xunit.InlineData(6, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", ".card { color: var(--color-text) !important; }")]
    [global::Xunit.InlineData(6, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", "#main { margin: 0; }")]
    [global::Xunit.InlineData(6, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", "@import \"x.css\";")]
    [global::Xunit.InlineData(6, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", ".card[data-theme=\"x\"] { margin: 0; }")]
    [global::Xunit.InlineData(6, "css", "src/Tokama/Styles/Shared/Base/fonts.css", "@font-face { src: url(\"https://x.test/f.woff2\"); }")]
    [global::Xunit.InlineData(6, "css", "src/Tokama/Styles/Shared/Base/utilities.css", ".muted { color: var(--color-text-muted); }")]
    [global::Xunit.InlineData(7, "var", "src/Tokama/Styles/Shared/Components/Card/card.css", ".card { color: var(--color-nope); }")]
    [global::Xunit.InlineData(3, "css", "src/Tokama/Styles/Shared/Components/Card/card.css", ".card { color: Red; }")]
    [global::Xunit.InlineData(8, "viewclass", "src/Tokama/Features/X/Index.cshtml", "<p class=\"nope\">x</p>")]
    [global::Xunit.InlineData(8, "viewclass", "src/Tokama/Features/X/Index.cshtml", "<p class='nope'>x</p>")]
    [global::Xunit.InlineData(8, "viewclass", "src/Tokama/Features/X/Index.cshtml", "<p class=\"button @(x ? \"a\" : \"\") nope\">x</p>")]
    [global::Xunit.InlineData(8, "viewclass", "src/Tokama/Features/X/Index.cshtml", "<p class=\"y-only\">x</p>")]
    [global::Xunit.InlineData(8, "viewclass", "src/Tokama/Shared/Web/_Layout.cshtml", "<p class=\"x-only\">x</p>")]
    public void Rule_flags_known_violations(int rule, string kind, string path, string text)
    {
        var failures = Run(kind, path, text).ToList();

        global::Xunit.Assert.NotEmpty(failures);
        global::Xunit.Assert.All(failures,
            f => global::Xunit.Assert.Contains($"rule {rule}", f, StringComparison.Ordinal));
        global::Xunit.Assert.All(failures,
            f => global::Xunit.Assert.StartsWith($"{path}:", f, StringComparison.Ordinal));
    }

    [global::Xunit.Fact]
    public void Rule_allows_known_good_values()
    {
        const string card = "src/Tokama/Styles/Shared/Components/Card/card.css";
        const string button = "src/Tokama/Styles/Shared/Components/Button/button.css";
        const string quote = "src/Tokama/Styles/Shared/Components/Quote/quote.css";
        const string view = "src/Tokama/Features/X/Index.cshtml";

        var failures = new List<string>();
        failures.AddRange(Run("view", view, "<p>&#8230;</p><a href=\"#add\">x</a><div data-onboarding=\"1\"></div>"));
        failures.AddRange(Run("view", view, "@{ var onX = 1; }<script src=\"/a.js\"></script>"));
        failures.AddRange(Run("view", _layout, "<link rel=\"stylesheet\" href=\"@Styles.Href\">"));
        failures.AddRange(Run("css", button, ".button:hover:where(:not(:disabled, [aria-disabled=\"true\"])) { background: var(--color-hover); }"));
        failures.AddRange(Run("css", button, ".button { font: inherit; gap: var(--space-3) var(--space-7); margin: 0 auto; white-space: nowrap; }"));
        failures.AddRange(Run("css", button, ".button { transition: background-color var(--duration-fast), color var(--duration-fast); }"));
        failures.AddRange(Run("css", button, ".button { margin-top: calc(var(--space-6) * -1); border-radius: 0; background: transparent; }"));
        failures.AddRange(Run("css", quote, ".quote { border-left: 2px solid var(--color-verified); }"));
        failures.AddRange(Run("css", "src/Tokama/Styles/Shared/Components/Toggle/toggle.css", ".toggle:has(:checked) { border-color: var(--color-accent); }"));
        failures.AddRange(Run("css", "src/Tokama/Styles/Shared/Components/Nav/nav.css", "@media (max-width: 720px) { .nav { position: fixed; padding: 0 var(--space-3); } }"));
        failures.AddRange(Run("css", "src/Tokama/Styles/Shared/Components/Shell/shell.css", ".shell--tabbar .shell__main { padding-bottom: var(--space-tabbar); }"));
        failures.AddRange(Run("css", "src/Tokama/Styles/Shared/Components/Field/field.css", ".field__control:is(select) { padding-right: var(--space-8); }"));
        failures.AddRange(Run("css", card, ".card { background: color-mix(in srgb, var(--color-text) 6%, transparent); }"));
        failures.AddRange(Run("css", card, ".card--float { box-shadow: var(--shadow-card); }\n@keyframes spin { to { margin: 3px; } }"));
        failures.AddRange(Run("css", "src/Tokama/Styles/Shared/Base/fonts.css", _fontFaces));
        failures.AddRange(Run("css", "src/Tokama/Styles/Shared/Base/elements.css", "[hidden] { display: none !important; }"));
        failures.AddRange(Run("var", card, ".card { color: var(--color-text); }"));
        failures.AddRange(Run("viewclass", view, "<p class=\"button x-only @(flag) @cls\">x</p>"));
        failures.AddRange(Run("viewclass", view, "<p class=\"button @(x ? \"a\" : \"\")\">x</p><p class='card'>y</p>"));

        global::Xunit.Assert.Empty(failures);
    }

    [global::Xunit.Fact]
    public void Rule4_flags_css_outside_the_styles_tree()
    {
        var failures = CheckCssLocation(
            ["src/Tokama/Styles/Shared/Base/reset.css", "src/Tokama/wwwroot/shared/site.css", "src/Tokama/Features/Home/Index.cshtml.css"]).ToList();

        global::Xunit.Assert.Equal(2, failures.Count);
        global::Xunit.Assert.All(failures, f => global::Xunit.Assert.Contains("rule 4", f, StringComparison.Ordinal));
    }

    [global::Xunit.Fact]
    public void Rule5_flags_a_folder_without_its_twin()
    {
        var failures = CheckMirror(
            codeFeatures: ["Home"],
            styleFeatures: ["Home", "Ghost"],
            codeComponents: ["Nav", "Orphan"],
            styleComponents: ["Nav"],
            stylePaths:
            [
                "src/Tokama/Styles/Shared/Components/Nav/nav.css",
                "src/Tokama/Styles/Shared/Tokens/Themes/Deep/x.css",
                "src/Tokama/Styles/Features/Home/home.css",
                "src/Tokama/Styles/stray.css",
            ]).ToList();

        global::Xunit.Assert.Equal(4, failures.Count);
        global::Xunit.Assert.Contains(failures, f => f.Contains("Ghost", StringComparison.Ordinal));
        global::Xunit.Assert.Contains(failures, f => f.Contains("Orphan", StringComparison.Ordinal));
        global::Xunit.Assert.Contains(failures, f => f.Contains("Deep", StringComparison.Ordinal));
        global::Xunit.Assert.Contains(failures, f => f.Contains("stray.css", StringComparison.Ordinal));
    }

    [global::Xunit.Fact]
    public void Rule6_flags_a_component_that_shares_a_name_with_a_feature()
    {
        var failures = CheckNameClashes(["Notice", "Digest"], ["Notice", "Card"]).ToList();

        var failure = global::Xunit.Assert.Single(failures);
        global::Xunit.Assert.Contains("rule 6", failure, StringComparison.Ordinal);
        global::Xunit.Assert.Contains("notice", failure, StringComparison.Ordinal);
    }

    [global::Xunit.Fact]
    public void Rule7_flags_a_theme_that_misses_a_property_or_has_the_wrong_selector()
    {
        const string dark = ":root, :root[data-theme=\"dark\"] { color-scheme: dark; --color-bg: #000; --color-text: #fff; }";
        var files = new Dictionary<string, string>
        {
            [_styles + "Shared/Tokens/Themes/dark.css"] = dark,
            [_styles + "Shared/Tokens/Themes/light.css"] = ":root[data-theme=\"light\"] { color-scheme: light; --color-bg: #fff; }",
            [_styles + "Shared/Tokens/Themes/pale.css"] = ":root[data-theme=\"pale\"] { --color-bg: #fff; --color-text: #000; }",
            [_styles + "Shared/Tokens/Themes/sepia.css"] = ":root[data-theme=\"warm\"] { color-scheme: light; --color-bg: #fff; --color-text: #000; }",
            [_styles + "Shared/Tokens/Themes/two.css"] = ":root[data-theme=\"two\"] { --color-bg: #fff; --color-text: #000; } .x { --color-bg: #fff; }",
        };

        var failures = CheckThemes(files).ToList();

        global::Xunit.Assert.Contains(failures, f => f.Contains("light.css", StringComparison.Ordinal) && f.Contains("--color-text", StringComparison.Ordinal));
        global::Xunit.Assert.Contains(failures, f => f.Contains("pale.css", StringComparison.Ordinal) && f.Contains("color-scheme", StringComparison.Ordinal));
        global::Xunit.Assert.Contains(failures, f => f.Contains("sepia.css", StringComparison.Ordinal) && f.Contains("selector", StringComparison.Ordinal));
        global::Xunit.Assert.Contains(failures, f => f.Contains("two.css", StringComparison.Ordinal) && f.Contains("one rule", StringComparison.Ordinal));
        global::Xunit.Assert.DoesNotContain(failures, f => f.Contains("dark.css", StringComparison.Ordinal));
    }

    // ---- Rule 1 and 2: views, code, scripts --------------------------------------------------------------------

    private static IEnumerable<string> CheckViews(string path, string text)
    {
        foreach (Match m in InlineStyleAttributeRegex().Matches(text))
        {
            yield return Failure(path, text, m.Index, 1, "inline style attribute");
        }

        foreach (Match m in StyleElementRegex().Matches(text))
        {
            yield return Failure(path, text, m.Index, 1, "<style> element");
        }

        foreach (Match m in InlineScriptRegex().Matches(text))
        {
            yield return Failure(path, text, m.Index, 1, "inline script");
        }

        foreach (Match m in EventAttributeRegex().Matches(text))
        {
            yield return Failure(path, text, m.Index, 1, "on<event> attribute");
        }

        var withoutFragments = FragmentLinkRegex().Replace(text, m => new string(' ', m.Length));
        foreach (Match m in HexColourRegex().Matches(withoutFragments))
        {
            yield return Failure(path, text, m.Index, 1, $"hex colour '{m.Value}'");
        }

        foreach (Match m in ColourFunctionRegex().Matches(text))
        {
            yield return Failure(path, text, m.Index, 1, $"colour function '{m.Value}'");
        }

        if (path != _layout)
        {
            foreach (Match m in StylesheetLinkRegex().Matches(text))
            {
                yield return Failure(path, text, m.Index, 1, "stylesheet link outside Shared/Web/_Layout.cshtml");
            }
        }
    }

    private static IEnumerable<string> CheckCode(string path, string text)
    {
        if (_inlineStyleAllowList.Any(prefix => path.StartsWith(prefix, StringComparison.Ordinal)))
        {
            yield break;
        }

        foreach (Match m in CodeStyleRegex().Matches(text))
        {
            yield return Failure(path, text, m.Index, 2, $"code mentions {m.Value}");
        }
    }

    private static IEnumerable<string> CheckScript(string path, string text)
    {
        foreach (Match m in ScriptStyleRegex().Matches(text))
        {
            yield return Failure(path, text, m.Index, 2, ".style. in a script");
        }

        foreach (Match m in HexColourRegex().Matches(text))
        {
            yield return Failure(path, text, m.Index, 2, $"hex colour '{m.Value}' in a script");
        }
    }

    // ---- Rule 3: raw values ------------------------------------------------------------------------------------

    private static IEnumerable<string> CheckRawValues(string path, string text)
    {
        if (path.StartsWith(_styles + "Shared/Tokens/", StringComparison.Ordinal))
        {
            yield break;
        }

        foreach (var rule in Css.Parse(text).Where(r => !r.InKeyframes))
        {
            foreach (var d in rule.Declarations)
            {
                var value = BlankStrings(d.Value);

                foreach (Match m in HexColourRegex().Matches(value))
                {
                    yield return Failure(path, text, d.Index, 3, $"hex colour '{m.Value}'");
                }

                foreach (Match m in ColourFunctionRegex().Matches(value))
                {
                    yield return Failure(path, text, d.Index, 3, $"colour function '{m.Value}'");
                }

                foreach (Match m in NamedColourRegex().Matches(VarRegex().Replace(value, " ")))
                {
                    yield return Failure(path, text, d.Index, 3, $"named colour '{m.Value}'");
                }

                if (SpacingPropertyRegex().IsMatch(d.Property))
                {
                    var rest = VarRegex().Replace(value, m => m.Value.StartsWith("var(--space-", StringComparison.Ordinal) ? " " : m.Value);
                    rest = rest.Replace("calc", " ", StringComparison.Ordinal).Replace("auto", " ", StringComparison.Ordinal);
                    if (!SpacingLeftoverRegex().IsMatch(rest))
                    {
                        yield return Failure(path, text, d.Index, 3, $"{d.Property}: {d.Value} holds a raw value; use var(--space-*), 0 or auto");
                    }
                }

                if (rule.InFontFace)
                {
                    continue;   // @font-face descriptors are literal by nature
                }

                if (d.Property is "font-size" or "font-family" or "font-weight" or "line-height" or "letter-spacing"
                    && !TokenOrInheritRegex().IsMatch(value))
                {
                    yield return Failure(path, text, d.Index, 3, $"{d.Property}: {d.Value} must be var(--*) or inherit");
                }

                if (d.Property == "font" && value.Trim() != "inherit")
                {
                    yield return Failure(path, text, d.Index, 3, "font shorthand; only 'font: inherit' is allowed");
                }

                if (RadiusPropertyRegex().IsMatch(d.Property) && !RadiusValueRegex().IsMatch(value))
                {
                    yield return Failure(path, text, d.Index, 3, $"{d.Property}: {d.Value} must be var(--*) or 0");
                }
            }
        }
    }

    // ---- Rule 4 and 5: where files live ------------------------------------------------------------------------

    private static IEnumerable<string> CheckCssLocation(IEnumerable<string> paths) =>
        paths.Where(p => !p.StartsWith(_styles, StringComparison.Ordinal))
            .Select(p => $"{p}:1: rule 4: CSS belongs in {_styles}, mirrored on the code");

    private static IEnumerable<string> CheckMirror(
        IEnumerable<string> codeFeatures,
        IEnumerable<string> styleFeatures,
        IEnumerable<string> codeComponents,
        IEnumerable<string> styleComponents,
        IEnumerable<string> stylePaths)
    {
        var paths = stylePaths.ToList();
        var features = codeFeatures.ToHashSet(StringComparer.Ordinal);
        foreach (var name in styleFeatures)
        {
            if (!features.Contains(name))
            {
                yield return $"{_styles}Features/{name}:1: rule 5: no folder src/Tokama/Features/{name}";
            }
            else if (!paths.Any(p => p.StartsWith($"{_styles}Features/{name}/", StringComparison.Ordinal)))
            {
                yield return $"{_styles}Features/{name}:1: rule 5: folder holds no .css file";
            }
        }

        var styled = styleComponents.ToHashSet(StringComparer.Ordinal);
        foreach (var name in codeComponents.Where(name => !styled.Contains(name)))
        {
            yield return $"src/Tokama/Shared/Web/Components/{name}:1: rule 5: no folder {_styles}Shared/Components/{name}";
        }

        foreach (var name in styled.Where(name => !paths.Any(p => p.StartsWith($"{_styles}Shared/Components/{name}/", StringComparison.Ordinal))))
        {
            yield return $"{_styles}Shared/Components/{name}:1: rule 5: folder holds no .css file";
        }

        foreach (var path in paths.Where(p => !AllowedStylePathRegex().IsMatch(p)))
        {
            yield return $"{path}:1: rule 5: a style file belongs in Shared/Tokens, Shared/Tokens/Themes, Shared/Base, Shared/Components/<Name> or Features/<Name>";
        }
    }

    // ---- Rule 6: selectors -------------------------------------------------------------------------------------

    private static IEnumerable<string> CheckSelectors(string path, string text)
    {
        var relative = path[_styles.Length..];
        var parts = relative.Split('/');
        string? block = parts is ["Features", var feature, _] ? Kebab(feature)
            : parts is ["Shared", "Components", var component, _] ? Kebab(component)
            : null;
        var inBase = relative.StartsWith("Shared/Base/", StringComparison.Ordinal);
        var inTokens = relative.StartsWith("Shared/Tokens/", StringComparison.Ordinal);

        foreach (Match m in ImportRegex().Matches(text))
        {
            yield return Failure(path, text, m.Index, 6, "@import");
        }

        if (!inBase)
        {
            foreach (Match m in ImportantRegex().Matches(BlankStrings(text)))
            {
                yield return Failure(path, text, m.Index, 6, "!important outside Shared/Base");
            }
        }

        if (!inTokens)
        {
            foreach (Match m in ThemeMechanismRegex().Matches(BlankStrings(Css.StripComments(text))))
            {
                yield return Failure(path, text, m.Index, 6, $"'{m.Value}' outside Shared/Tokens");
            }
        }

        foreach (Match m in UrlRegex().Matches(Css.StripComments(text)))
        {
            yield return Failure(path, text, m.Index, 6, "url() must start with /_content/Tokama/");
        }

        foreach (var rule in Css.Parse(text).Where(r => r.At is null && !r.InKeyframes))
        {
            var selector = BlankStrings(rule.Prelude);
            if (selector.Contains('#', StringComparison.Ordinal))
            {
                yield return Failure(path, text, rule.PreludeIndex, 6, $"id selector in '{rule.Prelude}'");
            }

            if (block is not null)
            {
                foreach (var one in SplitSelectorList(selector).Where(s => !s.StartsWith('.')))
                {
                    yield return Failure(path, text, rule.PreludeIndex, 6, $"selector '{one}' must start with a class");
                }
            }

            foreach (var name in ClassesOf(selector))
            {
                if (block is not null && !IsInBlock(name, block))
                {
                    yield return Failure(path, text, rule.PreludeIndex, 6, $"class '.{name}' must be '{block}' or start with '{block}-', '{block}__' or '{block}--'");
                }

                if (relative == "Shared/Base/utilities.css" && !name.StartsWith("u-", StringComparison.Ordinal))
                {
                    yield return Failure(path, text, rule.PreludeIndex, 6, $"utility class '.{name}' must start with 'u-'");
                }
            }
        }
    }

    private static IEnumerable<string> CheckNameClashes(IEnumerable<string> features, IEnumerable<string> components)
    {
        var featureNames = features.ToDictionary(Kebab, StringComparer.Ordinal);
        foreach (var component in components.Where(c => featureNames.ContainsKey(Kebab(c))))
        {
            yield return $"{_styles}Shared/Components/{component}:1: rule 6: '{Kebab(component)}' is also the name of feature {featureNames[Kebab(component)]}";
        }
    }

    private static bool IsInBlock(string name, string block) =>
        name == block
        || name.StartsWith(block + "-", StringComparison.Ordinal)
        || name.StartsWith(block + "__", StringComparison.Ordinal)
        || name.StartsWith(block + "--", StringComparison.Ordinal);

    // ---- Rule 7: themes and variables --------------------------------------------------------------------------

    private static IEnumerable<string> CheckThemes(Dictionary<string, string> files)
    {
        const string themes = _styles + "Shared/Tokens/Themes/";
        var darkPath = themes + "dark.css";
        var dark = files.TryGetValue(darkPath, out var darkText)
            ? Css.Parse(darkText).Where(r => r.At is null).SelectMany(r => r.Declarations).Where(d => d.Property.StartsWith("--", StringComparison.Ordinal) || d.Property == "color-scheme").Select(d => d.Property).ToHashSet(StringComparer.Ordinal)
            : [];

        foreach (var (path, text) in files.Where(f => f.Key.StartsWith(themes, StringComparison.Ordinal)).OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(path);
            var rules = Css.Parse(text);
            if (rules.Count != 1)
            {
                yield return $"{path}:1: rule 7: a theme file has exactly one rule, but has {rules.Count}";
                continue;
            }

            if (!rules[0].Prelude.Contains($":root[data-theme=\"{name}\"]", StringComparison.Ordinal))
            {
                yield return $"{path}:1: rule 7: the selector must contain :root[data-theme=\"{name}\"]";
            }

            var defined = rules[0].Declarations.Select(d => d.Property).ToHashSet(StringComparer.Ordinal);
            foreach (var missing in dark.Where(p => !defined.Contains(p)).Order(StringComparer.Ordinal))
            {
                yield return $"{path}:1: rule 7: theme '{name}' does not define {missing}";
            }

            foreach (var extra in defined.Where(p => (p.StartsWith("--", StringComparison.Ordinal) || p == "color-scheme") && !dark.Contains(p)).Order(StringComparer.Ordinal))
            {
                yield return $"{path}:1: rule 7: theme '{name}' defines {extra}, which dark.css does not";
            }
        }
    }

    private static HashSet<string> DefinedVariables(Dictionary<string, string> files) =>
        files.Where(f => f.Key.EndsWith("/Tokens/tokens.css", StringComparison.Ordinal) || f.Key.EndsWith("/Themes/dark.css", StringComparison.Ordinal))
            .SelectMany(f => Css.Parse(f.Value))
            .SelectMany(r => r.Declarations)
            .Where(d => d.Property.StartsWith("--", StringComparison.Ordinal))
            .Select(d => d.Property)
            .ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<string> CheckVariables(string path, string text, HashSet<string> defined)
    {
        foreach (Match m in VarNameRegex().Matches(Css.StripComments(text)))
        {
            if (!defined.Contains(m.Groups[1].Value))
            {
                yield return Failure(path, text, m.Index, 7, $"{m.Groups[1].Value} is not defined in tokens.css or dark.css");
            }
        }
    }

    // ---- Rule 8: classes in views ------------------------------------------------------------------------------

    /// <summary>Classes defined in <c>Styles/Shared</c> (key <c>""</c>) and in each <c>Styles/Features/&lt;Name&gt;</c>.</summary>
    private static Dictionary<string, HashSet<string>> DefinedClasses(Dictionary<string, string> styleFiles)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal) { [""] = [] };
        foreach (var (path, text) in styleFiles)
        {
            var relative = path[_styles.Length..];
            var scope = relative.StartsWith("Features/", StringComparison.Ordinal) ? relative.Split('/')[1] : "";
            if (!result.TryGetValue(scope, out var names))
            {
                result[scope] = names = [];
            }

            foreach (var rule in Css.Parse(text).Where(r => r.At is null && !r.InKeyframes))
            {
                names.UnionWith(ClassesOf(BlankStrings(rule.Prelude)));
            }
        }

        return result;
    }

    private static IEnumerable<string> CheckViewClasses(string path, string text, Dictionary<string, HashSet<string>> defined)
    {
        const string features = "src/Tokama/Features/";
        var scope = path.StartsWith(features, StringComparison.Ordinal) ? path[features.Length..].Split('/')[0]
            : path.StartsWith("src/Tokama/Shared/", StringComparison.Ordinal) ? ""
            : null;
        if (scope is null)
        {
            yield break;
        }

        var allowed = new HashSet<string>(defined[""], StringComparer.Ordinal);
        if (scope.Length > 0 && defined.TryGetValue(scope, out var own))
        {
            allowed.UnionWith(own);
        }

        foreach (Match attribute in ClassAttributeRegex().Matches(text))
        {
            var value = RazorParenRegex().Replace(attribute.Groups[1].Success ? attribute.Groups[1].Value : attribute.Groups[2].Value, " ");
            value = RazorNameRegex().Replace(value, " ");
            foreach (var name in value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(n => !allowed.Contains(n)))
            {
                var where = scope.Length > 0 ? $"Styles/Shared or Styles/Features/{scope}" : "Styles/Shared";
                yield return Failure(path, text, attribute.Index, 8, $"class '{name}' is not defined in {where}");
            }
        }
    }

    // ---- The table's dispatcher --------------------------------------------------------------------------------

    private static IEnumerable<string> Run(string kind, string path, string text) => kind switch
    {
        "view" => CheckViews(path, text),
        "code" => CheckCode(path, text),
        "script" => CheckScript(path, text),
        "css" => CheckRawValues(path, text).Concat(CheckSelectors(path, text)),
        "var" => CheckVariables(path, text, ["--color-text"]),
        "viewclass" => CheckViewClasses(path, text, new Dictionary<string, HashSet<string>>
        {
            [""] = ["button", "card"],
            ["X"] = ["x-only"],
            ["Y"] = ["y-only"],
        }),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private const string _fontFaces = """
        @font-face {
          font-family: "Inter";
          font-style: normal;
          font-weight: 400 600;
          font-display: swap;
          src: url("/_content/Tokama/shared/fonts/inter-variable-4.1.woff2") format("woff2");
        }
        @font-face {
          font-family: "JetBrains Mono";
          font-weight: 400;
          src: url("/_content/Tokama/shared/fonts/jetbrains-mono-regular-2.304.woff2") format("woff2");
        }
        """;

    // ---- Parsing and file helpers ------------------------------------------------------------------------------

    private static string Failure(string path, string text, int index, int rule, string what)
    {
        var line = 1 + text.AsSpan(0, Math.Min(index, text.Length)).Count('\n');
        return $"{path}:{line}: rule {rule}: {what}";
    }

    private static void AssertNoFailures(IEnumerable<string> failures)
    {
        var all = failures.ToList();
        global::Xunit.Assert.True(all.Count == 0, string.Join('\n', all));
    }

    private static string Read(string relativePath) => File.ReadAllText(System.IO.Path.Combine(_root.Value, relativePath));

    private static string Kebab(string name) => KebabRegex().Replace(name, "-").ToLowerInvariant();

    private static IEnumerable<string> ClassesOf(string selector) =>
        ClassRegex().Matches(selector).Select(m => m.Groups[1].Value);

    private static List<string> SplitSelectorList(string selector)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < selector.Length; i++)
        {
            switch (selector[i])
            {
                case '(' or '[':
                    depth++;
                    break;
                case ')' or ']':
                    depth--;
                    break;
                case ',' when depth == 0:
                    parts.Add(selector[start..i].Trim());
                    start = i + 1;
                    break;
            }
        }

        parts.Add(selector[start..].Trim());
        return parts;
    }

    private static string BlankStrings(string text) =>
        StringLiteralRegex().Replace(text, m => string.Concat(m.Value[0], new string(' ', m.Length - 2), m.Value[^1]));

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(System.IO.Path.Combine(dir.FullName, "Tokama.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Tokama.sln not found above " + AppContext.BaseDirectory);
    }

    /// <summary>Repo-relative paths (with <c>/</c>) of the files under <paramref name="folder"/> with one of the extensions.</summary>
    private static List<string> Files(string folder, params string[] extensions)
    {
        var start = System.IO.Path.Combine(_root.Value, folder);
        var result = new List<string>();
        Walk(new DirectoryInfo(start));
        return [.. result.Order(StringComparer.Ordinal)];

        void Walk(DirectoryInfo dir)
        {
            foreach (var file in dir.EnumerateFiles().Where(f => extensions.Any(e => f.Name.EndsWith(e, StringComparison.OrdinalIgnoreCase))))
            {
                result.Add(System.IO.Path.GetRelativePath(_root.Value, file.FullName).Replace('\\', '/'));
            }

            foreach (var sub in dir.EnumerateDirectories().Where(d => !_skippedFolders.Contains(d.Name)))
            {
                Walk(sub);
            }
        }
    }

    private static List<string> StyleFiles() => Files("src/Tokama/Styles", ".css");

    private static List<string> Folders(string folder)
    {
        var path = System.IO.Path.Combine(_root.Value, folder);
        return Directory.Exists(path)
            ? [.. Directory.EnumerateDirectories(path).Select(d => System.IO.Path.GetFileName(d)).Where(n => !_skippedFolders.Contains(n)).Order(StringComparer.Ordinal)]
            : [];
    }

    /// <summary>A CSS file as rules and the declarations directly inside each one.</summary>
    private sealed class Css
    {
        private Css(string prelude, int preludeIndex, Css? parent)
        {
            Prelude = prelude;
            PreludeIndex = preludeIndex;
            Parent = parent;
            At = prelude.StartsWith('@') ? AtNameRegex().Match(prelude).Groups[1].Value : null;
        }

        public string Prelude { get; }

        public int PreludeIndex { get; }

        public string? At { get; }

        public Css? Parent { get; }

        public List<Declaration> Declarations { get; } = [];

        public bool InFontFace => At == "font-face";

        public bool InKeyframes => At == "keyframes" || Parent?.InKeyframes == true;

        public sealed record Declaration(string Property, string Value, int Index);

        public static string StripComments(string css) =>
            CommentRegex().Replace(css, m => string.Concat(m.Value.Select(c => c == '\n' ? '\n' : ' ')));

        /// <summary>
        /// Walks the text once. The prelude of a block is the text after the last <c>{</c>, <c>}</c> or <c>;</c>; the
        /// declarations of a rule are the <c>;</c>-ended segments directly inside it. Quoted strings are skipped.
        /// </summary>
        public static List<Css> Parse(string text)
        {
            var css = StripComments(text);
            var rules = new List<Css>();
            var stack = new Stack<Css>();
            var segment = 0;
            for (var i = 0; i < css.Length; i++)
            {
                switch (css[i])
                {
                    case '"' or '\'':
                        i = SkipString(css, i);
                        break;
                    case '{':
                        var raw = css[segment..i];
                        var rule = new Css(raw.Trim(), segment + raw.Length - raw.TrimStart().Length, stack.Count > 0 ? stack.Peek() : null);
                        rules.Add(rule);
                        stack.Push(rule);
                        segment = i + 1;
                        break;
                    case '}' or ';':
                        if (stack.Count > 0)
                        {
                            AddDeclaration(stack.Peek(), css, segment, i);
                        }

                        if (css[i] == '}' && stack.Count > 0)
                        {
                            stack.Pop();
                        }

                        segment = i + 1;
                        break;
                }
            }

            return rules;
        }

        private static void AddDeclaration(Css rule, string css, int start, int end)
        {
            var body = css[start..end];
            var colon = body.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0)
            {
                return;
            }

            var property = body[..colon].Trim().ToLowerInvariant();
            if (PropertyNameRegex().IsMatch(property))
            {
                rule.Declarations.Add(new Declaration(property, body[(colon + 1)..].Trim(), start + body.Length - body.TrimStart().Length));
            }
        }

        private static int SkipString(string css, int open)
        {
            var i = open + 1;
            while (i < css.Length && css[i] != css[open])
            {
                i += css[i] == '\\' ? 2 : 1;
            }

            return i;
        }
    }

    // ---- Patterns ----------------------------------------------------------------------------------------------

    [GeneratedRegex(@"(?<![\w-])style\s*=")]
    private static partial Regex InlineStyleAttributeRegex();

    [GeneratedRegex(@"<style\b")]
    private static partial Regex StyleElementRegex();

    [GeneratedRegex(@"<script\b(?![^>]*\bsrc\s*=)")]
    private static partial Regex InlineScriptRegex();

    [GeneratedRegex(@"<[a-zA-Z][^<>]*?(?<![\w-])on[a-z]+\s*=")]
    private static partial Regex EventAttributeRegex();

    [GeneratedRegex("href=\"#[^\"]*\"")]
    private static partial Regex FragmentLinkRegex();

    [GeneratedRegex(@"(?<![&\w])#(?:[0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})\b")]
    private static partial Regex HexColourRegex();

    [GeneratedRegex(@"\b(rgba?|hsla?|hwb|lab|lch|oklab|oklch)\(")]
    private static partial Regex ColourFunctionRegex();

    [GeneratedRegex("<link\\b[^>]*rel\\s*=\\s*\"stylesheet\"")]
    private static partial Regex StylesheetLinkRegex();

    [GeneratedRegex("\"style\"|style=")]
    private static partial Regex CodeStyleRegex();

    [GeneratedRegex(@"\.style\.")]
    private static partial Regex ScriptStyleRegex();

    [GeneratedRegex(@"\b(white|black|red|green|blue|yellow|orange|purple|gray|grey|silver|navy|teal)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NamedColourRegex();

    [GeneratedRegex(@"var\(\s*--[a-z0-9-]+[^)]*\)")]
    private static partial Regex VarRegex();

    [GeneratedRegex("^(margin|padding)(-[a-z]+)*$|^(row-|column-)?gap$")]
    private static partial Regex SpacingPropertyRegex();

    [GeneratedRegex(@"^[\s0-9.()+\-*/]*$")]
    private static partial Regex SpacingLeftoverRegex();

    [GeneratedRegex(@"^\s*(var\(--[a-z0-9-]+\)|inherit)\s*$")]
    private static partial Regex TokenOrInheritRegex();

    [GeneratedRegex(@"^border(-[a-z]+)*-radius$")]
    private static partial Regex RadiusPropertyRegex();

    [GeneratedRegex(@"^\s*((var\(--[a-z0-9-]+\)|0)\s*)+$")]
    private static partial Regex RadiusValueRegex();

    [GeneratedRegex(@"^src/Tokama/Styles/(Shared/(Tokens/Themes/[^/]+|Tokens/[^/]+|Base/[^/]+|Components/[A-Z][A-Za-z]*/[^/]+)|Features/[A-Z][A-Za-z]*/[^/]+)\.css$")]
    private static partial Regex AllowedStylePathRegex();

    [GeneratedRegex("@import")]
    private static partial Regex ImportRegex();

    [GeneratedRegex("!\\s*important")]
    private static partial Regex ImportantRegex();

    [GeneratedRegex("data-theme|prefers-color-scheme")]
    private static partial Regex ThemeMechanismRegex();

    [GeneratedRegex("url\\(\\s*(?![\"']?/_content/Tokama/)")]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"var\(\s*(--[a-z0-9-]+)")]
    private static partial Regex VarNameRegex();

    [GeneratedRegex(@"\.(-?[a-z][a-z0-9-]*(?:__[a-z0-9-]+)?(?:--[a-z0-9-]+)?)")]
    private static partial Regex ClassRegex();

    [GeneratedRegex("\\bclass\\s*=\\s*(?:\"((?:@\\((?:[^()]|\\([^()]*\\))*\\)|[^\"])*)\"|'((?:@\\((?:[^()]|\\([^()]*\\))*\\)|[^'])*)')")]
    private static partial Regex ClassAttributeRegex();

    [GeneratedRegex(@"@\((?:[^()]|\([^()]*\))*\)")]
    private static partial Regex RazorParenRegex();

    [GeneratedRegex(@"@[\w.]+")]
    private static partial Regex RazorNameRegex();

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex KebabRegex();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex CommentRegex();

    [GeneratedRegex("\"(?:\\\\.|[^\"\\\\])*\"|'(?:\\\\.|[^'\\\\])*'")]
    private static partial Regex StringLiteralRegex();

    [GeneratedRegex("^@([a-z-]+)")]
    private static partial Regex AtNameRegex();

    [GeneratedRegex("^-{0,2}[a-z][a-z0-9-]*$")]
    private static partial Regex PropertyNameRegex();
}
