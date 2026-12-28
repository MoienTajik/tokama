using Tokama.Features.Tags;

namespace Tokama.Tests.Features.Tags;

/// <summary>The list that ships. No counts here: a contributor who adds a feed changes no test.</summary>
public sealed class StarterTagsFileTests
{
    [Fact]
    public void The_shipped_list_passes_the_rules() => Assert.NotEmpty(TagCatalog.Embedded().Tags);
}
