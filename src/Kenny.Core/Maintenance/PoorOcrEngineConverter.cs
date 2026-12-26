using System.Text.Json;
using System.Text.Json.Serialization;
using Kenny.Core.Documents;

namespace Kenny.Core.Maintenance;

/// <summary>Reads old numeric OCR engine values and writes stable string keys.</summary>
public sealed class PoorOcrEngineConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return reader.GetString() ?? throw new JsonException("The OCR engine is null.");
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var value))
        {
            return value switch
            {
                0 => PageTextEngine.Tesseract,
                1 => PageTextEngine.Mistral,
                2 => PageTextEngine.Embedded,
                _ => throw new JsonException("The OCR engine value is unknown."),
            };
        }
        throw new JsonException("The OCR engine is not a string or supported numeric value.");
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
