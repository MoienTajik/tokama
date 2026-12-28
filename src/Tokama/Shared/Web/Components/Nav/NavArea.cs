namespace Tokama.Shared.Web.Components.Nav;

public enum NavArea
{
    /// <summary>The header (the tab bar on a phone), for signed-in users.</summary>
    Main,

    /// <summary>
    /// The settings menu, for signed-in users. The header's Settings link points to the first link of this area, so
    /// no feature registers that link.
    /// </summary>
    Settings,
}
