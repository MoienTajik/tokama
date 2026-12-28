using Tokama.Features.Digests;
using Tokama.Features.Digests.Run;
using Tokama.Shared.Ai;

namespace Tokama.Tests.Features.Digests.Run;

public sealed class RetryPolicyTests
{
    private const string _p = "anthropic";

    private static readonly TimeSpan _plenty = TimeSpan.FromMinutes(10);

    private static int? Seconds(AiException e, bool retryUsed = false, TimeSpan? remaining = null) =>
        (int?)RetryPolicy.WaitFor(e, retryUsed, remaining ?? _plenty)?.TotalSeconds;

    [Fact]
    public void Only_a_failure_that_cost_nothing_and_may_pass_is_retried()
    {
        Assert.Equal(7, Seconds(new AiRateLimitedException(_p, TimeSpan.FromSeconds(7))));
        Assert.Equal(60, Seconds(new AiRateLimitedException(_p, TimeSpan.FromSeconds(60))));
        Assert.Equal(5, Seconds(new AiRateLimitedException(_p, null)));
        Assert.Null(Seconds(new AiRateLimitedException(_p, TimeSpan.FromSeconds(61))));
        Assert.Equal(5, Seconds(new AiOverloadedException(_p)));
        Assert.Equal(5, Seconds(new AiProviderErrorException(_p, 500)));
        Assert.Equal(5, Seconds(new AiProviderErrorException(_p, 599)));
        Assert.Null(Seconds(new AiProviderErrorException(_p, 400)));
        Assert.Null(Seconds(new AiProviderErrorException(_p, null))); // no response: it may have been billed
        Assert.Null(Seconds(new AiTimeoutException(_p)));
        Assert.Null(Seconds(new AiQuotaExhaustedException(_p)));
        Assert.Null(Seconds(new AiOverloadedException(_p), retryUsed: true));
        Assert.Null(Seconds(new AiOverloadedException(_p), remaining: TimeSpan.FromSeconds(5)));
    }

    /// <summary>The strings are stored and other slices key off them.</summary>
    [Fact]
    public void Each_provider_failure_has_one_stored_error_kind()
    {
        (AiException Failure, string Kind)[] table =
        [
            (new AiInvalidKeyException(_p), "key_invalid"),
            (new AiPermissionDeniedException(_p), "ai_permission_denied"),
            (new AiQuotaExhaustedException(_p), "ai_quota_exhausted"),
            (new AiRateLimitedException(_p, null), "ai_rate_limited"),
            (new AiOverloadedException(_p), "ai_overloaded"),
            (new AiContextTooLongException(_p), "window_too_large"),
            (new AiTimeoutException(_p), "timeout"),
            (new AiProviderErrorException(_p, 500), "ai_error"),
        ];

        Assert.All(table, row => Assert.Equal(row.Kind, DigestErrorKinds.From(row.Failure)));
    }
}
