using System.Globalization;
using LoupixDeck.Plugin.Skydimo.Skydimo;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Skydimo.Commands;

/// <summary>Button looks built only from native LoupixDeck layers, so users can restyle them.</summary>
internal static class Look
{
    public const string Group = "Skydimo", On = "On", Off = "Off";
    public const string Dim = "#808080";

    public static readonly ButtonLayoutDescriptor None = new() { Mode = ButtonLayoutMode.None };

    public static IReadOnlyList<ButtonStateDescriptor> States(string glyph, string caption, string accent) =>
        [State(Off, glyph, caption, Dim, Dim), State(On, glyph, caption, accent, "#FFFFFF")];

    /// <summary>The caption is the live text of an <see cref="IValueDisplayCommand"/>.</summary>
    public static IReadOnlyList<ButtonStateDescriptor> NamedStates(string glyph, string accent) =>
        [State(Off, glyph, null, Dim, Dim), State(On, glyph, null, accent, "#FFFFFF")];

    private static ButtonStateDescriptor State(string name, string glyph, string? caption, string icon, string text) => new()
    {
        Name = name,
        Layout = new()
        {
            Mode = ButtonLayoutMode.Custom,
            Layers =
            [
                new() { Kind = ButtonLayerKind.Symbol, Name = "Icon", Glyph = glyph, IconScale = 0.5, OffsetY = -12, Color = icon },
                new() { Kind = ButtonLayerKind.Text, Name = "Caption", Text = caption,
                    TextSource = caption is null ? ButtonTextSource.Value : ButtonTextSource.Text, TextSize = 12, BoxWidth = 86, BoxHeight = 20, OffsetY = 26, Color = text }
            ]
        }
    };

    public static CommandParameter Device => new("Device", typeof(string)) { DefaultValue = "" };
}

/// <summary>Switches to an effect. Skydimo keeps the parameters the user set for each effect.</summary>
internal sealed class EffectCommand : IButtonStateCommand
{
    private readonly SkydimoClient _client;
    private readonly string? _effect;

    /// <summary>A mode button with a fixed effect.</summary>
    public EffectCommand(SkydimoClient client, string id, string name, string effect, string glyph, string accent)
    {
        (_client, _effect) = (client, effect);
        Descriptor = new()
        {
            CommandName = "Skydimo.Mode." + id, DisplayName = name, Group = Look.Group, Icon = glyph, HiddenFromMenu = true,
            ParameterTemplate = "({Device})", Parameters = [Look.Device],
            ButtonLayout = Look.None, States = Look.States(glyph, name, accent)
        };
    }

    /// <summary>Any effect, chosen by parameter.</summary>
    public EffectCommand(SkydimoClient client)
    {
        _client = client;
        Descriptor = new()
        {
            CommandName = "Skydimo.Effect", DisplayName = "Effect", Group = Look.Group, Icon = "\U000F03D8", HiddenFromMenu = true,
            ParameterTemplate = "({Effect},{Device})", Parameters = [new("Effect", typeof(string)), Look.Device],
            ButtonLayout = Look.None, States = Look.States("\U000F03D8", "{Effect}", "#B388FF")
        };
    }

    public CommandDescriptor Descriptor { get; }
    public ButtonTargets SupportedTargets => ButtonTargets.TouchButton | ButtonTargets.SimpleButton;

    private (string? Effect, string? Device) Read(CommandContext ctx) => _effect is not null
        ? (_effect, ctx.Parameters.ElementAtOrDefault(0))
        : (ctx.Parameters.ElementAtOrDefault(0), ctx.Parameters.ElementAtOrDefault(1));

    public Task Execute(CommandContext ctx)
    {
        var (effect, device) = Read(ctx);
        return string.IsNullOrEmpty(effect) ? Task.CompletedTask : _client.ToggleModeAsync(device, new(effect));
    }

    public string? GetButtonState(CommandContext ctx)
    {
        var (effect, id) = Read(ctx);
        var devices = _client.Find(id);
        return devices.Count == 0 || string.IsNullOrEmpty(effect) ? null : _client.IsActive(id, new(effect)) ? Look.On : Look.Off;
    }
}

