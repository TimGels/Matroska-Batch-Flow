using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MatroskaBatchFlow.Core.Converters.JsonConverters;

/// <summary>
/// Reads text from MediaInfo's JSON output.
/// </summary>
/// <remarks>
/// MediaInfo writes text that contains a tab as an object with a Base64 value, for example
/// <c>{"@dt":"binary.base64","#value":"dGFiCWhlcmU="}</c>.
/// </remarks>
internal sealed class MediaInfoTextJsonConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
            return reader.GetString();

        using var document = JsonDocument.ParseValue(ref reader);
        if (!document.RootElement.TryGetProperty("#value", out var value) || !value.TryGetBytesFromBase64(out var bytes))
            throw new JsonException("Expected text or a Base64 value.");

        return Encoding.UTF8.GetString(bytes);
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        => writer.WriteStringValue(value);
}
