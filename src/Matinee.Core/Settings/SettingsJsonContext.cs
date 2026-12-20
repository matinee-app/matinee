using System.Text.Json.Serialization;
using Matinee.Core.Account;

namespace Matinee.Core.Settings;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(SettingsFile))]
[JsonSerializable(typeof(SavedAccount))]
[JsonSerializable(typeof(DeviceIdentity))]
[JsonSerializable(typeof(UiStateFile))]
[JsonSerializable(typeof(Dictionary<string, LibraryQueryFile>))]
[JsonSerializable(typeof(List<string?>))]
[JsonSerializable(typeof(HomeLayoutFile))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
