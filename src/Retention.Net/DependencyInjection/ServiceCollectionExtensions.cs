using Anonymization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Retention.Metadata;

namespace Retention;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the sweeper, model provider and the null legal hold, sweep lock and evidence sink defaults. Every default is
    /// a TryAdd, so a consumer registration wins. The default lock is a pinned singleton so it warns once per process.
    /// Register a <see cref="HashStrategy"/> through <see cref="AddRetentionHash"/> if you use the Hash scrub.
    /// </summary>
    public static IServiceCollection AddRetention<TContext>(this IServiceCollection services, Action<RetentionOptions>? configure = null)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new RetentionOptions();
        configure?.Invoke(options);
        services.TryAddSingleton(options);
        DeclarationsOf(services);

        services.TryAddSingleton<IRetentionLegalHold, NullRetentionLegalHold>();
        services.TryAddSingleton<ISweepLock>(sp => new NullSweepLock(sp.GetRequiredService<RetentionOptions>().OnWarning));
        services.TryAddSingleton<IRetentionEvidenceSink, NullRetentionEvidenceSink>();
        services.TryAddSingleton(sp => new RetentionModelProvider(
            () =>
            {
                using IServiceScope scope = sp.CreateScope();
                return ModelAccess.DesignTimeModel(scope.ServiceProvider.GetRequiredService<TContext>());
            },
            sp.GetRequiredService<RetentionModelBuilder>().Build(),
            sp.GetRequiredService<RetentionOptions>().ToAnalyzerOptions()));
        services.TryAddScoped(sp => new RetentionStrategyFactory(sp.GetService<HashStrategy>()));
        services.TryAddScoped<IRetentionSweeper>(sp => new RetentionSweeper(
            sp.GetRequiredService<TContext>(),
            sp.GetRequiredService<RetentionModelProvider>(),
            sp.GetRequiredService<RetentionStrategyFactory>(),
            sp.GetRequiredService<RetentionOptions>(),
            sp.GetRequiredService<IRetentionLegalHold>(),
            sp.GetRequiredService<ISweepLock>(),
            sp.GetRequiredService<IRetentionEvidenceSink>(),
            sp.GetService<TimeProvider>()));
        return services;
    }

    /// <summary>Fluent declaration surface. May be called several times; declarations accumulate.</summary>
    public static IServiceCollection AddRetentionModel<TContext>(this IServiceCollection services, Action<RetentionModelBuilder> build)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(build);

        build(DeclarationsOf(services));
        return services;
    }

    public static IServiceCollection AddRetentionLegalHold<THold>(this IServiceCollection services)
        where THold : class, IRetentionLegalHold
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Replace(ServiceDescriptor.Singleton<IRetentionLegalHold, THold>());
        return services;
    }

    public static IServiceCollection AddRetentionEvidenceSink<TSink>(this IServiceCollection services)
        where TSink : class, IRetentionEvidenceSink
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Replace(ServiceDescriptor.Singleton<IRetentionEvidenceSink, TSink>());
        return services;
    }

    /// <summary>Registers a sweep lock as a singleton. Register your own descriptor for a different lifetime.</summary>
    public static IServiceCollection AddRetentionSweepLock<TLock>(this IServiceCollection services)
        where TLock : class, ISweepLock
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Replace(ServiceDescriptor.Singleton<ISweepLock, TLock>());
        return services;
    }

    public static IServiceCollection AddRetentionHash(this IServiceCollection services, HashStrategy hashStrategy)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(hashStrategy);
        services.Replace(ServiceDescriptor.Singleton(hashStrategy));
        return services;
    }

    /// <summary>
    /// Runs the soundness analyzer eagerly (call once at startup). Honours <see cref="RetentionOptions.ValidateModelOnStartup"/>
    /// and throws <see cref="SoundnessGapException"/> per the fail-closed policy.
    /// </summary>
    public static IServiceProvider ValidateRetention(this IServiceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (provider.GetRequiredService<RetentionOptions>().ValidateModelOnStartup)
        {
            provider.GetRequiredService<RetentionModelProvider>().Validate();
        }

        return provider;
    }

    private static RetentionModelBuilder DeclarationsOf(IServiceCollection services)
    {
        ServiceDescriptor? existing = services.LastOrDefault(d => d.ServiceType == typeof(RetentionModelBuilder));
        if (existing?.ImplementationInstance is RetentionModelBuilder builder)
        {
            return builder;
        }

        var created = new RetentionModelBuilder();
        services.AddSingleton(created);
        return created;
    }
}
