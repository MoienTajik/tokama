namespace Tokama.Shared.Data;

/// <summary>Postgres only: SQLite has one writer, so this goes with Postgres.</summary>
internal static class RowLock
{
    public const string SkipLocked = " FOR UPDATE SKIP LOCKED";
}
