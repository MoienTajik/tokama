using System.Text.RegularExpressions;
using ArchUnitNET.xUnitV3;
using Tokama.Features.Feeds;
using Tokama.Features.Feeds.Discovery;
using Tokama.Shared.Hosting;
using Tokama.Shared.SafeHttp;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using ArchLoader = ArchUnitNET.Loader.ArchLoader;

namespace Tokama.Tests.Architecture;

/// <summary>
/// A <c>HomeHost</c> lets a request reach the owner's own network. Only the types named here may touch one, so a page,
/// an icon or anything else a feed names can never be read with it. A new entry needs a security review. By type, not by
/// namespace: one slice holds both readers that may and readers that may not.
/// </summary>
public sealed class HomeHostUseTests
{
    private static readonly string[] _allowed =
    [
        $@"{Regex.Escape(typeof(HomeHost).Namespace!)}\..*",
        // The fetcher reads a feed with the permission that is linked to its row.
        Regex.Escape("Tokama.Features.Fetching.FeedStore"),
        Regex.Escape("Tokama.Features.Fetching.FeedRow"),
        Regex.Escape("Tokama.Features.Fetching.FeedFetcher"),
        // Writes the link, from the address the owner typed.
        Regex.Escape("Tokama.Features.Feeds.FeedStore"),
        // The add flow: asks about the typed address and reads it with the permission.
        Regex.Escape("Tokama.Features.Feeds.AddFeedFlow"),
        Regex.Escape("Tokama.Features.Feeds.Discovery.FeedDiscovery"),
    ];

    private static readonly string _permission =
        $"^({Regex.Escape(typeof(HomeHost).FullName!)}|{Regex.Escape(typeof(HomeHostCheck).FullName!)})$";

    // Handing on another object's permission names neither type: it shows only as a call to the setter.
    private static readonly string _setter = $"{typeof(SafeRequestOptions).FullName}::set_{nameof(SafeRequestOptions.Home)}(";

    private static readonly ArchUnitNET.Domain.Architecture _arch = new ArchLoader().LoadAssemblies(
        typeof(TokamaHost).Assembly,
        typeof(Tokama.Web.Program).Assembly,
        typeof(HomeHostUseTests).Assembly).Build();

    [global::Xunit.Fact]
    public void Only_the_named_types_touch_a_permission_for_the_own_network() =>
        // The types the compiler nests in an allowed one (async methods, lambdas) are part of it.
        Check(Types().That().ResideInAssembly(typeof(TokamaHost).Assembly, typeof(Tokama.Web.Program).Assembly)
            .And().DoNotHaveFullNameMatching($@"^({string.Join('|', _allowed)})(\+.*)?$"));

    /// <summary>
    /// The add flow takes its argument for an address the owner typed, and discovery reads with the permission it is
    /// handed. So each has one caller: the page, and the flow. The feature only registers them.
    /// </summary>
    [global::Xunit.Theory]
    [global::Xunit.InlineData(typeof(AddFeedFlow), typeof(IndexModel))]
    [global::Xunit.InlineData(typeof(FeedDiscovery), typeof(AddFeedFlow))]
    public void The_way_to_a_typed_address_has_one_caller_at_each_step(Type used, Type caller) =>
        Types().That().ResideInAssembly(typeof(TokamaHost).Assembly, typeof(Tokama.Web.Program).Assembly)
            .And().DoNotHaveFullNameMatching(Named(used, caller, typeof(FeedsFeature)))
            .Should().NotDependOnAnyTypesThat().HaveFullNameMatching(Named(used))
            .Check(_arch);

    /// <summary>A control: another caller of either is seen.</summary>
    [global::Xunit.Theory]
    [global::Xunit.InlineData(nameof(Adds), typeof(AddFeedFlow))]
    [global::Xunit.InlineData(nameof(Finds), typeof(FeedDiscovery))]
    public void Another_caller_is_reported(string probe, Type used) =>
        global::Xunit.Assert.Throws<FailedArchRuleException>(() =>
            Types().That().HaveFullNameMatching(Probe(probe))
                .Should().NotDependOnAnyTypesThat().HaveFullNameMatching(Named(used))
                .Check(_arch));

    /// <summary>A control: a permission that is made, and one that is only passed on, are both seen.</summary>
    [global::Xunit.Theory]
    [global::Xunit.InlineData(nameof(Makes))]
    [global::Xunit.InlineData(nameof(PassesOn))]
    [global::Xunit.InlineData(nameof(Copies))]
    [global::Xunit.InlineData(nameof(Asks))]
    public void Each_way_to_touch_a_permission_is_reported(string probe) =>
        global::Xunit.Assert.Throws<FailedArchRuleException>(() => Check(Types().That().HaveFullNameMatching(Probe(probe))));

    private static string Probe(string name) => $@"^{Regex.Escape(typeof(HomeHostUseTests).FullName!)}\+{name}(\+.*)?$";

    // These types, with what the compiler nests in them.
    private static string Named(params Type[] types) => $@"^({string.Join('|', types.Select(t => Regex.Escape(t.FullName!)))})(\+.*)?$";

    private static void Check(ArchUnitNET.Fluent.Syntax.Elements.Types.GivenTypesConjunction types) =>
        types.Should().NotDependOnAnyTypesThat().HaveFullNameMatching(_permission)
            .AndShould().NotCallAny(MethodMembers().That().HaveFullNameContaining(_setter))
            .Check(_arch);

    private static class Makes
    {
        public static async Task<SafeRequestOptions> Options(Uri url)
        {
            await Task.Yield();
            return new SafeRequestOptions { Home = HomeHost.Of(url) };
        }
    }

    private static class PassesOn
    {
        public static async Task<SafeRequestOptions> Options(SafeRequestOptions other)
        {
            await Task.Yield();
            return new SafeRequestOptions { Home = other.Home };
        }
    }

    private static class Copies
    {
        public static SafeRequestOptions Options(SafeRequestOptions one, SafeRequestOptions other) => one with { Home = other.Home };
    }

    private static class Adds
    {
        public static Task<AddOutcome> Add(AddFeedFlow flow) => flow.AddAsync(null, true, CancellationToken.None);
    }

    private static class Finds
    {
        public static Task<DiscoveryResult> Find(FeedDiscovery discovery, Uri url) => discovery.FetchFeedAsync(url, null, CancellationToken.None);
    }

    private static class Asks
    {
        public static Task<HostPlace> Place(HomeHostCheck check, Uri url) => check.CheckAsync(url, CancellationToken.None);
    }
}
