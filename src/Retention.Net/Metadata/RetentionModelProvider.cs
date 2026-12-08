using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Retention.Metadata;

namespace Retention;

internal sealed record ResolvedRetention(IModel Model, RetentionModel Retention, SoundnessReport Report);

/// <summary>Builds and caches the resolved retention model and its soundness report, and applies the fail-closed policy.</summary>
public sealed class RetentionModelProvider
{
    private readonly Lazy<ResolvedRetention> _resolved;

    public RetentionModelProvider(Func<IModel> modelFactory, RetentionModel declarations, AnalyzerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(modelFactory);
        ArgumentNullException.ThrowIfNull(declarations);
        Options = options ?? new AnalyzerOptions();
        _resolved = new Lazy<ResolvedRetention>(
            () =>
            {
                IModel model = modelFactory();
                RetentionModel resolved = new ModelIntrospector().BuildRetentionModel(model, declarations);
                return new ResolvedRetention(model, resolved, SoundnessAnalyzer.Analyze(model, resolved));
            },
            LazyThreadSafetyMode.PublicationOnly);
    }

    public AnalyzerOptions Options { get; }

    public static RetentionModelProvider ForContext(DbContext context, RetentionModel declarations, AnalyzerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new RetentionModelProvider(() => ModelAccess.DesignTimeModel(context), declarations, options);
    }

    public RetentionModel GetRetentionModel() => _resolved.Value.Retention;

    public SoundnessReport GetReport() => _resolved.Value.Report;

    /// <summary>Throws <see cref="SoundnessGapException"/> per the configured fail-closed policy.</summary>
    public void Validate() => SoundnessAnalyzer.Enforce(_resolved.Value.Report, Options);

    internal ResolvedRetention Require()
    {
        ResolvedRetention resolved = _resolved.Value;
        SoundnessAnalyzer.Enforce(resolved.Report, Options);
        return resolved;
    }
}
