using System.Reflection;
using ArchUnitNET.xUnitV3;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Auth;
using Tokama.Shared.Hosting;
using Tokama.Tests.Infrastructure;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using ArchLoader = ArchUnitNET.Loader.ArchLoader;

namespace Tokama.Tests.Architecture;

public sealed class ArchitectureTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly Assembly _library = typeof(TokamaHost).Assembly;
    private static readonly ArchUnitNET.Domain.Architecture _arch = new ArchLoader().LoadAssemblies(_library).Build();

    private static readonly string[] _reservedNames = ["Shared", "Logging", "ConnectionStrings", "Ai"];

    public static TheoryData<string> Slices() =>
        new(_library.GetTypes()
            .Select(t => t.Namespace)
            .OfType<string>()
            .Where(ns => ns.StartsWith("Tokama.Features.", StringComparison.Ordinal))
            .Select(ns => ns.Split('.')[2])
            .Distinct()
            .Order());

    [global::Xunit.Theory]
    [global::Xunit.MemberData(nameof(Slices))]
    public void Slice_does_not_depend_on_another_slice(string slice) =>
        Types().That().ResideInNamespaceMatching($@"^Tokama\.Features\.{slice}(\..*)?$")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching($@"^Tokama\.Features\.(?!{slice}(\.|$))")
            .Check(_arch);

    [global::Xunit.Fact]
    public void Shared_does_not_depend_on_a_slice() =>
        Types().That().ResideInNamespaceMatching(@"^Tokama\.Shared(\..*)?$")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^Tokama\.Features(\..*)?$")
            .Check(_arch);

    /// <summary>NodaTime is the engine of <c>ScheduleMath</c> and nothing else. Callers see <see cref="DateTimeOffset"/>, <see cref="TimeProvider"/> and zone ids.</summary>
    [global::Xunit.Fact]
    public void NodaTime_is_used_only_in_Shared_Scheduling() =>
        Types().That().DoNotResideInNamespaceMatching(@"^Tokama\.Shared\.Scheduling(\..*)?$")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^NodaTime(\..*)?$")
            .Check(_arch);

    /// <summary><c>ProfileLookup</c> trusts the <c>ICurrentUser</c> it is given, so no slice may write its own.</summary>
    [global::Xunit.Fact]
    public void Only_HttpContextCurrentUser_implements_ICurrentUser() =>
        global::Xunit.Assert.Equal(
            ["Tokama.Shared.Auth.HttpContextCurrentUser"],
            _library.GetTypes().Where(t => !t.IsInterface && typeof(ICurrentUser).IsAssignableFrom(t)).Select(t => t.FullName));

    // Fetching reads untrusted feeds: it never uses AI code, stored secrets or the key ring.
    [global::Xunit.Fact]
    public void Fetching_and_the_feed_parser_do_not_depend_on_AI_or_data_protection() =>
        Types().That().ResideInNamespaceMatching(@"^Tokama\.(Features\.Fetching|Features\.Icons|Shared\.Feeds)(\..*)?$")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^(Tokama\.Shared\.(Ai|Secrets)|Microsoft\.AspNetCore\.DataProtection)(\..*)?$")
            .Check(_arch);

    [global::Xunit.Fact]
    public void Each_slice_has_one_feature_named_after_its_folder()
    {
        var sliceTypes = _library.GetTypes()
            .Where(t => t.Namespace is { } ns && ns.StartsWith("Tokama.Features.", StringComparison.Ordinal))
            .GroupBy(t => t.Namespace!.Split('.')[2])
            .ToList();
        global::Xunit.Assert.NotEmpty(sliceTypes);

        foreach (var slice in sliceTypes)
        {
            var features = slice.Where(t => !t.IsAbstract && typeof(IFeature).IsAssignableFrom(t)).ToList();
            var feature = global::Xunit.Assert.Single(features);
            global::Xunit.Assert.Equal($"{slice.Key}Feature", feature.Name);
            global::Xunit.Assert.Equal($"Tokama.Features.{slice.Key}", feature.Namespace);
            global::Xunit.Assert.DoesNotContain(slice.Key, _reservedNames);
        }
    }

    [global::Xunit.Theory]
    [global::Xunit.InlineData(typeof(Tokama.Web.Program))]
    public void Host_declares_only_Program(Type program)
    {
        var declared = program.Assembly.GetTypes()
            .Where(t => !t.Name.StartsWith('<'))
            .Select(t => t.FullName)
            .ToList();

        global::Xunit.Assert.Equal([program.FullName], declared);
    }

    [global::Xunit.Fact]
    public async Task No_route_is_derived_from_a_folder()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateClient();

        var patterns = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(e => e.RoutePattern.RawText!.TrimStart('/'))
            .ToList();

        global::Xunit.Assert.NotEmpty(patterns);
        global::Xunit.Assert.DoesNotContain(patterns,
            p => p.StartsWith("Features/", StringComparison.OrdinalIgnoreCase));
        global::Xunit.Assert.DoesNotContain(patterns, p => p.StartsWith("Shared/", StringComparison.OrdinalIgnoreCase));
    }

    [global::Xunit.Fact]
    public void Slice_view_components_name_their_view_by_absolute_path()
    {
        var features = Path.Combine(FindRepositoryRoot(), "src", "Tokama", "Features");
        global::Xunit.Assert.True(Directory.Exists(features), $"{features} does not exist.");

        var failures = new List<string>();
        foreach (var file in Directory.EnumerateFiles(features, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(features, file);
            var segments = relative.Split(Path.DirectorySeparatorChar);
            if (segments.Contains("bin") || segments.Contains("obj"))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            if (!text.Contains(": ViewComponent", StringComparison.Ordinal))
            {
                continue;
            }

            var prefix = $"\"/Features/{segments[0]}/Components/";
            for (var at = text.IndexOf("View", StringComparison.Ordinal); at >= 0; at = text.IndexOf("View", at + 1, StringComparison.Ordinal))
            {
                if (at > 0 && (char.IsLetterOrDigit(text[at - 1]) || text[at - 1] == '_'))
                {
                    continue;
                }

                var i = at + "View".Length;
                while (i < text.Length && char.IsWhiteSpace(text[i]))
                {
                    i++;
                }

                if (i >= text.Length || text[i] != '(')
                {
                    continue;
                }

                i++;
                while (i < text.Length && char.IsWhiteSpace(text[i]))
                {
                    i++;
                }

                if (!text.AsSpan(i).StartsWith(prefix, StringComparison.Ordinal))
                {
                    var line = text.AsSpan(0, at).Count('\n') + 1;
                    failures.Add($"src/Tokama/Features/{relative.Replace('\\', '/')}:{line}: view component views must be named by absolute path \"/Features/{segments[0]}/Components/<C>/Default.cshtml\"");
                }
            }
        }

        global::Xunit.Assert.Empty(failures);
    }

    internal static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Tokama.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Tokama.sln not found above the test output folder.");
    }
}
