using Tokama.Shared.Data;
using Tokama.Shared.Scheduling;
using Tokama.Shared.Web.Components.Nav;

namespace Tokama.Features.Onboarding;

internal sealed record SetupStep(string Name, string Path, bool Done, bool Here);

/// <summary>The button of the strip. A quiet one only leaves the step for later.</summary>
internal sealed record SetupButton(string Label, string Href, bool Quiet);

/// <summary>When the next digest is due, as the schedule says it.</summary>
internal sealed record NextDigest(DateTimeOffset Due, string TimeZone);

/// <summary>What the strip says on the page of one of the three steps.</summary>
internal sealed record SetupStrip(string Title, string Help, IReadOnlyList<SetupStep> Steps, SetupButton Button)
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

    /// <summary>Whether the page is one of the three, or under one of them.</summary>
    public static bool IsOn(string path) => _steps.Any(s => NavLinks.IsCurrent(path, s.Path));

    /// <summary>Whether no step is open, so that the strip says when the first digest comes.</summary>
    public static bool AllDone(SetupState state) => _steps.All(s => s.Done(state));

    /// <param name="path">A path for which <see cref="IsOn"/> is true.</param>
    /// <param name="next">Null without a schedule; only read when <see cref="AllDone"/>.</param>
    public static SetupStrip For(string path, SetupState state, NextDigest? next, DateTimeOffset now)
    {
        var steps = _steps.Select(s => new SetupStep(s.Name, s.Path, s.Done(state), NavLinks.IsCurrent(path, s.Path))).ToList();
        var here = steps.Single(s => s.Here);
        var open = steps.Where(s => !s.Done).ToList();
        if (open.Count == 0)
        {
            return new("You’re set", FirstDigest(next, now), steps, new("Go to Today", _today, Quiet: false));
        }

        // Forwards only: back to the first open step, "Later" would lead in a circle.
        var after = steps.Skip(steps.IndexOf(here) + 1).FirstOrDefault(s => !s.Done);
        var button = here.Done
            ? new SetupButton("Continue", (after ?? open[0]).Path, Quiet: false)
            : new SetupButton("Later", after?.Path ?? _today, Quiet: true);
        return new("Three steps to your first digest", HelpFor(here, open.Count), steps, button);
    }

    private static string FirstDigest(NextDigest? next, DateTimeOffset now) => next switch
    {
        null => "Your first digest will be on Today.",
        _ when next.Due <= now => "Your first digest is on its way. It will be on Today.",
        _ => $"Your first digest comes {TimeText.When(next.Due, now, next.TimeZone)}. It will be on Today.",
    };

    private static string HelpFor(SetupStep here, int open) => (here.Path, here.Done) switch
    {
        (_feeds, false) => "Start with what you read: tick a few tags, or add a site.",
        (_feeds, true) => "Add as many as you like, then continue.",
        (_interests, false) => "Make the list yours, then save it.",
        (_interests, true) => "You can change the list at any time.",
        (_, false) when open == 1 => "Last step. Paste your key and you’re set.",
        (_, false) => "Paste your key and save it. The steps you skipped wait here.",
        _ => "Your key is saved. Now the steps you skipped.",
    };
}
