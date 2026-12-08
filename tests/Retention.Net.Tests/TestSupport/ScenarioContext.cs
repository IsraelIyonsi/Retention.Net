using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Retention.Metadata;

namespace Retention.Net.Tests.TestSupport;

public sealed class UtcTicksConverter : ValueConverter<DateTimeOffset, long>
{
    public UtcTicksConverter()
        : base(v => v.UtcTicks, v => new DateTimeOffset(v, TimeSpan.Zero))
    {
    }
}

internal sealed class ScenarioKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) =>
        (context.GetType(), ((ScenarioContext)context).CacheKey, designTime);
}

internal sealed class ScenarioContext : DbContext
{
    private readonly Action<ModelBuilder> _configure;
    private readonly SqliteConnection _connection;
    private readonly bool _tickConverter;

    private ScenarioContext(DbContextOptions options, string cacheKey, Action<ModelBuilder> configure, SqliteConnection connection, bool tickConverter)
        : base(options)
    {
        CacheKey = cacheKey;
        _configure = configure;
        _connection = connection;
        _tickConverter = tickConverter;
    }

    public string CacheKey { get; }

    public IModel DesignModel => ModelAccess.DesignTimeModel(this);

    public static ScenarioContext Create(
        Action<ModelBuilder> configure,
        bool createSchema = true,
        bool tickConverter = true,
        params IInterceptor[] interceptors)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        using (SqliteCommand pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys = ON;";
            pragma.ExecuteNonQuery();
        }

        DbContextOptionsBuilder<ScenarioContext> builder = new DbContextOptionsBuilder<ScenarioContext>()
            .UseSqlite(connection)
            .ReplaceService<IModelCacheKeyFactory, ScenarioKeyFactory>();
        if (interceptors.Length > 0)
        {
            builder.AddInterceptors(interceptors);
        }

        var context = new ScenarioContext(builder.Options, Guid.NewGuid().ToString("N"), configure, connection, tickConverter);
        if (createSchema)
        {
            context.Database.EnsureCreated();
        }

        return context;
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        if (_tickConverter)
        {
            configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcTicksConverter>();
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder) => _configure(modelBuilder);

    public override void Dispose()
    {
        base.Dispose();
        _connection.Dispose();
    }
}
