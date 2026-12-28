using System.Text.RegularExpressions;

namespace Tokama.Tests.Architecture;

/// <summary>A declaration outside a style rule is invalid CSS: the browser drops it and says nothing.</summary>
public sealed partial class StyleRulesTests
{
    [global::Xunit.Fact]
    public void Every_declaration_stands_inside_a_style_rule()
    {
        var folder = Path.Combine(_root.Value, "src/Tokama/Styles");
        var loose = new List<string>();

        foreach (var file in Directory.EnumerateFiles(folder, "*.css", SearchOption.AllDirectories))
        {
            var css = Regex.Replace(File.ReadAllText(file), @"/\*.*?\*/|""[^""\n]*""|'[^'\n]*'", "", RegexOptions.Singleline);
            var open = new Stack<bool>(); // true for a style rule, false for an at-rule that only groups rules
            var start = 0;
            for (var i = 0; i < css.Length; i++)
            {
                if (css[i] is not ('{' or '}' or ';'))
                {
                    continue;
                }

                var text = css[start..i].Trim();
                start = i + 1;
                if (css[i] == '{')
                {
                    open.Push(!Regex.IsMatch(text, "^@(media|supports|container|layer|keyframes)"));
                    continue;
                }

                // Before "}" the last declaration needs no ";". Statements such as @import begin with "@".
                if (text.Length > 0 && text[0] != '@' && !(open.TryPeek(out var rule) && rule))
                {
                    loose.Add($"{Path.GetFileName(file)}: {text}");
                }

                if (css[i] == '}')
                {
                    open.Pop();
                }
            }
        }

        global::Xunit.Assert.Empty(loose);
    }
}
