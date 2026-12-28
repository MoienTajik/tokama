using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Tokama.Features.Auth;

/// <summary>
/// The one password. The only rule is its length. It, its hash and its length are never logged.
/// </summary>
internal static class Password
{
    public const int MinimumLength = 12;

    /// <summary>
    /// For PBKDF2 with HMAC-SHA512, which the hasher's default format uses: the figure of the OWASP Password Storage
    /// Cheat Sheet. .NET's own default is 100,000.
    /// </summary>
    public const int Iterations = 220_000;

    /// <summary>The most that a post with a password may be, so the password needs no maximum of its own.</summary>
    public const int MaximumBodyBytes = 16 * 1024;

    /// <summary>No trimming: spaces are part of a password.</summary>
    public static bool IsLongEnough(string? password) => password is { Length: >= MinimumLength };

    public static void AddPasswordHasher(this IServiceCollection services)
    {
        services.Configure<PasswordHasherOptions>(options => options.IterationCount = Iterations);
        services.AddSingleton<IPasswordHasher<Shared.Data.Entities.Account>, PasswordHasher<Shared.Data.Entities.Account>>();
    }
}
