namespace Tokama.Shared.Web.Components.Nav;

/// <summary>A newer version to tell the reader about: the page that says more, and the version's number.</summary>
public sealed record NavNotice(string Href, string Version);

/// <summary>
/// What <c>tk-nav</c> and <c>tk-nav-notice</c> ask for a signed-in reader: the update button in the header and
/// the number in the settings menu. The feature that has something to tell registers it. An implementation never throws:
/// the menu is on every page, error pages too.
/// </summary>
public interface INavNotice
{
    Task<NavNotice?> CurrentAsync(CancellationToken ct);
}
