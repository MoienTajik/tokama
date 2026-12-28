using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Components.Nav;

// The namespace's last segment is the feature name (see FeatureContext.Name).
namespace Tokama.Tests.ShellProbe;

/// <summary>
/// A test-only feature that registers the nav links the features will register: Main links and
/// Settings links, in the orders and with the icons the design fixes. Email is left to <c>NotificationsFeature</c>,
/// whose page the tests mount as a real settings page.
/// </summary>
public sealed class ShellProbeFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MainLinks.Add(context);
        context.AddNavLink("Schedule", "/settings/schedule", 10, NavArea.Settings, "clock");
        context.AddNavLink("API key", "/settings/api-key", 20, NavArea.Settings, "key");
        context.AddNavLink("Account", "/settings/account", 50, NavArea.Settings, "user");
    }
}

/// <summary>The Main links of the digest, feed and interest pages.</summary>
internal static class MainLinks
{
    public static void Add(FeatureContext context)
    {
        context.AddNavLink("Today", "/today", 10, NavArea.Main, "newspaper");
        context.AddNavLink("Feeds", "/feeds", 20, NavArea.Main, "rss");
        context.AddNavLink("Interests", "/interests", 30, NavArea.Main, "heart");
    }
}
