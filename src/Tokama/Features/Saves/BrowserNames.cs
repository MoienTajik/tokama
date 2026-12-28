using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Saves;

/// <summary>
/// The names that the extension may send, and the texts that <c>/settings/extension</c> shows for them. The text of a
/// request never reaches the database or a page: it only picks one of these. The comparison is exact.
/// </summary>
internal static class BrowserNames
{
    public static ExtensionBrowser? Browser(string? sent) => sent switch
    {
        "Microsoft Edge" => ExtensionBrowser.Edge,
        "Brave" => ExtensionBrowser.Brave,
        "Opera" => ExtensionBrowser.Opera,
        "Vivaldi" => ExtensionBrowser.Vivaldi,
        "Google Chrome" => ExtensionBrowser.Chrome,
        "Chromium" => ExtensionBrowser.Chromium,
        _ => null,
    };

    public static ExtensionSystem? System(string? sent) => sent switch
    {
        "macOS" => ExtensionSystem.MacOs,
        "Windows" => ExtensionSystem.Windows,
        "Linux" => ExtensionSystem.Linux,
        "Chrome OS" or "Chromium OS" => ExtensionSystem.ChromeOs,
        _ => null,
    };

    /// <summary>The title of a browser's row; null when neither name is known.</summary>
    public static string? Title(ExtensionBrowser? browser, ExtensionSystem? system)
    {
        var browserText = browser switch
        {
            ExtensionBrowser.Edge => "Microsoft Edge",
            ExtensionBrowser.Brave => "Brave",
            ExtensionBrowser.Opera => "Opera",
            ExtensionBrowser.Vivaldi => "Vivaldi",
            ExtensionBrowser.Chrome => "Chrome",
            ExtensionBrowser.Chromium => "Chromium",
            _ => null,
        };
        var systemText = system switch
        {
            ExtensionSystem.MacOs => "macOS",
            ExtensionSystem.Windows => "Windows",
            ExtensionSystem.Linux => "Linux",
            ExtensionSystem.ChromeOs => "ChromeOS",
            _ => null,
        };
        return (browserText, systemText) switch
        {
            (null, null) => null,
            (null, _) => $"A browser on {systemText}",
            (_, null) => browserText,
            _ => $"{browserText} on {systemText}",
        };
    }
}
