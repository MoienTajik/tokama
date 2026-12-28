namespace Tokama.Shared.Web.Components.Nav;

/// <summary>
/// Decides whether a settings link shows the amber "needs attention" dot. Registered scoped by
/// <c>FeatureContext.AddNavLink&lt;TFlag&gt;</c>. It runs on settings pages only, once per page, and its answer is
/// not cached.
/// </summary>
public interface INavFlag
{
    Task<bool> IsRaisedAsync(CancellationToken ct);
}
