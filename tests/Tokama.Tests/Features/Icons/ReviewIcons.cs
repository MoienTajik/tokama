using System.Security.Cryptography;
using Tokama.Shared.Data.Entities;

namespace Tokama.Tests.Features.Icons;

/// <summary>Three drawn icons for the visual reviews: a filled square, a disc and black bars on nothing.</summary>
internal static class ReviewIcons
{
    private static readonly string[] _pictures =
    [
        "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAOUlEQVR42u3VsQ0AMAgDQYbJZEyfLZIZqBDoLH1/nePmeZ0FAAAAwBhAdQAAAAAA+wDeEAAAYC3gA8rXlQeWqnBxAAAAAElFTkSuQmCC",
        "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAZ0lEQVR42u3X0Q0AEAxF0W5iMPvPUQOIBlV94kl83/NFK/LaKVXVuinRUMxu3I3whl2Q0/ElRFR8GpEKiI6biFvxIeJvwO14hyCAAALSAXwJIQDp3zEnIpihFGIsh1hMYFYziOU08jQ7/uf7dcpL2gAAAABJRU5ErkJggg==",
        "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAANklEQVR42mNgGAWjYBSgAUERqf+0xKMOGHXAaC4bLQdGHTDqgNFcNloOjDpg1AGjuWwUDDoAAKnVv0BASLyMAAAAAElFTkSuQmCC",
    ];

    /// <summary>The row Icons would write: <paramref name="picture"/> is 0, 1 or 2.</summary>
    public static FeedIcon For(long feedId, int picture, DateTimeOffset now)
    {
        var content = Convert.FromBase64String(_pictures[picture]);
        return new FeedIcon
        {
            FeedId = feedId,
            Content = content,
            Format = FeedIconFormat.Png,
            Version = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)),
            NextCheckAt = now.AddDays(30),
        };
    }
}
