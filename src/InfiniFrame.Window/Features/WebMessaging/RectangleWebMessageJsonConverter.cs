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
internal sealed class RectangleWebMessageJsonConverter : JsonConverter<Rectangle> {
    public override Rectangle Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        using JsonDocument document = JsonDocument.ParseValue(ref reader);
        JsonElement value = document.RootElement;
        return new Rectangle(
            PointWebMessageJsonConverter.RequiredInt(value, "x"),
            PointWebMessageJsonConverter.RequiredInt(value, "y"),
            PointWebMessageJsonConverter.RequiredInt(value, "width"),
            PointWebMessageJsonConverter.RequiredInt(value, "height"));
    }

    public override void Write(Utf8JsonWriter writer, Rectangle value, JsonSerializerOptions options) {
        writer.WriteStartObject();
        writer.WriteNumber("x", value.X);
        writer.WriteNumber("y", value.Y);
        writer.WriteNumber("width", value.Width);
        writer.WriteNumber("height", value.Height);
        writer.WriteEndObject();
    }
}
