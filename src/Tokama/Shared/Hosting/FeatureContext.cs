using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Tokama.Shared.Web.Components.Nav;
using Tokama.Shared.Web.Slots;

namespace Tokama.Shared.Hosting;

public sealed class FeatureContext(
    string name, IServiceCollection services, IConfiguration configuration,
    PageSlotRegistry slots, NavLinks navLinks)
{
    /// <summary>The last namespace segment of the feature type; also its configuration section.</summary>
    public string Name { get; } = name;

    public IServiceCollection Services { get; } = services;

    public IConfiguration Configuration { get; } = configuration;

    /// <summary>Binds <typeparamref name="T"/> to the section named after the feature, validated at startup.</summary>
    public OptionsBuilder<T> AddOptions<T>() where T : class =>
        Services.AddOptions<T>().BindConfiguration(Name).ValidateDataAnnotations().ValidateOnStart();

    /// <summary>Registers a background worker of the feature.</summary>
    public void AddWorker<T>() where T : class, IHostedService => Services.AddHostedService<T>();

    /// <summary>
    /// Renders <typeparamref name="TViewComponent"/> wherever a page renders <paramref name="slot"/>
    /// (a <see cref="PageSlots"/> constant), after the components of features listed earlier in the host.
    /// A disabled feature's AddServices is not called, so its components never render. A component renders only for a
    /// signed-in request, unless <paramref name="signedOutToo"/>: what it shows then is public.
    /// </summary>
    public void AddSlot<TViewComponent>(string slot, bool signedOutToo = false) where TViewComponent : ViewComponent =>
        slots.Add(slot, typeof(TViewComponent), signedOutToo);

    /// <summary>
    /// Adds a link to the header (<see cref="NavArea.Main"/>) or the settings menu (<see cref="NavArea.Settings"/>),
    /// both for signed-in users. Links are sorted by <paramref name="order"/>, then label. A link needs
    /// <paramref name="icon"/>, a Lucide name from <c>Icons</c>.
    /// </summary>
    public void AddNavLink(string label, string href, int order, NavArea area = NavArea.Main, string? icon = null) =>
        navLinks.Add(new NavLink(label, href, order, area, icon));

    /// <summary>
    /// Adds a <see cref="NavArea.Settings"/> link that can carry an amber dot. On settings pages the menu asks
    /// <typeparamref name="TFlag"/> (registered scoped) for each signed-in request; the header's Settings link never does.
    /// </summary>
    public void AddNavLink<TFlag>(string label, string href, int order, NavArea area, string icon)
        where TFlag : class, INavFlag
    {
        navLinks.Add(new NavLink(label, href, order, area, icon, typeof(TFlag)));
        Services.AddScoped<TFlag>();
    }

    internal static string NameOf(IFeature feature)
    {
        var ns = feature.GetType().Namespace
            ?? throw new InvalidOperationException($"{feature.GetType()} has no namespace.");
        return ns[(ns.LastIndexOf('.') + 1)..];
    }
}
