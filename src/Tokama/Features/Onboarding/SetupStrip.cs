using Tokama.Shared.Profiles;
using Tokama.Shared.Web.Components.Nav;

namespace Tokama.Features.Onboarding;

internal sealed record SetupStep(string Name, string Path, bool Done, bool Here);

/// <summary>What the strip says on the page of one of the three steps.</summary>
/// <param name="Next">Where the button leads; null while this page's own step is open.</param>
internal sealed record SetupStrip(string Title, string Help, IReadOnlyList<SetupStep> Steps, string? Next)
{
    private const string _today = "/today";
    private const string _feeds = "/feeds";
    private const string _interests = "/interests";

    private static readonly (string Name, string Path, Func<SetupState, bool> Done)[] _steps =
    [
        ("Feeds", _feeds, s => s.HasFeeds),
        ("Interests", _interests, s => s.HasInterests),
        ("API key", "/settings/api-key", s => s.HasKey),
    ];

    public bool AllDone => Next == _today;

    /// <summary>Whether the page is one of the three, or under one of them.</summary>
    public static bool IsOn(string path) => _steps.Any(s => NavLinks.IsCurrent(path, s.Path));

    /// <param name="path">A path for which <see cref="IsOn"/> is true.</param>
    public static SetupStrip For(string path, SetupState state)
    {
        var steps = _steps.Select(s => new SetupStep(s.Name, s.Path, s.Done(state), NavLinks.IsCurrent(path, s.Path))).ToList();
        var here = steps.Single(s => s.Here);
        var open = steps.Where(s => !s.Done).ToList();
        if (open.Count == 0)
        {
            return new("You’re set", "Your first digest will be on Today.", steps, _today);
        }

        var title = open.Count == steps.Count ? "Welcome to Tokama" : "Three steps to your first digest";
        return new(title, HelpFor(here, open.Count), steps, here.Done ? open[0].Path : null);
    }

    private static string HelpFor(SetupStep here, int open) => (here.Path, here.Done) switch
    {
        (_feeds, false) when open == _steps.Length => "Three short steps to your first digest. Start with what you read.",
        (_feeds, false) => "Tokama needs at least one feed to read.",
        (_feeds, true) => "Add as many as you like, then continue.",
        (_interests, false) => "Make the list yours, then save it.",
        (_interests, true) => "You can change the list at any time.",
        (_, false) when open == 1 => "Last step. Paste your key and you’re set.",
        (_, false) => "Paste your key and save it.",
        _ => "Your key works. Now the rest.",
    };
}
