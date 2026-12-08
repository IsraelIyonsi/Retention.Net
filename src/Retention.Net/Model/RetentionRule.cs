using System.Reflection;
using Anonymization;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Retention;

public sealed record RetentionAnchor(PropertyInfo Property, string DisplayLabel, Type ClrType, bool Persisted);

public sealed record RetentionScrub(
    PropertyInfo Property,
    string PropertyName,
    string DisplayLabel,
    bool Persisted,
    RetentionStrategy Strategy);

public sealed record RetentionRule(
    Type EntityType,
    string EntityName,
    string? KeyProperty,
    Type? KeyClrType,
    RetentionAnchor Anchor,
    TimeSpan Window,
    RetentionTerminal Terminal,
    IReadOnlyList<RetentionScrub> Scrubs,
    IReadOnlyList<StatuteCitation> Citations,
    string? MarkerProperty);
