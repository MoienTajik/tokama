namespace Tokama.Shared.Data;

internal static class DbTime
{
    /// <summary>Whole microseconds, as the database keeps them: a lease in memory then equals the stored one.</summary>
    public static DateTimeOffset GetDbNow(this TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }
}
