using System.Text.Json;
using LoupixDeck.Plugin.Skydimo;
using LoupixDeck.Plugin.Skydimo.Skydimo;
using LoupixDeck.PluginSdk;

var plugin = new SkydimoPlugin();
using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "plugin.json")));
if (plugin.Metadata.Id != "skydimo" ||
    plugin.Metadata.Name != "Skydimo" ||
    plugin.Metadata.SdkVersion != SdkInfo.Version ||
    manifest.RootElement.GetProperty("version").GetString() != plugin.Metadata.Version.ToString() ||
    manifest.RootElement.GetProperty("id").GetString() != plugin.Metadata.Id ||
    manifest.RootElement.GetProperty("sdkVersion").GetString() != plugin.Metadata.SdkVersion.ToString())
    throw new InvalidOperationException("Plugin metadata does not match plugin.json.");

void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

using var json = JsonDocument.Parse("""
[{"id":"a","port":"COM6","name":"Strip","nickname":null,"disabled":false,"brightness":{"effective_value":150},
  "power":{"effective_is_off":false},"mode":{"effective_effect_id":"ScreenMirror","effective_params":{"saturation":3.0}}},
 {"id":"b","port":"X","name":"Gone","disabled":true}]
""");
var devices = SkydimoDevice.ParseList(json.RootElement);
Check(devices.Count == 1 && devices[0] == new SkydimoDevice("a", "COM6", "Strip", 100, false, "ScreenMirror", """{"saturation":3.0}""") && devices[0].Saturation == 3, "Device parsing.");

var table = new byte[4 + 2 * 24];
table[0] = 2;
table[4 + 8] = 0xC0; table[4 + 9] = 0x7A; table[4 + 20] = 7;
table[28 + 8] = 1; table[28 + 20] = 8;
Check(CorePort.Parse(table, new HashSet<uint> { 7 }).SequenceEqual([49274]), "Port table parsing.");

foreach (var command in plugin.GetCommands())
    Check(command is not (IDisplayCommand or IDisplayImageCommand), "Buttons must use native layers.");
Check((await plugin.GetMenuNodes(ButtonTargets.TouchButton)).Single().Children.Count == 6, "Touch menu.");
Check((await plugin.GetMenuNodes(ButtonTargets.RotaryEncoder)).Single().Children is { Count: 2 } dials &&
    dials.All(d => d.CommandName is null && d.RotaryGroup!.Count == 3), "Dial menu.");

Check(plugin.GetDialPresets().Select(p => p.Id).SequenceEqual(["brightness", "strength"]) && plugin.GetDialPresets().All(p => p.Actions.Count == 3), "Dial preset fills turn and press.");

var form = (IParameterFormCommand)plugin.GetCommands().Single(c => c.Descriptor.CommandName == "Skydimo.CustomMode");
async Task<string> Fields(string effect) => string.Join(",", (await form.GetForm(new()
{
    Parameters = ["{}"], ParameterName = "Options", Values = new Dictionary<string, string> { ["effect"] = effect }
}))!.Fields.Select(f => f.Name));
Check(await Fields("SingleColor") == "name,effect,color,brightness" && await Fields("Plasma") == "name,effect,brightness", "Custom mode form.");
Check(new SkydimoMode("ScreenMirror").Matches(devices[0]) && !new SkydimoMode("ScreenMirror", Brightness: 10).Matches(devices[0]), "Mode match.");

