namespace Tokama.Shared.Web.Components.Nav;

/// <summary>
/// The version for the navigation to show: the page that says more, and the version's number. <paramref name="IsNewer"/>
/// is true for a newer version that is out, and false for the one that runs.
/// </summary>
public sealed record NavNotice(string Href, string Version, bool IsNewer);

/// <summary>
/// What <c>tk-nav</c> and <c>tk-nav-notice</c> ask for a signed-in reader: the version or the update button in the header,
/// and the newer number in the settings menu. The feature that knows the versions registers it. An implementation never throws:
/// the menu is on every page, error pages too.
/// </summary>
public interface INavNotice
{
    Task<NavNotice?> CurrentAsync(CancellationToken ct);
}
