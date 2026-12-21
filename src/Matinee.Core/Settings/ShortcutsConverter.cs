using System.Text.Json;
using System.Text.Json.Serialization;

namespace Matinee.Core.Settings;

/// <summary>Reads the shortcuts of a settings file entry by entry, so a damaged one (a hand edit: <c>"ToggleMute": "U"</c>)
/// is left out by itself rather than making the whole file unreadable. An empty list stays: it means "no key".</summary>
internal sealed class ShortcutsConverter : JsonConverter<Dictionary<string, List<string?>?>>
{
    public override Dictionary<string, List<string?>?> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var json = JsonDocument.ParseValue(ref reader);
        var shortcuts = new Dictionary<string, List<string?>?>();
        if (json.RootElement.ValueKind != JsonValueKind.Object) return shortcuts;
        foreach (var entry in json.RootElement.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.Array) continue;
            List<string?> keys = [.. entry.Value.EnumerateArray().Where(k => k.ValueKind == JsonValueKind.String).Select(k => k.GetString())];
            if (keys.Count > 0 || entry.Value.GetArrayLength() == 0) shortcuts[entry.Name] = keys;
        }
        return shortcuts;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, List<string?>?> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (action, keys) in value)
        {
            writer.WriteStartArray(action);
            foreach (var key in keys ?? []) writer.WriteStringValue(key);
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }
}
