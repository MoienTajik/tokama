namespace Tokama.Tests.Infrastructure;

/// <summary>The time and the names that tests sharing a database use.</summary>
public static class TestNames
{
    /// <summary>The real current time: the client's cookie jar and IdentityModel use the real clock.</summary>
    public static DateTimeOffset Now => TimeProvider.System.GetUtcNow();

    /// <summary>A name that no other test of the class uses, so tests can share a database.</summary>
    public static string Unique(string prefix = "user") => $"{prefix}-{Guid.NewGuid():N}";

    public static string UniqueEmail() => Unique() + "@example.test";
}