// Changes the real lights for a few seconds, then restores them. Windows only.
if (args.Contains("--live"))
{
    using var client = new SkydimoClient(e => Console.WriteLine("ERROR " + e.Message));
    client.Start();
    async Task Until(Func<bool> done, string what)
    {
        for (int i = 0; i < 100 && !done(); i++) await Task.Delay(100);
        Check(done(), "Live: " + what);
        Console.WriteLine("live ok: " + what);
    }
    await Until(() => client.Devices.Count > 0, "connect and detect devices");
    foreach (var d in client.Devices) Console.WriteLine($"  {d.Name} {d.Port} {d.Brightness}% off={d.IsOff} {d.Effect}");
    SkydimoDevice Now() => client.Devices[0];
    // Every change already ends with a fresh read from Skydimo; this only leaves time for the dial loop.
    async Task Polled() => await Task.Delay(400);
    var before = Now();

    var liveForm = new LoupixDeck.Plugin.Skydimo.Commands.CustomModeCommand(client);
    var all = (await liveForm.GetForm(new()
    {
        Parameters = ["{}"], ParameterName = "Options", Values = new Dictionary<string, string>()
    }))!.Fields.Single(f => f.Name == "effect").Choices.Select(c => c.Value).ToArray();
    Check(all.Length == client.Effects.Count && all[0] == "SingleColor" && all[1] == "ScreenMirror", "Live: usual effects first");
    Console.WriteLine($"live ok: effect list {all.Length}");
    SkydimoMode work = new("SingleColor"), night = new("SingleColor", "#FF0000", 10), film = new("Plasma", Brightness: 40);
    try
    {
        await client.ToggleModeAsync("", work); await Polled();
        string ownColor = (string)Now().Param("color")!;
        Check(client.IsActive("", work) && Now().Brightness == before.Brightness, "Live: empty brightness keeps the current one");
        await client.ToggleModeAsync("", night); await Polled();
        Check(client.IsActive("", night) && !client.IsActive("", work) && Now().Brightness == 10 && (string)Now().Param("color")! == "#FF0000", "Live: color and brightness");
        await client.ToggleModeAsync("", work); await Polled();
        Check((string)Now().Param("color")! == ownColor, "Live: own color comes back");
        await client.ToggleModeAsync("", film); await Polled();
        client.AdjustSaturation("", -1);
        Check(Now().Saturation is null && Now().Brightness == 40, "Live: strength is idle outside the mirror");
        client.AdjustBrightness("", 6); await Polled();
        Check(client.IsActive("", film), "Live: a dial turn keeps the mode");
        await client.ToggleModeAsync("", film); await Polled();
        Check(Now() == before, $"Live: back to the state before the first mode\n{before}\n{Now()}");
        Console.WriteLine("live ok: modes, own color, return through three modes");

        await client.TogglePowerAsync(""); await client.ToggleModeAsync("", film); await Polled();
        Check(!Now().IsOff, "Live: a mode turns the lights on");
        await client.ToggleModeAsync("", film); await Polled();
        Check(Now() == before with { IsOff = true }, $"Live: back to off\n{before}\n{Now()}");
        client.AdjustBrightness("", -2); await Polled();
        Console.WriteLine($"  turning down while off: off={Now().IsOff} {Now().Brightness}%");
        client.AdjustBrightness("", 2); await Polled();
        Check(!Now().IsOff && Now().Brightness == before.Brightness, "Live: turning up lights up");
        Console.WriteLine("live ok: return to lights off");

        SkydimoMode mirror = new("ScreenMirror");
        // Through another mode first: when the mirror is what already runs, there is nothing to go back to.
        await client.ToggleModeAsync("", film); await client.ToggleModeAsync("", mirror); await Polled();
        client.AdjustBrightness("", before.Brightness - Now().Brightness); await Polled();
        double ownSaturation = Now().Saturation!.Value;
        var clock = System.Diagnostics.Stopwatch.StartNew();

        for (int i = 1; i <= 40; i++)
        {
            client.AdjustBrightness("", -2);
            Check(Now().Brightness == Math.Max(0, before.Brightness - 2 * i), "Live: the dial shows the value at once");
            client.AdjustSaturation("", i % 2 == 0 ? 0.1 : -0.2);
            await Task.Delay(20);
        }
        var shown = Now(); await Polled(); await Polled();
        Check(Now().Brightness == shown.Brightness && Now().Saturation == shown.Saturation, "Live: the last value arrives");
        Console.WriteLine($"live ok: 40 fast ticks, {Now().Brightness}% and strength {Now().Saturation} in {clock.ElapsedMilliseconds} ms");
        client.AdjustSaturation("", ownSaturation - Now().Saturation!.Value); await Polled();
        await client.ToggleModeAsync("", mirror); await Polled();
        Check(Now() == before, "Live: back from the mirror");
    }
    finally
    {
        await Task.Delay(300);
        client.AdjustBrightness("", before.Brightness - Now().Brightness);
        if (before.Saturation is { } saturation && Now().Saturation is { } current) client.AdjustSaturation("", saturation - current);
        await Polled();
        if (Now().IsOff != before.IsOff) await client.TogglePowerAsync("");
        await Task.Delay(1200);
        Console.WriteLine(Now() == before ? "live ok: restored" : $"NOT RESTORED\n{before}\n{Now()}");
    }
}

Console.WriteLine("Skydimo smoke check passed.");
