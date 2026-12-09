// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InfiniFrame.Window.Features.WebMessaging;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class SizeWebMessageJsonConverter : JsonConverter<System.Drawing.Size> {
    public override System.Drawing.Size Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        using JsonDocument document = JsonDocument.ParseValue(ref reader);
        JsonElement value = document.RootElement;
        return new System.Drawing.Size(
            PointWebMessageJsonConverter.RequiredInt(value, "width"),
            PointWebMessageJsonConverter.RequiredInt(value, "height"));
    }

    public override void Write(Utf8JsonWriter writer, System.Drawing.Size value, JsonSerializerOptions options) {
        writer.WriteStartObject();
        writer.WriteNumber("width", value.Width);
        writer.WriteNumber("height", value.Height);
        writer.WriteEndObject();
    }
}
