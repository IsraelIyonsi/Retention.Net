using Anonymization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Retention.Hosting;

namespace Retention.Net.Hosting.Tests;

public sealed class HostContext(DbContextOptions<HostContext> options) : DbContext(options);

public class RetentionBackgroundServiceTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private sealed class RecordingSweeper : IRetentionSweeper
    {
        private readonly SemaphoreSlim _signal = new(0);
        private readonly int _failOnCall;
        private int _calls;

        public RecordingSweeper(int failOnCall = 0) => _failOnCall = failOnCall;

        public int Calls => Volatile.Read(ref _calls);

        public int Successes { get; private set; }

        public List<bool> Confirms { get; } = new();

        public Task<RetentionPlan> PlanAsync(CancellationToken ct = default) =>
            Task.FromResult(new RetentionPlan(RetentionConstants.PlanSchemaVersion, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, [], [], [], []));

        public Task<RetentionReceipt> ExecuteAsync(RetentionPlan plan, ExecuteOptions options, CancellationToken ct = default)
        {
            int call = Interlocked.Increment(ref _calls);
            Confirms.Add(options.Confirm);
            if (call == _failOnCall)
            {
                throw new InvalidOperationException("injected sweep failure");
            }

            Successes++;
            _signal.Release();
            return Task.FromResult(new RetentionReceipt(RetentionConstants.ReceiptSchemaVersion, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, RetentionOutcome.NothingToSweep, [], []));
        }

        public Task SignalAsync() => _signal.WaitAsync(Limit);
    }

    private sealed class Host : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;

        public Host(RecordingSweeper sweeper, Action<RetentionScheduleOptions>? configure = null)
        {
            Clock = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
            var services = new ServiceCollection();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddScoped<IRetentionSweeper>(_ => sweeper);
            services.AddSingleton(new RetentionOptions { OnWarning = message =>
            {
                Warnings.Add(message);
                WarningSignal.Release();
            } });
            services.AddRetentionBackgroundService<HostContext>(Interval, configure);
            _provider = services.BuildServiceProvider();
            Service = _provider.GetServices<IHostedService>().OfType<RetentionBackgroundService>().Single();
        }

        public FakeTimeProvider Clock { get; }

        public RetentionBackgroundService Service { get; }

        public List<string> Warnings { get; } = new();

        public SemaphoreSlim WarningSignal { get; } = new(0);

        public async ValueTask DisposeAsync()
        {
            await Service.StopAsync(CancellationToken.None);
            await _provider.DisposeAsync();
        }
    }

    [Fact]
    public async Task BackgroundService_Fires_On_Interval()
    {
        var sweeper = new RecordingSweeper();
        await using var host = new Host(sweeper);
        await host.Service.StartAsync(CancellationToken.None);

        host.Clock.Advance(Interval / 2);
        Assert.Equal(0, sweeper.Calls);
        host.Clock.Advance(Interval / 2);
        await sweeper.SignalAsync();
        Assert.Equal(1, sweeper.Calls);
        for (int i = 2; i <= 3; i++)
        {
            host.Clock.Advance(Interval);
            await sweeper.SignalAsync();
        }

        Assert.Equal(3, sweeper.Calls);
        Assert.Equal(new[] { true, true, true }, sweeper.Confirms.ToArray());
    }

    [Fact]
    public async Task BackgroundService_RunOnStartup_Runs_Immediately()
    {
        var sweeper = new RecordingSweeper();
        await using var host = new Host(sweeper, o => o.RunOnStartup = true);

        await host.Service.StartAsync(CancellationToken.None);
        await sweeper.SignalAsync();

        Assert.Equal(1, sweeper.Calls);
        Assert.True(sweeper.Confirms[0]);
        host.Clock.Advance(Interval - TimeSpan.FromTicks(1));
        Assert.Equal(1, sweeper.Calls);
    }

    [Fact]
    public async Task BackgroundService_ContinueOnError_Keeps_Looping()
    {
        var sweeper = new RecordingSweeper(failOnCall: 1);
        await using var host = new Host(sweeper);
        await host.Service.StartAsync(CancellationToken.None);

        host.Clock.Advance(Interval);
        await host.WarningSignal.WaitAsync(Limit);
        host.Clock.Advance(Interval);
        await sweeper.SignalAsync();
        host.Clock.Advance(Interval);
        await sweeper.SignalAsync();

        Assert.Equal((3, 2), (sweeper.Calls, sweeper.Successes));
        string warning = Assert.Single(host.Warnings);
        Assert.Equal("InvalidOperationException during retention sweep; sweep continued (ContinueOnError)", warning);
        Assert.DoesNotContain("injected sweep failure", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BackgroundService_ContinueOnError_False_Faults_The_Loop()
    {
        var sweeper = new RecordingSweeper(failOnCall: 1);
        await using var host = new Host(sweeper, o => o.ContinueOnError = false);
        await host.Service.StartAsync(CancellationToken.None);

        host.Clock.Advance(Interval);
        Task executing = host.Service.ExecuteTask!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => executing.WaitAsync(Limit));

        Assert.Equal(1, sweeper.Calls);
        Assert.Empty(host.Warnings);
    }

    [Fact]
    public async Task BackgroundService_Cancellation_Stops_Cleanly()
    {
        var sweeper = new RecordingSweeper();
        await using var host = new Host(sweeper);
        await host.Service.StartAsync(CancellationToken.None);
        host.Clock.Advance(Interval);
        await sweeper.SignalAsync();

        await host.Service.StopAsync(CancellationToken.None);
        host.Clock.Advance(Interval * 3);

        Assert.True(host.Service.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Equal(1, sweeper.Calls);
        Assert.Empty(host.Warnings);
    }

    [Fact]
    public void AddRetentionBackgroundService_Rejects_NonPositive_Interval()
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentOutOfRangeException>(() => services.AddRetentionBackgroundService<HostContext>(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => services.AddRetentionBackgroundService<HostContext>(TimeSpan.FromSeconds(-1)));
    }
}
