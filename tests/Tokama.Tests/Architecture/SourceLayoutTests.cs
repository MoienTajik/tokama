using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Razor.Hosting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Tokama.Shared.Hosting;

namespace Tokama.Tests.Architecture;

/// <summary>
/// The other architecture tests are keyed on namespaces. These tests tie every namespace to a folder:
/// each compiled type comes from a file under src/, and its namespace is that file's folder.
/// </summary>
public sealed class SourceLayoutTests
{
    private static readonly string _rule = "RS0030";

    private static readonly Assembly[] _assemblies =
    [
        typeof(TokamaHost).Assembly,
        typeof(Tokama.Web.Program).Assembly,
    ];

    private static readonly string[] _analyzerConfigNames = [".editorconfig", ".globalconfig"];
    private static readonly string[] _scannedExtensions = [".cs", ".cshtml", ".csproj"];
    private static readonly string[] _forbiddenExtensions = [".razor", ".props", ".targets", ".rsp"];
    private static readonly string[] _rootBuildFiles = ["Directory.Build.props", "Directory.Packages.props"];

    private static readonly string[] _suppressionAttributes =
    [
        "SuppressMessage",
        "SuppressMessageAttribute",
        "UnconditionalSuppressMessage",
        "UnconditionalSuppressMessageAttribute",
    ];

    private static readonly string _root = ArchitectureTests.FindRepositoryRoot();
    private static readonly string _src = Path.Combine(_root, "src");

    [global::Xunit.Fact]
    public void Every_source_path_gives_one_namespace()
    {
        var projects = _assemblies.Select(a => a.GetName().Name).ToHashSet(StringComparer.Ordinal);
        var failures = new List<string>();
        foreach (var file in SourceFiles())
        {
            var extension = Path.GetExtension(file);
            if (!_scannedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var segments = file.Split('/');
            if (!_scannedExtensions.Contains(extension))
            {
                failures.Add($"src/{file}: the extension must be lower-case");
            }

            if (!projects.Contains(segments[0]))
            {
                failures.Add($"src/{file}: not in the folder of a project that these tests load");
            }

            if (segments.Skip(1).SkipLast(1).Any(s => s.Contains('.')))
            {
                failures.Add($"src/{file}: a folder name below the project folder contains a dot");
            }
        }

        AssertNone(failures);
    }

    [global::Xunit.Fact]
    public void Every_declared_type_is_in_the_namespace_of_its_folder()
    {
        var failures = new List<string>();
        foreach (var (file, ns, name) in DeclaredTypes(failures))
        {
            var expected = FolderNamespace(file);
            if (ns != expected)
            {
                failures.Add($"src/{file}: type {name} is in namespace '{ns}', its folder is '{expected}'");
            }
        }

        AssertNone(failures);
    }

    [global::Xunit.Fact]
    public void Every_compiled_type_is_declared_in_a_source_file()
    {
        var declared = DeclaredTypes([]).Select(d => $"{d.Namespace}.{d.Name}").ToHashSet(StringComparer.Ordinal);
        var razor = RazorItems().Select(i => i.Type).ToHashSet();

        var unknown = _assemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => !t.IsNested && !t.Name.StartsWith('<'))
            .Where(t => !razor.Contains(t) && !declared.Contains(t.FullName!))
            .Select(t => $"{t.Assembly.GetName().Name}: {t.FullName}")
            .ToList();

        AssertNone(unknown);
    }

    [global::Xunit.Fact]
    public void Every_Razor_file_compiles_into_the_namespace_of_its_folder()
    {
        var items = RazorItems().ToList();
        var failures = items
            .Where(i => i.Type.Namespace != FolderNamespace("Tokama" + i.Identifier))
            .Select(i => $"src/Tokama{i.Identifier}: compiled into namespace '{i.Type.Namespace}'")
            .ToList();
        AssertNone(failures);

        var files = SourceFiles().Where(f => HasExtension(f, ".cshtml")).Order(StringComparer.Ordinal);
        global::Xunit.Assert.Equal(files, items.Select(i => "Tokama" + i.Identifier).Order(StringComparer.Ordinal));
    }

