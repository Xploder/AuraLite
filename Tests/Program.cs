using AuraLite;

static void Expect(bool result, string check)
{
    if (!result) throw new Exception(check);
}

static void Reject<T>(Action run, string check) where T : Exception
{
    try { run(); }
    catch (T) { return; }
    throw new Exception(check);
}

static bool Report(byte[] bytes, string hex)
{
    byte[] expected = new byte[65];
    Convert.FromHexString(hex).CopyTo(expected, 0);
    return bytes.SequenceEqual(expected);
}

var firmware = new byte[65];
Convert.FromHexString("EC0241554C41332D415233322D30323037").CopyTo(firmware, 0);
var config = new byte[65];
Convert.FromHexString("EC3000001E9F03010000").CopyTo(config, 0);
config[31] = 2;
ControllerInfo info = Controller.Parse(firmware, config);
Expect(info is { Firmware: "AULA3-AR32-0207", ArgbChannels: 3, RgbChannels: 1, FixedLeds: 2 }, "Config offsets");

byte[][] onboard = Controller.Build(info, 0, LightingMode.Static, new Rgb(16,32,48), 120).ToArray();
Expect(onboard.Length == 2 && Report(onboard[0], "EC35000000FF") &&
    Report(onboard[1], "EC40840002102030102030"), "Mainboard fixed count and direct channel four");
Expect(Report(Controller.Build(info, 0, LightingMode.ColorCycle, default, 0).Single(), "EC3500000004"), "Mainboard effect");
Reject<ArgumentException>(() => Controller.Build(info with { FixedLeds = 0 }, 0, LightingMode.Static, default, 1).ToArray(), "Missing mainboard zone");
Reject<ArgumentException>(() => Controller.Build(info with { FixedLeds = 17 }, 0, LightingMode.Static, default, 1).ToArray(), "Unexpected fixed count");
Rgb color = Rgb.Parse("204060").Scale(50);
byte[][] one = Controller.Build(info, 3, LightingMode.Static, color, 1).ToArray();
Expect(one.Length == 2 && Report(one[0], "EC35030000FF") && Report(one[1], "EC40820001102030"), "One LED");
byte[][] boundary = Controller.Build(info, 1, LightingMode.Static, color, 21).ToArray();
Expect(boundary.Length == 3, "21 LED split");
Expect(Report(boundary[1], "EC40000014" + string.Concat(Enumerable.Repeat("102030", 20))), "Full fragment");
Expect(Report(boundary[2], "EC40801401102030"), "Final fragment");
byte[][] maximum = Controller.Build(info, 3, LightingMode.Static, default, 120).ToArray();
Expect(maximum.Length == 7 && Report(maximum[^1], "EC40826414"), "120 LED split");
Expect(Report(Controller.Build(info, 2, LightingMode.ColorCycle, default, 0).Single(), "EC3502000004"), "Cycle");
Expect(Report(Controller.Build(info, 1, LightingMode.Rainbow, default, 0).Single(), "EC3501000005"), "Rainbow");
Reject<ArgumentException>(() => Controller.Build(info, 4, LightingMode.Static, color, 1).ToArray(), "Unknown channel");
Reject<ArgumentException>(() => Controller.Build(info with { FixedLeds = 0 }, 1, LightingMode.Static, color, 1).ToArray(), "Ambiguous effect IDs");
Reject<ArgumentException>(() => Controller.Build(info, 1, (LightingMode)0x3f, color, 1).ToArray(), "Unexpected mode");
Reject<ArgumentOutOfRangeException>(() => Controller.Build(info, 1, LightingMode.Static, color, 121).ToArray(), "Oversized strip");
Reject<IOException>(() => Controller.Parse(firmware, config[..64]), "Short config");
config[0] = 0;
Reject<IOException>(() => Controller.Parse(firmware, config), "Invalid header");
var standard = new HidDevice(@"\\?\hid#vid_0b05&pid_19af&mi_02#collection", 0xff72, 0xa1, 65, 65, 0, true);
Expect(standard.Supported, "Known HID descriptor");
Expect((standard with { Path = @"\\?\hid#vid_0b05&pid_19af#collection" }).Supported, "Protocol match without interface number");
Expect(!(standard with { Path = @"\\?\hid#vid_0b05&pid_1939&mi_02#collection" }).Supported, "Related product stays diagnostic-only");
Expect(!(standard with { Path = @"\\?\hid#vid_0b05&pid_19aff&mi_02#collection" }).Supported, "Exact product ID");
Expect(!(standard with { Usage = 1 }).Supported, "Wrong HID usage");
Expect(!(standard with { AuraReport = false }).Supported, "Missing input or output report ID");
Console.WriteLine("Protokolltests erfolgreich. Kein Hardwarezugriff.");

var argb = new LightingProfile(1, 0, 240, 20, 10, 35, 30);
var board = new LightingProfile(0, 1, 10, 20, 240, 12, 2);
SavedProfile full = ProfileCatalog.Snapshot(info, [argb, board], 0);
Expect(full.Zones.Count == 4 && full.Zones.Single(zone => zone.Channel == 1) == argb
    && full.Zones.Single(zone => zone.Channel == 0) == board, "Snapshot contains all controllable zones");
Expect(full.Zones.Single(zone => zone.Channel == 2).Brightness == 0, "Unconfigured output defaults off");
var oldJson = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, LightingProfile> { ["Purple"] = argb });
SavedProfile migrated = ProfileCatalog.Read(oldJson, [board])["Purple"];
Expect(migrated.Zones.Contains(argb) && migrated.Zones.Contains(board), "Legacy profile preserves channel and recent other zones");
var json = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, SavedProfile> { ["All zones"] = full });
SavedProfile restored = ProfileCatalog.Read(json, [])["All zones"];
Expect(restored.SelectedChannel == 0 && restored.Zones.SequenceEqual(full.Zones), "Full profile survives restart");
Expect(restored.Zones.SelectMany(zone => Controller.Build(info, zone.Channel,
    zone.ModeIndex == 1 ? LightingMode.ColorCycle : LightingMode.Static,
    new Rgb(zone.Red, zone.Green, zone.Blue).Scale(zone.Brightness), zone.Count)).Count() == 8,
    "All saved outputs generate their own reports");
var duplicate = new SavedProfile([argb, argb]);
Expect(ProfileCatalog.Read(System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, SavedProfile>
    { ["bad"] = duplicate }), []).Count == 0, "Reject duplicate zone IDs");
Expect(!ReferenceEquals(ProfileCatalog.Snapshot(info, [argb, board], 0).Zones, full.Zones), "Snapshots independent");
Console.WriteLine("Multi-zone profile migration and roundtrip tests passed.");

Expect(ProfileCatalog.ChangedZones(info, full, full.Zones.AsEnumerable().Reverse()) == 0, "Zone order is irrelevant");
Expect(ProfileCatalog.ChangedZones(info, full, [argb with { Count = 32 }, board with { ModeIndex = 2 }]) == 2,
    "LED count and mode edits are tracked independently");
Expect(ProfileCatalog.ChangedZones(info, full, [null!, argb, board]) == 0, "Null entries in lighting state are ignored");
