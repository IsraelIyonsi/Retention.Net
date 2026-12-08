using System.Collections;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;

namespace Retention.Engine;

internal sealed class CursorBox<T>(T lastKey)
{
    public T LastKey { get; } = lastKey;
}

internal sealed class CutoffBox<T>(T cutoff)
{
    public T Cutoff { get; } = cutoff;
}

internal sealed class KeysBox<T>(List<T> keys)
{
    public List<T> Keys { get; } = keys;
}

/// <summary>Builds predicates whose varying values ride in boxes so EF turns them into DbParameters, never literals.</summary>
internal static class Predicates
{
    private static readonly MethodInfo StringCompare = typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])!;

    public static Expression<Func<TEntity, bool>> KeyGreaterThan<TEntity>(string keyProperty, Type keyClr, object lastKey)
    {
        ParameterExpression parameter = Expression.Parameter(typeof(TEntity), "e");
        Expression access = Access(parameter, keyProperty, keyClr);
        Expression last = Box(typeof(CursorBox<>), keyClr, Coerce(lastKey, keyClr), nameof(CursorBox<int>.LastKey));
        Expression body;
        if (keyClr == typeof(string))
        {
            body = Expression.GreaterThan(Expression.Call(StringCompare, access, last), Expression.Constant(0));
        }
        else if (keyClr == typeof(Guid))
        {
            body = Expression.GreaterThan(Expression.Call(access, nameof(Guid.CompareTo), null, last), Expression.Constant(0));
        }
        else
        {
            body = Expression.GreaterThan(access, last);
        }

        return Expression.Lambda<Func<TEntity, bool>>(body, parameter);
    }

    public static Expression<Func<TEntity, bool>> AnchorAtOrBefore<TEntity>(string anchorProperty, Type anchorClr, DateTimeOffset cutoff)
    {
        Type underlying = Nullable.GetUnderlyingType(anchorClr) ?? anchorClr;
        object value = underlying == typeof(DateTime) ? (object)cutoff.UtcDateTime : cutoff;
        ParameterExpression parameter = Expression.Parameter(typeof(TEntity), "e");
        Expression bound = Expression.Convert(Box(typeof(CutoffBox<>), underlying, value, nameof(CutoffBox<int>.Cutoff)), anchorClr);
        return Expression.Lambda<Func<TEntity, bool>>(Expression.LessThanOrEqual(Access(parameter, anchorProperty, anchorClr), bound), parameter);
    }

    public static Expression<Func<TEntity, bool>> In<TEntity>(string property, Type propertyClr, IEnumerable<object> values)
    {
        ParameterExpression parameter = Expression.Parameter(typeof(TEntity), "e");
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(propertyClr))!;
        foreach (object value in values)
        {
            list.Add(Coerce(value, propertyClr));
        }

        Type boxType = typeof(KeysBox<>).MakeGenericType(propertyClr);
        object box = Activator.CreateInstance(boxType, list)!;
        MemberExpression keys = Expression.Property(Expression.Constant(box, boxType), nameof(KeysBox<int>.Keys));
        MethodCallExpression contains = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [propertyClr], keys, Access(parameter, property, propertyClr));
        return Expression.Lambda<Func<TEntity, bool>>(contains, parameter);
    }

    public static Expression<Func<TEntity, bool>> IsNull<TEntity>(string property, Type propertyClr)
    {
        ParameterExpression parameter = Expression.Parameter(typeof(TEntity), "e");
        BinaryExpression body = Expression.Equal(Access(parameter, property, propertyClr), Expression.Constant(null, propertyClr));
        return Expression.Lambda<Func<TEntity, bool>>(body, parameter);
    }

    public static Expression<Func<TEntity, object>> Boxed<TEntity>(string property, Type propertyClr)
    {
        ParameterExpression parameter = Expression.Parameter(typeof(TEntity), "e");
        return Expression.Lambda<Func<TEntity, object>>(Expression.Convert(Access(parameter, property, propertyClr), typeof(object)), parameter);
    }

    public static Expression<Func<TEntity, TKey>> Typed<TEntity, TKey>(string property)
    {
        ParameterExpression parameter = Expression.Parameter(typeof(TEntity), "e");
        return Expression.Lambda<Func<TEntity, TKey>>(Access(parameter, property, typeof(TKey)), parameter);
    }

    public static object? Coerce(object? value, Type clr)
    {
        if (value is null)
        {
            return null;
        }

        Type target = Nullable.GetUnderlyingType(clr) ?? clr;
        return target.IsInstanceOfType(value) ? value : Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
    }

    private static MemberExpression Box(Type openBox, Type clr, object? value, string member)
    {
        Type closed = openBox.MakeGenericType(clr);
        object instance = Activator.CreateInstance(closed, value)!;
        return Expression.Property(Expression.Constant(instance, closed), member);
    }

    private static MethodCallExpression Access(ParameterExpression parameter, string property, Type propertyClr) =>
        Expression.Call(typeof(EF), nameof(EF.Property), [propertyClr], parameter, Expression.Constant(property));
}
