using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Vm;

// Snapshot-only: two CP932 fragments can have the same display text but different bytes.
// Retain that spelling even in fields which only exist in the Player companion (or F3 lock).
internal sealed class SessionStringConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return reader.GetString()!;
        if (reader.TokenType != JsonTokenType.StartArray || !reader.Read() || reader.TokenType != JsonTokenType.String) throw new JsonException();
        var text = reader.GetString()!;
        if (!reader.Read() || !reader.TryGetInt32(out int cp) || !reader.Read() || !reader.TryGetBytesFromBase64(out var bytes) || !reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw new JsonException();
        return NativeStringBytes.Remember(text, Encoding.GetEncoding(cp), bytes);
    }
    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        if (NativeStringBytes.Original(value) is not { } s) { writer.WriteStringValue(value); return; }
        writer.WriteStartArray(); writer.WriteStringValue(value); writer.WriteNumberValue(s.CodePage); writer.WriteBase64StringValue(s.Bytes); writer.WriteEndArray();
    }
    public override string ReadAsPropertyName(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.GetString()!;
    public override void WriteAsPropertyName(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WritePropertyName(value);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, Converters = [typeof(SessionStringConverter)])]
[JsonSerializable(typeof(VmSaveSupplement))]
internal sealed partial class SessionValueJson : JsonSerializerContext;
