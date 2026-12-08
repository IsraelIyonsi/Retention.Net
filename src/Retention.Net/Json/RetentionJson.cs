using System.Text.Json;
using System.Text.Json.Serialization;

namespace Retention;

/// <summary>Shared JSON options for the chained receipt. Enums serialize as names.</summary>
public static class RetentionJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static byte[] SerializeToUtf8Bytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);
}
