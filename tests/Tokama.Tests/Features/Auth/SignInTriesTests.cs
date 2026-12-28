using Microsoft.Extensions.Time.Testing;
using Tokama.Features.Auth;

namespace Tokama.Tests.Features.Auth;

public sealed class SignInTriesTests
{
    private static readonly TimeSpan _window = TimeSpan.FromMinutes(15);
    private static readonly Guid _known = new("11111111111111111111111111111111");

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero));
    private readonly SignInTries _tries;

    public SignInTriesTests() => _tries = new SignInTries(_clock);

    [Fact]
    public void The_sixth_try_from_an_address_waits_until_the_first_one_ends()
    {
        for (var i = 0; i < 5; i++)
        {
            Assert.NotNull(_tries.Take(null, "a", out _));
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Null(_tries.Take(null, "a", out var wait));
        Assert.Equal(TimeSpan.FromMinutes(10), wait);
        Assert.NotNull(_tries.Take(null, "b", out _));

        _clock.Advance(wait);
        Assert.NotNull(_tries.Take(null, "a", out _));
        Assert.Null(_tries.Take(null, "a", out wait));
        Assert.Equal(TimeSpan.FromMinutes(1), wait);
    }

    [Fact]
    public void Strangers_share_thirty_and_a_known_browser_still_has_its_own_ten()
    {
        for (var i = 0; i < 30; i++)
        {
            Assert.NotNull(_tries.Take(null, "address" + (i / 5), out _));
        }

        Assert.Null(_tries.Take(null, "a new address", out var wait));
        Assert.Equal(_window, wait);
        for (var i = 0; i < 10; i++)
        {
            Assert.NotNull(_tries.Take(_known, "address0", out _));
        }

        Assert.Null(_tries.Take(_known, "a new address", out _));
        Assert.NotNull(_tries.Take(Guid.NewGuid(), "address0", out _));
    }

    [Fact]
    public void A_try_that_is_given_back_does_not_count_and_frees_no_other()
    {
        var taken = Enumerable.Range(0, 5).Select(i => _tries.Take(null, "a", out var wait)!).ToList();

        _tries.GiveBack(taken[4]);
        _tries.GiveBack(taken[4]);

        Assert.NotNull(_tries.Take(null, "a", out _));
        Assert.Null(_tries.Take(null, "a", out _));
    }

    [Fact]
    public async Task Many_tries_at_the_same_moment_get_no_more_than_five()
    {
        var taken = await Task.WhenAll(Enumerable.Range(0, 40).Select(i => Task.Run(() => _tries.Take(null, "a", out var wait))));

        Assert.Equal(5, taken.Count(t => t is not null));
    }

    [Fact]
    public void Asking_how_long_takes_nothing()
    {
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(TimeSpan.Zero, _tries.Wait(null, "a"));
        }

        Assert.NotNull(_tries.Take(null, "a", out _));
    }
}
