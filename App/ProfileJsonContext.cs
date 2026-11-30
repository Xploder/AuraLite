using System.Text.Json.Serialization;

namespace AuraLite;

[JsonSerializable(typeof(Dictionary<string, SavedProfile>))]
[JsonSerializable(typeof(SortedDictionary<string, SavedProfile>))]
[JsonSerializable(typeof(LightingSettings))]
internal sealed partial class ProfileJsonContext : JsonSerializerContext;
