using Anonymization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Retention.Net.Tests.TestModel;
using Retention.Net.Tests.TestSupport;

namespace Retention.Net.Tests.DiAndStatutesTests;

public sealed class DiContext(DbContextOptions<DiContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => StandardModel.Configure(modelBuilder);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcTicksConverter>();
}

public sealed class OtherHold : IRetentionLegalHold
{
    public ValueTask<IReadOnlyCollection<object>> FilterHeldAsync(Type entityType, IReadOnlyCollection<object> candidateKeys, CancellationToken ct = default) =>
        ValueTask.FromResult<IReadOnlyCollection<object>>(Array.Empty<object>());
}

public sealed class OtherLock : ISweepLock
{
    public ValueTask<ISweepLockHandle?> TryAcquireAsync(string resource, CancellationToken ct = default) => ValueTask.FromResult<ISweepLockHandle?>(null);
}

public sealed class OtherSink : IRetentionEvidenceSink
{
    public ValueTask RecordAsync(RetentionReceipt receipt, CancellationToken ct = default) => ValueTask.CompletedTask;
}

public class DiTests
{
    private static ServiceCollection Base()
    {
        var services = new ServiceCollection();
        services.AddDbContext<DiContext>(o => o.UseSqlite("DataSource=:memory:"));
        return services;
    }

    private static ServiceProvider Build(IServiceCollection services) =>
        services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

    [Fact]
    public void Di_Registers_Defaults()
    {
        ServiceCollection services = Base();
        services.AddRetention<DiContext>();
        using ServiceProvider provider = Build(services);
        using IServiceScope scope = provider.CreateScope();

        Assert.IsType<RetentionSweeper>(scope.ServiceProvider.GetRequiredService<IRetentionSweeper>());
        Assert.IsType<NullRetentionLegalHold>(scope.ServiceProvider.GetRequiredService<IRetentionLegalHold>());
        Assert.IsType<NullSweepLock>(scope.ServiceProvider.GetRequiredService<ISweepLock>());
        Assert.IsType<NullRetentionEvidenceSink>(scope.ServiceProvider.GetRequiredService<IRetentionEvidenceSink>());
        RetentionOptions options = scope.ServiceProvider.GetRequiredService<RetentionOptions>();
        Assert.Equal((RetentionConstants.DefaultBatchSize, RetentionConstants.DefaultLockResource, true), (options.BatchSize, options.LockResource, options.FailClosedStructural));
        Assert.Equal((500, "retention-sweep"), (options.BatchSize, options.LockResource));
    }

    [Fact]
    public void Di_NullSweepLock_Is_Singleton()
    {
        ServiceCollection services = Base();
        services.AddRetention<DiContext>();
        using ServiceProvider provider = Build(services);

        ISweepLock fromRoot = provider.GetRequiredService<ISweepLock>();
        using IServiceScope first = provider.CreateScope();
        using IServiceScope second = provider.CreateScope();

        Assert.Same(fromRoot, provider.GetRequiredService<ISweepLock>());
        Assert.Same(fromRoot, first.ServiceProvider.GetRequiredService<ISweepLock>());
        Assert.Same(fromRoot, second.ServiceProvider.GetRequiredService<ISweepLock>());
        Assert.NotSame(first.ServiceProvider.GetRequiredService<IRetentionSweeper>(), second.ServiceProvider.GetRequiredService<IRetentionSweeper>());
        Assert.Same(first.ServiceProvider.GetRequiredService<IRetentionSweeper>(), first.ServiceProvider.GetRequiredService<IRetentionSweeper>());
    }

    [Fact]
    public void Di_Override_Wins()
    {
        foreach (bool overrideFirst in new[] { true, false })
        {
            ServiceCollection services = Base();
            if (overrideFirst)
            {
                services.AddRetentionLegalHold<OtherHold>().AddRetentionSweepLock<OtherLock>().AddRetentionEvidenceSink<OtherSink>();
            }

            services.AddRetention<DiContext>();
            if (!overrideFirst)
            {
                services.AddRetentionLegalHold<OtherHold>().AddRetentionSweepLock<OtherLock>().AddRetentionEvidenceSink<OtherSink>();
            }

            using ServiceProvider provider = Build(services);

            Assert.IsType<OtherHold>(provider.GetRequiredService<IRetentionLegalHold>());
            Assert.IsType<OtherLock>(provider.GetRequiredService<ISweepLock>());
            Assert.IsType<OtherSink>(provider.GetRequiredService<IRetentionEvidenceSink>());
        }
    }

    [Fact]
    public void Di_Hash_Registration_Reaches_The_Strategy_Factory()
    {
        var hash = new HashStrategy(Harness.HashKey, Harness.HashSalt);
        ServiceCollection services = Base();
        services.AddRetention<DiContext>().AddRetentionHash(hash);
        using ServiceProvider provider = Build(services);
        using IServiceScope scope = provider.CreateScope();

        IAnonymizationStrategy created = scope.ServiceProvider.GetRequiredService<RetentionStrategyFactory>().Create(RetentionStrategy.Hash);

        Assert.Same(hash, created);
    }

    [Fact]
    public void Di_Model_Declarations_Accumulate_And_Validate()
    {
        ServiceCollection services = Base();
        services.AddRetentionModel<DiContext>(b => b.Retain<AuditBlob>().Anchor(x => x.CreatedAt).For(1.Days()).ThenDelete());
        services.AddRetention<DiContext>();
        services.AddRetentionModel<DiContext>(b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(2.Days()).ThenDelete());
        using ServiceProvider provider = Build(services);

        provider.ValidateRetention();

        RetentionModel model = provider.GetRequiredService<RetentionModelProvider>().GetRetentionModel();
        Assert.Equal(new[] { "AuditBlob", "Invoice" }, model.Rules.Select(r => r.EntityName).OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Di_ValidateRetention_Throws_On_Gaps_And_Honours_The_Startup_Switch()
    {
        ServiceCollection sound = Base();
        sound.AddRetentionModel<DiContext>(b => b.Retain<Invoice>().Anchor(x => x.IssuedAt).For(1.Days()).ThenAnonymize(x => x.Note, RetentionStrategy.Redact).KeepRow());
        sound.AddRetention<DiContext>();
        using ServiceProvider provider = Build(sound);
        provider.ValidateRetention();

        ServiceCollection broken = Base();
        broken.AddRetentionModel<DiContext>(b => b.Retain<Orphan>().Anchor(x => x.At).For(1.Days()).ThenDelete());
        broken.AddRetention<DiContext>();
        using ServiceProvider brokenProvider = Build(broken);
        Assert.Throws<RetentionConfigurationException>(() => brokenProvider.ValidateRetention());

        ServiceCollection off = Base();
        off.AddRetentionModel<DiContext>(b => b.Retain<Orphan>().Anchor(x => x.At).For(1.Days()).ThenDelete());
        off.AddRetention<DiContext>(o => o.ValidateModelOnStartup = false);
        using ServiceProvider offProvider = Build(off);
        Assert.Same(offProvider, offProvider.ValidateRetention());
    }
}

public class Orphan
{
    public int Id { get; set; }

    public DateTimeOffset At { get; set; }
}
