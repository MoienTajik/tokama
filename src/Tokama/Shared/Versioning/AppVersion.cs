using System.Reflection;
using System.Text.RegularExpressions;

namespace Tokama.Shared.Versioning;

/// <summary>A version of Tokama: three numbers, compared as numbers.</summary>
public sealed partial record AppVersion
{
    private readonly Version _numbers;

    private AppVersion(Version numbers) => _numbers = numbers;

    /// <summary>
    /// The version this build was stamped with (-p:Version, see the Dockerfile). A stamp that is not three numbers
    /// stops the start: read as 0.0.0, such a release would never look for a new version.
    /// </summary>
    public static AppVersion Running { get; } =
        Parse(typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)
        ?? throw new InvalidOperationException(
            "The build's version is not three numbers. Build with -p:Version=1.4.2, or without -p:Version.");

    /// <summary>False for 0.0.0, a build that nobody released.</summary>
    public bool IsRelease => _numbers != new Version(0, 0, 0);

    /// <summary>The version in the text, or null when the text is anything but three plain numbers.</summary>
    public static AppVersion? Parse(string? text) =>
        text is not null && ThreeNumbers().IsMatch(text) ? new AppVersion(Version.Parse(text)) : null;

    /// <summary>From the oldest to the newest, by the numbers: 1.0.9 is before 1.0.10.</summary>
    public static IComparer<AppVersion> Order { get; } = Comparer<AppVersion>.Create((a, b) => a._numbers.CompareTo(b._numbers));

    public bool IsNewerThan(AppVersion other) => _numbers > other._numbers;

    public override string ToString() => _numbers.ToString();

    [GeneratedRegex(@"^(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\z")]
    private static partial Regex ThreeNumbers();
}
