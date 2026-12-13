using System.Text.Json;
using System.Text.Json.Serialization;

namespace AuraLite;

public sealed record LightingProfile(int Channel, int ModeIndex, byte Red, byte Green, byte Blue, int Brightness, int Count)
{
    public bool IsValid => Channel is >= 0 and <= 9 && ModeIndex is >= 0 and <= 2
        && Brightness is >= 0 and <= 100 && Count is >= 1 and <= 120;
}

public sealed record SavedProfile(List<LightingProfile> Zones, int SelectedChannel = 1);

public static class ProfileCatalog
{
    public static Dictionary<string, SavedProfile> Read(string json, IEnumerable<LightingProfile> previousZones)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new JsonException("Invalid profile catalog.");
        var result = new Dictionary<string, SavedProfile>(StringComparer.CurrentCultureIgnoreCase);
        foreach (JsonProperty item in document.RootElement.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(item.Name) || item.Value.ValueKind != JsonValueKind.Object)
                continue;
            SavedProfile? profile;
            if (item.Value.TryGetProperty("Zones", out _))
                profile = item.Value.Deserialize(ProfileCatalogJson.Default.SavedProfile);
            else
            {
                LightingProfile? legacy = item.Value.Deserialize(ProfileCatalogJson.Default.LightingProfile);
                if (legacy?.IsValid != true) continue;
                var zones = previousZones.Where(zone => zone?.IsValid == true && zone.Channel != legacy.Channel)
                    .GroupBy(zone => zone.Channel).Select(group => group.Last()).ToList();
                zones.Add(legacy);
                profile = new SavedProfile(zones, legacy.Channel);
            }

            if (profile?.Zones is not { Count: > 0 } ||
                profile.Zones.Any(zone => zone?.IsValid != true) ||
                profile.Zones.Select(zone => zone.Channel).Distinct().Count() != profile.Zones.Count)
                continue;
            result[item.Name] = profile;
        }
        return result;
    }

    public static int ChangedZones(ControllerInfo info, SavedProfile saved, IEnumerable<LightingProfile> current)
    {
        var baseline = Snapshot(info, saved.Zones, saved.SelectedChannel);
        var draft = Snapshot(info, current, saved.SelectedChannel);
        return draft.Zones.Except(baseline.Zones).Count();
    }

    public static SavedProfile Snapshot(ControllerInfo controller, IEnumerable<LightingProfile> zones, int selectedChannel)
    {
        var settings = zones.Where(zone => zone?.IsValid == true)
            .GroupBy(zone => zone.Channel).ToDictionary(group => group.Key, group => group.Last());
        var complete = new List<LightingProfile>();
        for (int channel = 0; channel <= 4; channel++)
        {
            if (!controller.CanControl(channel)) continue;
            LightingProfile zone = settings.GetValueOrDefault(channel)
                ?? new LightingProfile(channel, 0, 0, 0, 0, 0, 1);
            if (channel == 0) zone = zone with { Count = controller.FixedLeds };
            complete.Add(zone);
        }
        if (complete.Count == 0) throw new InvalidOperationException("No controllable lighting zones.");
        return new SavedProfile(complete, selectedChannel);
    }
}

[JsonSerializable(typeof(SavedProfile))]
[JsonSerializable(typeof(LightingProfile))]
internal sealed partial class ProfileCatalogJson : JsonSerializerContext;
