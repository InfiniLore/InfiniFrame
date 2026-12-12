// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Drawing;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InfiniFrame.Window.Features.WebMessaging;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Serializes and deserializes drawing points in Web messages.</summary>
internal sealed class PointWebMessageJsonConverter : JsonConverter<Point> {
    public override Point Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        using JsonDocument document = JsonDocument.ParseValue(ref reader);
        JsonElement value = document.RootElement;
        return new Point(RequiredInt(value, "x"), RequiredInt(value, "y"));
    }

    public override void Write(Utf8JsonWriter writer, Point value, JsonSerializerOptions options) {
        writer.WriteStartObject();
        writer.WriteNumber("x", value.X);
        writer.WriteNumber("y", value.Y);
        writer.WriteEndObject();
    }

    internal static int RequiredInt(JsonElement value, string propertyName) {
        if (value.ValueKind != JsonValueKind.Object
            || !value.TryGetProperty(propertyName, out JsonElement property)
            || property.ValueKind != JsonValueKind.Number
            || !property.TryGetInt32(out int result)) {
            throw new JsonException($"Property '{propertyName}' must be a 32-bit integer.");
        }

        return result;
    }
}

