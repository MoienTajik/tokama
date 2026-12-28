using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Tags.Components;
using Tokama.Shared.Hosting;
using Tokama.Shared.Interests;
using Tokama.Shared.Web.Slots;

namespace Tokama.Features.Tags;

/// <summary>
/// Starter tags: lists of good feeds, shipped with the app in <c>starter-tags.json</c>. Choosing one on
/// <c>/feeds/tags</c> adds its feeds to the reader's own. Owns <c>chosen_tags</c>.
/// </summary>
public sealed class TagsFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Built here, so that a file that breaks a rule stops the host at its start.
        context.Services.AddSingleton(TagCatalog.Embedded());
        context.Services.AddScoped<TagStore>();
        context.Services.AddScoped<IStarterTopics>(services => services.GetRequiredService<TagStore>());
        context.AddSlot<TagsTopViewComponent>(PageSlots.FeedsTop);
    }
}
