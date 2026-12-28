namespace Tokama.Shared.Text;

/// <summary>How long a reader has to wait, as "Run now" and the limits on /feeds say it.</summary>
public static class WaitText
{
    /// <summary>"12 minutes" up to an hour, "7 hours" above it, both rounded up.</summary>
    public static string For(TimeSpan wait) => wait <= TimeSpan.FromHours(1)
        ? ReadSentence.Count((int)Math.Ceiling(wait.TotalMinutes), "minute")
        : ReadSentence.Count((int)Math.Ceiling(wait.TotalHours), "hour");
}
