using System.Reflection;
using Anonymization;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Retention.Metadata;

internal sealed class ModelIntrospector : IModelIntrospector
{
    public RetentionModel BuildRetentionModel(IModel model, RetentionModel declared)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(declared);

        List<RetentionRule> rules = declared.Declarations.Select(d => Resolve(model, d)).ToList();
        return new RetentionModel(declared.Declarations, rules);
    }

    private static RetentionRule Resolve(IModel model, RuleDeclaration declaration)
    {
        Type clr = declaration.EntityType;
        IEntityType entityType = model.FindEntityType(clr)
            ?? throw new RetentionConfigurationException($"{clr.Name} is not an entity type in the EF model.");
        IKey primaryKey = entityType.FindPrimaryKey()
            ?? throw new RetentionConfigurationException($"{clr.Name} has no primary key; retention needs a key to batch on.");

        string? keyProperty = null;
        Type? keyClr = null;
        if (primaryKey.Properties.Count == 1)
        {
            keyProperty = primaryKey.Properties[0].Name;
            keyClr = primaryKey.Properties[0].ClrType;
            if (!SupportedKeyTypes.IsSupported(keyClr))
            {
                throw new RetentionConfigurationException(
                    $"{clr.Name}.{keyProperty} has key type {keyClr.Name}; supported single-column key types are {SupportedKeyTypes.Describe()}.");
            }
        }

        PropertyInfo anchor = declaration.Anchor!;
        return new RetentionRule(
            clr,
            clr.Name,
            keyProperty,
            keyClr,
            new RetentionAnchor(anchor, MemberKey.DisplayLabel(anchor), anchor.PropertyType, IsPersisted(entityType, anchor)),
            declaration.Window!.Value,
            declaration.Terminal!.Value,
            declaration.Scrubs.Select(s => new RetentionScrub(
                s.Property,
                s.Property.Name,
                MemberKey.DisplayLabel(s.Property),
                IsPersisted(entityType, s.Property),
                s.Strategy)).ToList(),
            declaration.Citations.ToList(),
            typeof(IAnonymizable).IsAssignableFrom(clr) ? RetentionConstants.AnonymizedAtProperty : null);
    }

    private static bool IsPersisted(IEntityType entityType, PropertyInfo member)
    {
        IProperty? property = entityType.FindProperty(member.Name);
        return property is not null && !property.IsShadowProperty() && property.PropertyInfo is not null;
    }
}
