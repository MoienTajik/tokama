using Tokama.Shared.Web.Components.Nav;

namespace Tokama.Tests.Shared.Web;

/// <summary>Only a settings link may carry a flag, and the flag must be an <see cref="INavFlag"/>.</summary>
public sealed class NavFlagTests
{
    [Fact]
    public void A_link_outside_the_settings_menu_cannot_have_a_flag()
    {
        var links = new NavLinks();

        Assert.Throws<InvalidOperationException>(() => links.Add(new NavLink("Probe", "/probe", 1, NavArea.Main, "key", typeof(AlwaysRaised))));
    }

    [Fact]
    public void A_flag_type_must_implement_INavFlag()
    {
        var links = new NavLinks();

        Assert.Throws<InvalidOperationException>(() => links.Add(new NavLink("Probe", "/probe", 1, NavArea.Settings, "key", typeof(string))));
    }

    [Fact]
    public void A_settings_link_keeps_its_flag_type()
    {
        var links = new NavLinks();

        links.Add(new NavLink("Probe", "/probe", 1, NavArea.Settings, "key", typeof(AlwaysRaised)));

        Assert.Equal(typeof(AlwaysRaised), Assert.Single(links.For(NavArea.Settings)).Flag);
    }

    private sealed class AlwaysRaised : INavFlag
    {
        public Task<bool> IsRaisedAsync(CancellationToken ct) => Task.FromResult(true);
    }
}
