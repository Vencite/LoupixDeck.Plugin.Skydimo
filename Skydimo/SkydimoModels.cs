using System.Text.Json;
using System.Text.Json.Nodes;

namespace LoupixDeck.Plugin.Skydimo.Skydimo;

/// <param name="Id">Stable across reconnects, unlike <paramref name="Port"/>.</param>
/// <param name="Brightness">0 to 100. The API stores higher values, but the LEDs stop getting brighter at 100.</param>
/// <param name="Params">The effect's parameters as JSON text, so records compare by value.</param>
internal sealed record SkydimoDevice(string Id, string Port, string Name, int Brightness, bool IsOff, string? Effect, string Params = "{}")
{
    public const string ScreenMirror = "ScreenMirror";
    public const double MaxSaturation = 3;

    /// <summary>Strength of the screen mirror, or null while another effect runs.</summary>
    public double? Saturation => Effect == ScreenMirror ? (double?)Param("saturation") ?? 1 : null;

    public JsonNode? Param(string key) => JsonNode.Parse(Params)?[key];

    public SkydimoDevice WithParam(string key, JsonNode value)
    {
        var all = JsonNode.Parse(Params) as JsonObject ?? [];
        all[key] = value;
        return this with { Params = all.ToJsonString() };
    }

    public static IReadOnlyList<SkydimoDevice> ParseList(JsonElement devices) =>
        devices.EnumerateArray()
            .Where(d => !(d.TryGetProperty("disabled", out var disabled) && disabled.ValueKind == JsonValueKind.True))
            .Select(Parse).ToArray();

    private static SkydimoDevice Parse(JsonElement d)
    {
        string port = d.GetProperty("port").GetString()!;
        return new(
            Text(d, "id") ?? port, port, Text(d, "nickname") ?? Text(d, "name") ?? port,
            (int)Math.Clamp(Math.Round(d.GetProperty("brightness").GetProperty("effective_value").GetDouble()), 0, 100),
            d.GetProperty("power").GetProperty("effective_is_off").GetBoolean(),
            Text(d.GetProperty("mode"), "effective_effect_id"),
            d.GetProperty("mode").TryGetProperty("effective_params", out var p) && p.ValueKind == JsonValueKind.Object ? p.GetRawText() : "{}");
    }

    private static string? Text(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
}

internal sealed record SkydimoEffect(string Id, string Name, bool HasColor)
{
    public static IReadOnlyList<SkydimoEffect> ParseList(JsonElement effects) =>
        effects.EnumerateArray().Select(e =>
        {
            string id = e.GetProperty("id").GetString()!;
            string? name = e.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.Object &&
                n.TryGetProperty("byLocale", out var locales) && locales.TryGetProperty("en-US", out var en) ? en.GetString() : null;
            return new SkydimoEffect(id, string.IsNullOrWhiteSpace(name) ? id : name,
                e.TryGetProperty("params", out var ps) && ps.ValueKind == JsonValueKind.Array && ps.EnumerateArray().Any(p =>
                    p.GetProperty("key").GetString() == "color" && p.GetProperty("type").GetString() == "color"));
        }).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray();
}

/// <summary>What a mode button sets. Null leaves the color or the brightness alone.</summary>
internal sealed record SkydimoMode(string Effect, string? Color = null, int? Brightness = null)
{
    public bool Matches(SkydimoDevice device) => device.Effect == Effect &&
        (Brightness is null || device.Brightness == Brightness) &&
        (Color is null || string.Equals((string?)device.Param("color"), Color, StringComparison.OrdinalIgnoreCase));
}
