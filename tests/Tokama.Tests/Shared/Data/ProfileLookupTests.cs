using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Auth;
using Tokama.Shared.Data;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Data;

public sealed class ProfileLookupTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Returns_the_profile_of_the_signed_in_user()
    {
        await using var context = db.NewContext();

        Assert.Equal(TestOwner.ProfileId, await ProfileLookup.DefaultIdAsync(context, new SignedIn(TestOwner.Id), Ct));
    }

    [Fact]
    public async Task Throws_when_the_user_has_no_profile()
    {
        await using var context = db.NewContext();
        await context.Profiles.ExecuteDeleteAsync(Ct);

        var noProfile = await Assert.ThrowsAsync<InvalidOperationException>(() => ProfileLookup.DefaultIdAsync(context, new SignedIn(TestOwner.Id), Ct));
        Assert.Equal("The user has no profile.", noProfile.Message);

        var noUser = await Assert.ThrowsAsync<InvalidOperationException>(() => ProfileLookup.DefaultIdAsync(context, new SignedIn(long.MaxValue), Ct));
        Assert.Equal("The user has no profile.", noUser.Message);
    }

    private sealed record SignedIn(long UserId) : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public string Email => throw new NotSupportedException();

    }
}
