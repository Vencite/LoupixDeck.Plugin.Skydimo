using LoupixDeck.Plugin.Skydimo.Commands;
using LoupixDeck.Plugin.Skydimo.Skydimo;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Skydimo;

public sealed class SkydimoPlugin : LoupixPlugin, IMenuContributor
{
    public override PluginMetadata Metadata { get; } = new()
    {
        Id = "skydimo",
        Name = "Skydimo",
        Version = new Version(1, 0, 0),
        SdkVersion = SdkInfo.Version,
        Author = "Vencite",
        Description = "Control Skydimo lights: brightness, power and effects.",
        Icon = ReadPluginIcon()
    };

    private readonly SkydimoClient _client;
    private readonly IPluginCommand[] _commands;
    private IPluginHost? _host;

    public SkydimoPlugin()
    {
        _client = new(exception => _host?.Logger.Error("Skydimo request failed.", exception));
        _commands =
        [
            new BrightnessCommand(_client),
            new StrengthCommand(_client),
            new CustomModeCommand(_client),
            new PowerCommand(_client),
            new EffectCommand(_client, "Screen", "Screen", "ScreenMirror", "\U000F0379", "#4FC3F7"),
            new EffectCommand(_client, "Work", "Work", "SingleColor", "\U000F095F", "#FFC94D"),
            new EffectCommand(_client, "Music", "Music", "AudioVisualizer", "\U000F075A", "#FF80AB"),
            new EffectCommand(_client, "Chill", "Chill", "Plasma", "\U000F04B9", "#B388FF"),
            new EffectCommand(_client)
        ];
    }

    public override IEnumerable<IPluginCommand> GetCommands() => _commands;

    public override IReadOnlyList<CommandGroupDescriptor> GetCommandGroups() =>
        [new() { Group = "Skydimo", Description = "Skydimo lights", Icon = "\U000F1051" }];

    public override IEnumerable<DialPresetDescriptor> GetDialPresets()
    {
        var devices = _client.Devices;
        foreach (var command in _commands.OfType<IAdjustmentCommand>())
        {
            // "brightness" shipped first; both ids stay fixed.
            string id = command.Descriptor.CommandName == "Skydimo.Brightness" ? "brightness" : "strength";
            string name = "Skydimo " + command.Descriptor.DisplayName.ToLowerInvariant();
            yield return new() { Id = id, Name = name, Glyph = command.Descriptor.Icon, Actions = WholeDial(command, "") };
            if (devices.Count < 2) continue;
            foreach (var device in devices)
                yield return new()
                {
                    Id = id + "-" + device.Id, Name = name + " - " + device.Name, Glyph = command.Descriptor.Icon,
                    Actions = WholeDial(command, device.Id)
                };
        }
    }

    /// <summary>Fills turn and press at once; a single command would land only in the slot the user picked.</summary>
    private static IReadOnlyDictionary<RotaryAction, MenuCommandRef> WholeDial(IPluginCommand command, string device)
    {
        var reference = new MenuCommandRef
        {
            CommandName = command.Descriptor.CommandName,
            Parameters = new Dictionary<string, string> { ["Device"] = device }
        };
        return Enum.GetValues<RotaryAction>().ToDictionary(action => action, _ => reference);
    }

    public override void Initialize(IPluginHost host)
    {
        _host = host;
        host.SetAvailable(false);
        _client.Changed += OnChanged;
        _client.Start();
    }

    public override void Shutdown()
    {
        _client.Changed -= OnChanged;
        _client.Dispose();
    }

    private void OnChanged(bool structure)
    {
        if (_host is not { } host) return;
        if (structure)
        {
            host.SetAvailable(_client.Connected);
            host.RequestMenuRefresh();
        }
        foreach (var command in _commands)
            if (command is IButtonStateCommand) host.RefreshButtonStates(command.Descriptor.CommandName);
            else host.RequestButtonRefresh(command.Descriptor.CommandName);
    }

    /// <summary>One device: its commands directly. Several: the same commands for all of them, then a folder per device.</summary>
    public Task<IReadOnlyList<MenuNode>> GetMenuNodes(ButtonTargets target)
    {
        var devices = _client.Devices;
        IReadOnlyList<MenuNode> children = devices.Count < 2 ? Nodes(target, "") :
        [
            new() { Name = "All devices", Children = Nodes(target, "") },
            ..devices.Select(d => new MenuNode { Name = d.Name, Children = Nodes(target, d.Id) })
        ];
        return Task.FromResult<IReadOnlyList<MenuNode>>(
            Nodes(target, "").Count == 0 ? [] : [new() { Name = "Skydimo", Children = children }]);
    }

    private IReadOnlyList<MenuNode> Nodes(ButtonTargets target, string device)
    {
        var nodes = _commands.Where(c => (c.SupportedTargets & target) != 0 && c.Descriptor.CommandName != "Skydimo.Effect")
            .Select(c => c is IAdjustmentCommand
                ? new MenuNode { Name = c.Descriptor.DisplayName, RotaryGroup = WholeDial(c, device) }
                : new MenuNode
                {
                    Name = c.Descriptor.DisplayName, CommandName = c.Descriptor.CommandName,
                    Parameters = c is CustomModeCommand
                        ? new Dictionary<string, string> { ["Options"] = device == "" ? "{}" : ParameterFormValues.Format(new Dictionary<string, string> { ["device"] = device }) }
                        : new Dictionary<string, string> { ["Device"] = device }
                }).ToList();
        if ((target & (ButtonTargets.TouchButton | ButtonTargets.SimpleButton)) != 0 && _client.Effects.Count > 0)
            nodes.Add(new()
            {
                Name = "All effects",
                Children = _client.Effects.Select(e => new MenuNode
                {
                    Name = e.Name, CommandName = "Skydimo.Effect",
                    Parameters = new Dictionary<string, string> { ["Effect"] = e.Id, ["Device"] = device }
                }).ToArray()
            });
        return nodes;
    }

    private static byte[]? ReadPluginIcon()
    {
        using Stream? stream = typeof(SkydimoPlugin).Assembly.GetManifestResourceStream(
            "LoupixDeck.Plugin.Skydimo.icon.png");
        if (stream is null) return null;
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
