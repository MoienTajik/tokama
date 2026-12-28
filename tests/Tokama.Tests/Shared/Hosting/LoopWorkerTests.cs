using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Tokama.Shared.Hosting;

namespace Tokama.Tests.Shared.Hosting;

public sealed class LoopWorkerTests
{
    private static readonly TimeSpan _idle = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Runs_again_at_once_after_work_and_waits_IdleDelay_after_none()
    {
        var results = new Queue<bool>([true, true, false, false]);
        await using var harness = new Harness(results.Dequeue);

        await harness.StartAsync();
        await harness.WaitForWaitsAsync(1);
        Assert.Equal(3, harness.Runs);

        await harness.AdvanceAsync(_idle - TimeSpan.FromSeconds(1));
        Assert.Equal(3, harness.Runs);

        harness.Clock.Advance(TimeSpan.FromSeconds(1));
        await harness.WaitForWaitsAsync(2);
        Assert.Equal(4, harness.Runs);
    }

    [Fact]
    public async Task Failure_is_logged_backed_off_and_the_loop_continues()
    {
        var calls = 0;
        await using var harness = new Harness(() => ++calls <= 2 ? throw new InvalidOperationException("boom") : false);

        await harness.StartAsync();
        await harness.WaitForWaitsAsync(1);
        Assert.Single(harness.Errors);

        // First failure waits IdleDelay * 2.
        await harness.AdvanceAsync(_idle * 2 - TimeSpan.FromSeconds(1));
        Assert.Equal(1, harness.Runs);
        harness.Clock.Advance(TimeSpan.FromSeconds(1));
        await harness.WaitForWaitsAsync(2);
        Assert.Equal(2, harness.Errors.Count);

        // Second failure waits IdleDelay * 4; then the loop runs again and succeeds.
        harness.Clock.Advance(_idle * 4);
        await harness.WaitForWaitsAsync(3);
        Assert.Equal(3, harness.Runs);
        Assert.Equal(2, harness.Errors.Count);
    }

    [Fact]
    public async Task Backoff_is_capped_at_five_minutes()
    {
        await using var harness = new Harness(() => throw new InvalidOperationException("boom"), TimeSpan.FromMinutes(2));

        await harness.StartAsync();
        await harness.WaitForWaitsAsync(1);

        harness.Clock.Advance(TimeSpan.FromMinutes(4));   // 2 min * 2
        await harness.WaitForWaitsAsync(2);

        await harness.AdvanceAsync(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));   // 2 min * 4 = 8 min, capped
        Assert.Equal(2, harness.Runs);
        harness.Clock.Advance(TimeSpan.FromSeconds(1));
        await harness.WaitForWaitsAsync(3);
        Assert.Equal(3, harness.Runs);
    }

    [Theory]
    [InlineData(false, 45, false)]
    [InlineData(true, 44, false)]   // a long digest run is not a stuck worker
    [InlineData(true, 45, true)]
    public async Task A_worker_is_late_after_too_long_without_a_success(bool fails, int minutes, bool late)
    {
        await using var harness = new Harness(() => fails ? throw new InvalidOperationException("boom") : false);
        await harness.StartAsync();
        await harness.WaitForWaitsAsync(1);
        Assert.Empty(harness.Pulse.Late());

        harness.Clock.Advance(_idle + TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(1));
        await harness.WaitForWaitsAsync(2);

        Assert.Equal(late ? [nameof(TestWorker)] : [], harness.Pulse.Late());
    }

    [Fact]
    public async Task A_long_wait_between_passes_does_not_make_a_worker_late()
    {
        await using var harness = new Harness(() => false, TimeSpan.FromHours(6));
        await harness.StartAsync();
        await harness.WaitForWaitsAsync(1);

        await harness.AdvanceAsync(TimeSpan.FromMinutes(46));

        Assert.Empty(harness.Pulse.Late());
    }

    [Fact]
    public async Task Cancellation_stops_the_loop_quietly()
    {
        await using var harness = new Harness(() => false);

        await harness.StartAsync();
        await harness.WaitForWaitsAsync(1);
        await harness.Worker.StopAsync(CancellationToken.None);

        Assert.True(harness.Worker.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Empty(harness.Errors);
    }

    /// <summary>Counts the waits the worker starts, so a test advances the clock only once the worker is waiting.</summary>
    private sealed class CountingClock : FakeTimeProvider
    {
        private int _timers;

        public int Timers => Volatile.Read(ref _timers);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            Interlocked.Increment(ref _timers);
            return timer;
        }
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly ServiceProvider _services;

        public Harness(Func<bool> step, TimeSpan? idle = null)
        {
            _services = new ServiceCollection().AddSingleton<TimeProvider>(Clock).AddSingleton<WorkerPulse>().BuildServiceProvider();
            Worker = new TestWorker(_services.GetRequiredService<IServiceScopeFactory>(), Clock, new ErrorLog(Errors), idle ?? _idle, step);
        }

        public WorkerPulse Pulse => _services.GetRequiredService<WorkerPulse>();

        public CountingClock Clock { get; } = new();

        public List<Exception> Errors { get; } = [];

        public TestWorker Worker { get; }

        public int Runs => Worker.Runs;

        public Task StartAsync() => Worker.StartAsync(CancellationToken.None);

        public async Task WaitForWaitsAsync(int count)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (Clock.Timers < count)
            {
                await Task.Delay(5, timeout.Token);
            }
        }

        /// <summary>Advances the clock by an amount that must not release the worker, then gives it time to misbehave.</summary>
        public async Task AdvanceAsync(TimeSpan amount)
        {
            Clock.Advance(amount);
            await Task.Delay(50);
        }

        public async ValueTask DisposeAsync()
        {
            await Worker.StopAsync(CancellationToken.None);
            _services.Dispose();
        }
    }

    private sealed class TestWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger logger, TimeSpan idle, Func<bool> step)
        : LoopWorker(scopes, time, logger)
    {
        private int _runs;

        public int Runs => Volatile.Read(ref _runs);

        protected override TimeSpan IdleDelay => idle;

        protected override Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken ct)
        {
            try
            {
                return Task.FromResult(step());
            }
            finally
            {
                Interlocked.Increment(ref _runs);
            }
        }
    }

    private sealed class ErrorLog(List<Exception> errors) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error && exception is not null)
            {
                lock (errors)
                {
                    errors.Add(exception);
                }
            }
        }
    }
}
