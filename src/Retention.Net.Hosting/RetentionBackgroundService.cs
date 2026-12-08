using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Retention.Hosting;

public sealed class RetentionBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;
    private readonly RetentionScheduleOptions _schedule;
    private readonly Action<string>? _onWarning;

    public RetentionBackgroundService(
        IServiceScopeFactory scopes,
        TimeProvider time,
        TimeSpan interval,
        RetentionScheduleOptions schedule,
        Action<string>? onWarning)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        _scopes = scopes;
        _time = time;
        _interval = interval;
        _schedule = schedule;
        _onWarning = onWarning;
    }

    private const string SweepFailedWarning = "{0} during retention sweep; sweep continued (ContinueOnError)";

    private const string NotStarted = "The retention service must be started through StartAsync.";

    private PeriodicTimer? _timer;

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _timer = new PeriodicTimer(_interval, _time);
        return base.StartAsync(cancellationToken);
    }

    public override void Dispose()
    {
        _timer?.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        PeriodicTimer timer = _timer ?? throw new InvalidOperationException(NotStarted);
        try
        {
            if (_schedule.RunOnStartup)
            {
                await RunOnceAsync(stoppingToken);
            }

            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunOnceAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
            var sweeper = scope.ServiceProvider.GetRequiredService<IRetentionSweeper>();
            RetentionPlan plan = await sweeper.PlanAsync(ct);
            await sweeper.ExecuteAsync(plan, new ExecuteOptions { Confirm = true }, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (_schedule.ContinueOnError)
        {
            _onWarning?.Invoke(string.Format(System.Globalization.CultureInfo.InvariantCulture, SweepFailedWarning, ex.GetType().Name));
        }
    }
}
