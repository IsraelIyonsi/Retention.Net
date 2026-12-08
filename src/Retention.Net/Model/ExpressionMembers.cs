using System.Linq.Expressions;
using System.Reflection;

namespace Retention;

internal static class ExpressionMembers
{
    public static PropertyInfo Property<TSource, TValue>(Expression<Func<TSource, TValue>> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        Expression body = selector.Body;
        while (body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } unary)
        {
            body = unary.Operand;
        }

        if (body is MemberExpression { Member: PropertyInfo property, Expression: ParameterExpression } && property.DeclaringType is not null)
        {
            return property;
        }

        throw new RetentionConfigurationException(
            $"The expression '{selector}' must select a property directly off the entity (for example x => x.Email); nested members are not supported.");
    }
}