internal sealed class PowerCommand(SkydimoClient client) : IButtonStateCommand
{
    public CommandDescriptor Descriptor { get; } = new()
    {
        CommandName = "Skydimo.Power", DisplayName = "Lights on/off", Group = Look.Group, Icon = "\U000F0425", HiddenFromMenu = true,
        ParameterTemplate = "({Device})", Parameters = [Look.Device],
        ButtonLayout = Look.None, States = Look.States("\U000F0425", "Lights", "#69F0AE")
    };

    public ButtonTargets SupportedTargets => ButtonTargets.TouchButton | ButtonTargets.SimpleButton;
    public Task Execute(CommandContext ctx) => client.TogglePowerAsync(ctx.Parameters.FirstOrDefault());

    public string? GetButtonState(CommandContext ctx)
    {
        var devices = client.Find(ctx.Parameters.FirstOrDefault());
        return devices.Count == 0 ? null : devices.Any(d => !d.IsOff) ? Look.On : Look.Off;
    }
}

internal sealed class BrightnessCommand(SkydimoClient client) : IAdjustmentCommand
{
    private const int Step = 2;

    public CommandDescriptor Descriptor { get; } = new()
    {
        CommandName = "Skydimo.Brightness", DisplayName = "Brightness", Group = Look.Group, Icon = "\U000F00DF", HiddenFromMenu = true,
        Description = "Turn to change brightness, press to turn the lights on or off",
        ParameterTemplate = "({Device})", Parameters = [Look.Device]
    };

    public ButtonTargets SupportedTargets => ButtonTargets.RotaryEncoder;
    public Task Execute(CommandContext ctx) => ApplyReset(ctx);
    public Task ApplyReset(CommandContext ctx) => client.TogglePowerAsync(ctx.Parameters.FirstOrDefault());
    public Task ApplyAdjustment(CommandContext ctx, int ticks)
    {
        client.AdjustBrightness(ctx.Parameters.FirstOrDefault(), ticks * Step);
        return Task.CompletedTask;
    }

    public AdjustmentValue? GetValue(CommandContext ctx)
    {
        var devices = client.Find(ctx.Parameters.FirstOrDefault());
        if (devices.Count == 0) return null;
        if (devices.All(d => d.IsOff)) return new(0, "Off");
        int brightness = devices.Where(d => !d.IsOff).Max(d => d.Brightness);
        return new(brightness / 100.0, $"{brightness}%");
    }
}

/// <summary>Strength of the ambilight: the saturation of the screen mirror.</summary>
internal sealed class StrengthCommand(SkydimoClient client) : IAdjustmentCommand
{
    private const double Step = 0.1;

    public CommandDescriptor Descriptor { get; } = new()
    {
        CommandName = "Skydimo.Strength", DisplayName = "Ambilight strength", Group = Look.Group, Icon = "\U000F0379", HiddenFromMenu = true,
        Description = "Turn to change the saturation of the screen mirror, press for the neutral 1.0",
        ParameterTemplate = "({Device})", Parameters = [Look.Device]
    };

    public ButtonTargets SupportedTargets => ButtonTargets.RotaryEncoder;
    public Task Execute(CommandContext ctx) => ApplyReset(ctx);

    public Task ApplyReset(CommandContext ctx)
    {
        client.ResetSaturation(ctx.Parameters.FirstOrDefault());
        return Task.CompletedTask;
    }

    public Task ApplyAdjustment(CommandContext ctx, int ticks)
    {
        client.AdjustSaturation(ctx.Parameters.FirstOrDefault(), ticks * Step);
        return Task.CompletedTask;
    }

    public AdjustmentValue? GetValue(CommandContext ctx)
    {
        var devices = client.Find(ctx.Parameters.FirstOrDefault());
        if (devices.Count == 0) return null;
        return devices.Max(d => d.Saturation) is { } saturation
            ? new(saturation / SkydimoDevice.MaxSaturation, saturation.ToString("0.0", CultureInfo.InvariantCulture))
            : new(0, "\u2013");
    }
}

/// <summary>A mode the user puts together: name, effect, color and brightness.</summary>
internal sealed class CustomModeCommand(SkydimoClient client) : IButtonStateCommand, IParameterFormCommand, IValueDisplayCommand
{
    private const string DefaultEffect = "SingleColor";
    private static readonly string[] Common = [DefaultEffect, SkydimoDevice.ScreenMirror, "AudioVisualizer", "Plasma", "Sunrise"];

