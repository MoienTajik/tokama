using System.Globalization;

namespace Tokama.Shared.Web.Components.Favicon;

/// <summary>The address of a stored site icon. Nothing else builds it.</summary>
public static class FaviconAddress
{
    public const string Prefix = "/icons";

    public const string Route = Prefix + "/{feedId:long}/{version}";

    /// <summary>Null when the feed has no icon.</summary>
    public static string? Of(long feedId, string? version) =>
        version is null ? null : string.Create(CultureInfo.InvariantCulture, $"{Prefix}/{feedId}/{version}");
}
