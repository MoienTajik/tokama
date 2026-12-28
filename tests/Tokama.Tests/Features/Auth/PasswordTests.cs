using System.Buffers.Binary;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Auth;
using Tokama.Shared.Data.Entities;

namespace Tokama.Tests.Features.Auth;

public sealed class PasswordTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("eleven char", false)]
    [InlineData("twelve chars", true)]
    [InlineData("            ", true)]
    public void Twelve_characters_are_enough_and_nothing_is_trimmed(string? password, bool enough) =>
        Assert.Equal(enough, Password.IsLongEnough(password));

    // The header of the hasher's format: a marker, then the function and the iterations as big-endian numbers.
    [Fact]
    public void The_hash_is_PBKDF2_with_SHA512_and_the_iterations_of_the_cheat_sheet()
    {
        var services = new ServiceCollection();
        services.AddPasswordHasher();
        using var provider = services.BuildServiceProvider();
        var hasher = provider.GetRequiredService<IPasswordHasher<Account>>();

        var hash = Convert.FromBase64String(hasher.HashPassword(new Account(), "twelve chars"));

        Assert.Equal(1, hash[0]);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(hash.AsSpan(1))); // KeyDerivationPrf.HMACSHA512
        Assert.Equal(220_000u, BinaryPrimitives.ReadUInt32BigEndian(hash.AsSpan(5)));
    }
}