    public CommandDescriptor Descriptor { get; } = new()
    {
        CommandName = "Skydimo.CustomMode", DisplayName = "Custom mode", Group = Look.Group, Icon = "\U000F0335", HiddenFromMenu = true,
        ParameterTemplate = "({Options})", Parameters = [new("Options", typeof(string)) { IsForm = true, DefaultValue = "{}" }],
        ButtonLayout = Look.None, States = Look.NamedStates("\U000F0335", "#FFD180")
    };

    public ButtonTargets SupportedTargets => ButtonTargets.TouchButton | ButtonTargets.SimpleButton;
    public TimeSpan UpdateInterval => TimeSpan.FromSeconds(1);

    public Task<ParameterForm?> GetForm(ParameterFormRequest request)
    {
        string effect = Effect(request.Values);
        // The usual effects come first, the rest by name.
        var effects = client.Effects
            .OrderBy(e => Array.IndexOf(Common, e.Id) is >= 0 and var i ? i : Common.Length)
            .Select(e => new FormChoice(e.Id, e.Name)).ToList();
        if (effects.All(e => e.Value != effect)) effects.Insert(0, new(effect, effect));

        List<FormField> fields =
        [
            new() { Name = "name", Label = "Name", Placeholder = "Movie" },
            new() { Name = "effect", Label = "Effect", Kind = FormFieldKind.Choice, Required = true, Choices = effects, Value = effect }
        ];
        if (HasColor(effect))
            fields.Add(new()
            {
                Name = "color", Label = "Color", Placeholder = "#RRGGBB",
                Description = Get(request.Values, "color") is not null && Color(request.Values) is null
                    ? "Not a color. Use the form #FFC94D." : "Empty keeps the color set in Skydimo."
            });
        fields.Add(new()
        {
            Name = "brightness", Label = "Brightness", Kind = FormFieldKind.Integer, Minimum = 0, Maximum = 100,
            Description = "0 to 100. Empty keeps the current brightness."
        });

        string? device = Get(request.Values, "device");
        if (client.Devices.Count > 1 || device is not null)
        {
            List<FormChoice> devices = [new("", "All devices"), ..client.Devices.Select(d => new FormChoice(d.Id, d.Name))];
            if (device is not null && devices.All(d => d.Value != device)) devices.Add(new(device, device));
            fields.Add(new() { Name = "device", Label = "Device", Kind = FormFieldKind.Choice, Choices = devices, Value = device ?? "" });
        }
        return Task.FromResult<ParameterForm?>(new() { Fields = fields });
    }

    public Task Execute(CommandContext ctx)
    {
        var values = Values(ctx);
        return client.ToggleModeAsync(Get(values, "device"), Mode(values));
    }

    public string? GetButtonState(CommandContext ctx)
    {
        var values = Values(ctx);
        string? device = Get(values, "device");
        return client.Find(device).Count == 0 ? null : client.IsActive(device, Mode(values)) ? Look.On : Look.Off;
    }

    /// <summary>Supplies the button's caption.</summary>
    public AdjustmentValue? GetValue(CommandContext ctx)
    {
        var values = Values(ctx);
        string effect = Effect(values);
        return new(double.NaN, Get(values, "name") ?? client.Effects.FirstOrDefault(e => e.Id == effect)?.Name ?? effect);
    }

    // A color left over from another effect is ignored, as the form no longer shows it.
    private SkydimoMode Mode(IReadOnlyDictionary<string, string> values)
    {
        string effect = Effect(values);
        return new(effect, HasColor(effect) ? Color(values) : null,
            double.TryParse(Get(values, "brightness"), NumberStyles.Float, CultureInfo.InvariantCulture, out double brightness)
                ? (int)Math.Clamp(Math.Round(brightness), 0, 100) : null);
    }

    private bool HasColor(string effect) =>
        client.Effects.FirstOrDefault(e => e.Id == effect)?.HasColor ?? effect == DefaultEffect;

    internal static string? Color(IReadOnlyDictionary<string, string> values)
    {
        string? color = Get(values, "color")?.TrimStart('#').ToUpperInvariant();
        return color is { Length: 6 } && color.All(char.IsAsciiHexDigit) ? "#" + color : null;
    }

    private static IReadOnlyDictionary<string, string> Values(CommandContext ctx) => ParameterFormValues.Parse(ctx.Parameters.FirstOrDefault());
    private static string Effect(IReadOnlyDictionary<string, string> values) => Get(values, "effect") ?? DefaultEffect;
    private static string? Get(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
}