    [global::Xunit.Fact]
    public void The_banned_API_rule_is_not_switched_off()
    {
        const string MigrationsSection = "[src/Tokama/Shared/Data/Migrations/*.cs]";
        var failures = new List<string>();

        var section = "";
        var ruleLines = 0;
        foreach (var raw in File.ReadLines(Path.Combine(_root, ".editorconfig")))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                section = line;
            }
            else if (line.StartsWith('#'))
            {
                continue;
            }
            else if (IsRule(line))
            {
                ruleLines++;
                if (line != $"dotnet_diagnostic.{_rule}.severity = error" || section != "[*.cs]")
                {
                    failures.Add($".editorconfig {section}: {line}");
                }
            }
            else if (line.Contains("dotnet_analyzer_diagnostic", StringComparison.OrdinalIgnoreCase) && section != MigrationsSection)
            {
                failures.Add($".editorconfig {section}: {line}");
            }
        }

        if (ruleLines != 1)
        {
            failures.Add($".editorconfig: expected one {_rule} line, found {ruleLines}");
        }

        foreach (var file in SourceFiles())
        {
            var path = Path.Combine(_src, file);
            if (_analyzerConfigNames.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase))
            {
                failures.Add($"src/{file}: only the root .editorconfig configures analyzers");
            }
            else if (_scannedExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase) && IsRule(File.ReadAllText(path)))
            {
                failures.Add($"src/{file}: names {_rule}");
            }

            if (HasExtension(file, ".cs"))
            {
                failures.AddRange(Suppressions(File.ReadAllText(path)).Select(s => $"src/{file}: {s}"));
            }
            else if (HasExtension(file, ".cshtml") && Regex.IsMatch(File.ReadAllText(path), @"#\s*pragma|SuppressMessage"))
            {
                failures.Add($"src/{file}: a Razor file has no #pragma and no SuppressMessage");
            }
        }

        failures.AddRange(Directory.EnumerateFiles(_root)
            .Where(f => _rootBuildFiles.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase) && IsRule(File.ReadAllText(f)))
            .Select(f => $"{Path.GetFileName(f)}: names {_rule}"));

        failures.AddRange(Directory.EnumerateFiles(_root).Select(f => Path.GetFileName(f))
            .Where(f => !_rootBuildFiles.Contains(f) && (HasExtension(f, ".rsp") || f.StartsWith("Directory.", StringComparison.OrdinalIgnoreCase)))
            .Concat(SourceFiles().Where(f => _forbiddenExtensions.Any(e => HasExtension(f, e))).Select(f => $"src/{f}"))
            .Concat(Files("tests").Where(f => HasExtension(f, ".rsp")).Select(f => $"tests/{f}"))
            .Select(f => $"{f}: this kind of file changes the build or is not checked by these tests; it needs a decision"));

        AssertNone(failures);
    }

    /// <summary>
    /// RS0030 ignores a line it cannot resolve, so a misspelled ID or a package upgrade that changes a signature drops a
    /// ban without a sound. This is the lookup the analyzer itself uses.
    /// </summary>
    [global::Xunit.Fact]
    public void Every_banned_symbol_resolves()
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("probe", references: references);

        var lines = File.ReadLines(Path.Combine(_src, "Tokama", "BannedSymbols.txt"))
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToList();
        var unresolved = lines
            .Select(line => line.Split(';', 2)[0])
            .Where(id => DocumentationCommentId.GetSymbolsForDeclarationId(id, compilation).IsEmpty)
            .Select(id => $"BannedSymbols.txt: '{id}' resolves to no symbol")
            .ToList();

        global::Xunit.Assert.True(lines.Count >= 33,
            $"BannedSymbols.txt has {lines.Count} non-blank lines; expected at least 33.");
        AssertNone(unresolved);
    }

    [global::Xunit.Fact]
    public void The_banned_API_list_is_wired_to_every_project_under_src()
    {
        const string Analyzer = "Microsoft.CodeAnalysis.BannedApiAnalyzers";
        var list = Path.Combine(_src, "Tokama", "BannedSymbols.txt");
        global::Xunit.Assert.True(File.Exists(list), list);

        var projects = SourceFiles().Where(f => HasExtension(f, ".csproj")).ToList();
        global::Xunit.Assert.Equal(_assemblies.Length, projects.Count);

        var failures = new List<string>();
        foreach (var project in projects)
        {
            var items = Evaluate(project);
            if (!items.GetProperty("AdditionalFiles").EnumerateArray().Any(i => i.GetProperty("FullPath").GetString() == list))
            {
                failures.Add($"src/{project}: BannedSymbols.txt is not an AdditionalFiles item");
            }

            if (!items.GetProperty("PackageReference").EnumerateArray().Any(i => i.GetProperty("Identity").GetString() == Analyzer))
            {
                failures.Add($"src/{project}: no PackageReference to {Analyzer}");
            }
        }

        AssertNone(failures);
    }

    // xUnit's Empty cuts each message to 50 characters.
    private static void AssertNone(List<string> failures) => global::Xunit.Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));

    private static IEnumerable<string> Suppressions(string code)
    {
        var root = CSharpSyntaxTree.ParseText(code).GetRoot();
        foreach (var pragma in root.DescendantNodes(descendIntoTrivia: true).OfType<PragmaWarningDirectiveTriviaSyntax>())
        {
            if (!pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword))
            {
                continue;
            }

            if (pragma.ErrorCodes.Count == 0)
            {
                yield return "#pragma warning disable without an id";
            }

            if (pragma.ErrorCodes.Any(c => IsRule(c is IdentifierNameSyntax id ? id.Identifier.ValueText : c.ToString())))
            {
                yield return $"#pragma warning disable {_rule}";
            }
        }

        foreach (var token in root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken) && _suppressionAttributes.Contains(t.ValueText)))
        {
            var attribute = token.Parent?.FirstAncestorOrSelf<AttributeSyntax>();
            var arguments = attribute?.ArgumentList?.Arguments ?? default;
            var plain = attribute is not null
                && attribute.Name.GetLastToken() == token
                && arguments.Count >= 2
                && arguments.Take(2).All(a => a.NameColon is null && a.NameEquals is null && a.Expression.IsKind(SyntaxKind.StringLiteralExpression));
            if (!plain)
            {
                yield return $"{token.ValueText} is used only as [SuppressMessage(\"category\", \"id\", ...)] with two string literals";
            }
            else if (IsRule(((LiteralExpressionSyntax)arguments[1].Expression).Token.ValueText))
            {
                yield return $"SuppressMessage for {_rule}";
            }
        }
    }

    // The items MSBuild sees after it has read the project and every file the project imports. Nothing is built.
    private static JsonElement Evaluate(string project)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = _root, RedirectStandardOutput = true };
        foreach (var argument in new[] { "msbuild", Path.Combine(_src, project), "-p:Configuration=Release", "-getItem:AdditionalFiles", "-getItem:PackageReference" })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        global::Xunit.Assert.True(process.ExitCode == 0, $"dotnet msbuild src/{project}: exit code {process.ExitCode}{Environment.NewLine}{output}");
        using var document = JsonDocument.Parse(output);
        return document.RootElement.GetProperty("Items").Clone();
    }

    private static bool IsRule(string text) => text.Contains(_rule, StringComparison.OrdinalIgnoreCase);

    private static bool HasExtension(string file, string extension) =>
        Path.GetExtension(file).Equals(extension, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<(Type Type, string Identifier)> RazorItems() =>
        _assemblies.SelectMany(a => a.GetCustomAttributes<RazorCompiledItemAttribute>()).Select(a => (a.Type, a.Identifier));

    private static List<(string File, string Namespace, string Name)> DeclaredTypes(List<string> failures)
    {
        var types = new List<(string, string, string)>();
        foreach (var file in SourceFiles().Where(f => HasExtension(f, ".cs")))
        {
            var root = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(_src, file))).GetRoot();
            if (root.DescendantNodes(descendIntoTrivia: true).Any(n => n.IsKind(SyntaxKind.IfDirectiveTrivia)))
            {
                failures.Add($"src/{file}: #if is not allowed under src/");
            }

            foreach (var node in root.DescendantNodes())
            {
                var (identifier, arity) = node switch
                {
                    TypeDeclarationSyntax t => (t.Identifier.ValueText, t.TypeParameterList?.Parameters.Count ?? 0),
                    EnumDeclarationSyntax e => (e.Identifier.ValueText, 0),
                    DelegateDeclarationSyntax d => (d.Identifier.ValueText, d.TypeParameterList?.Parameters.Count ?? 0),
                    _ => (null, 0),
                };
                if (identifier is null || node.Parent is TypeDeclarationSyntax)
                {
                    continue;
                }

                var ns = string.Join('.', node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString()));
                types.Add((file, ns, arity == 0 ? identifier : $"{identifier}`{arity}"));
            }
        }

        global::Xunit.Assert.NotEmpty(types);
        return types;
    }

    private static string FolderNamespace(string file) => string.Join('.', file.Split('/')[..^1]);

    private static IEnumerable<string> SourceFiles() => Files("src");

    // Paths relative to the given top folder. Only <project>/bin and <project>/obj are skipped: MSBuild compiles a
    // folder named bin or obj deeper in the tree.
    private static IEnumerable<string> Files(string top) =>
        Directory.EnumerateFiles(Path.Combine(_root, top), "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Path.Combine(_root, top), f).Replace('\\', '/'))
            .Where(f => f.Split('/') is not [_, "bin" or "obj", ..]);
}
