using System.Reflection;

namespace Retention;

public static class MemberKey
{
    public static string DisplayLabel(PropertyInfo property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return DisplayLabel(property.DeclaringType?.Name ?? string.Empty, property.Name);
    }

    public static string DisplayLabel(string declaringTypeName, string propertyName) =>
        declaringTypeName + RetentionConstants.DisplayLabelSeparator + propertyName;
}
