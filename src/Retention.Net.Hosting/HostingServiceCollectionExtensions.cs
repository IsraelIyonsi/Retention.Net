using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Retention.Hosting;

public static class HostingServiceCollectionExtensions
{
    public static IServiceCollection AddRetentionBackgroundService<TContext>(
        this IServiceCollection services,
        TimeSpan interval,
        Action<RetentionScheduleOptions>? configure = null)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        var schedule = new RetentionScheduleOptions();
        configure?.Invoke(schedule);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IHostedService>(sp => new RetentionBackgroundService(
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<TimeProvider>(),
            interval,
            schedule,
            sp.GetService<RetentionOptions>()?.OnWarning));
        return services;
    }
}
