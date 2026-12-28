using Tokama.Shared.Data.Entities;
using Tokama.Shared.Versioning;

namespace Tokama.Features.Updates;

internal static class NewerVersion
{
    /// <summary>The version to tell the reader about, or null: the check is off, or nothing newer is known.</summary>
    public static AppVersion? In(UpdateState state, AppVersion running) =>
        state.CheckEnabled && AppVersion.Parse(state.LatestVersion) is { } latest && latest.IsNewerThan(running) ? latest : null;
}
