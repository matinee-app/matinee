using System.Text.Json;
using System.Text.Json.Serialization;

namespace Matinee.Core.Settings;

/// <summary>A theme by its name. Anything else (a theme only a newer version has, a hand edit) reads as
/// <see cref="AppTheme.System"/> rather than making the whole file unreadable.</summary>
internal sealed class AppThemeConverter : JsonConverter<AppTheme>
{
    public override AppTheme Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var json = JsonDocument.ParseValue(ref reader);
        var name = json.RootElement.ValueKind == JsonValueKind.String ? json.RootElement.GetString() : null;
        return Enum.GetValues<AppTheme>().FirstOrDefault(theme => string.Equals(theme.ToString(), name, StringComparison.OrdinalIgnoreCase));
    }

    public override void Write(Utf8JsonWriter writer, AppTheme value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}
