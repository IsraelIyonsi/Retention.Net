using Anonymization;
using Microsoft.EntityFrameworkCore;
using Retention.Net.Tests.TestModel;

namespace Retention.Net.Tests.TestSupport;

internal sealed class Harness : IDisposable
{
    public static readonly byte[] HashKey = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    public static readonly byte[] HashSalt = [1, 2, 3, 4, 5, 6, 7, 8];

    private Harness(ScenarioContext db, Func<RetentionModelProvider> models, Sequencer sequencer)
    {
        Db = db;
        _models = new Lazy<RetentionModelProvider>(models);
        Sequence = sequencer;
    }

    public ScenarioContext Db { get; }

    private readonly Lazy<RetentionModelProvider> _models;

    public RetentionModelProvider Models => _models.Value;

    public Sequencer Sequence { get; }

    public CommandLogInterceptor Commands { get; private init; } = new();

    public CommitLogInterceptor Commits { get; private init; } = new();

    public RecordingSink Sink { get; } = new();

    public MutableTimeProvider Clock { get; } = new(Fixed.AsOf);

    public IRetentionLegalHold Hold { get; set; } = new NullRetentionLegalHold();

    public HashStrategy Hash { get; } = new(HashKey, HashSalt);

    public List<string> Warnings { get; private set; } = new();

    public RetentionOptions Options { get; private init; } = new();

    public ISweepLock? SweepLock { get; set; }

    public RetentionStrategyFactory? Strategies { get; set; }

    public RetentionSweeper Sweeper => new(
        Db,
        Models,
        Strategies ?? new RetentionStrategyFactory(Hash),
        Options,
        Hold,
        SweepLock ??= new NullSweepLock(Options.OnWarning),
        Sink,
        Clock);

    public static Harness Create(
        Action<RetentionModelBuilder> declare,
        Action<ModelBuilder>? model = null,
        Action<DbContext>? seed = null,
        AnalyzerOptions? analyzer = null,
        Action<RetentionOptions>? configure = null,
        bool tickConverter = true)
    {
        var sequencer = new Sequencer();
        var commands = new CommandLogInterceptor(sequencer);
        var commits = new CommitLogInterceptor();
        ScenarioContext db = ScenarioContext.Create(model ?? StandardModel.Configure, true, tickConverter, commands, commits);
        var builder = new RetentionModelBuilder();
        declare(builder);
        var options = new RetentionOptions();
        configure?.Invoke(options);
        var warnings = new List<string>();
        Action<string>? user = options.OnWarning;
        options.OnWarning = message =>
        {
            warnings.Add(message);
            user?.Invoke(message);
        };
        var harness = new Harness(db, () => RetentionModelProvider.ForContext(db, builder.Build(), analyzer ?? options.ToAnalyzerOptions()), sequencer)
        {
            Commands = commands,
            Commits = commits,
            Options = options,
        };
        harness.BindWarnings(warnings);
        seed?.Invoke(db);
        db.ChangeTracker.Clear();
        commands.Commands.Clear();
        commits.Reset();
        return harness;
    }

    public void Dispose() => Db.Dispose();

    private void BindWarnings(List<string> shared) => Warnings = shared;
}
