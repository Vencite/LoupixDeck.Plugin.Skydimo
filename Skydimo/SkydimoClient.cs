using System.Text.Json.Nodes;

namespace LoupixDeck.Plugin.Skydimo.Skydimo;

/// <summary>Keeps a cached view of Skydimo's devices and sends changes. An empty device id means every device.</summary>
internal sealed class SkydimoClient(Action<Exception> onError) : IDisposable
{
    private enum Dial { Brightness, Saturation, Power }

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    /// <summary>Skydimo needs 17 to 34 ms per call, so dials send at most 16 values per second.</summary>
    private static readonly TimeSpan SendInterval = TimeSpan.FromMilliseconds(60);

    private readonly CancellationTokenSource _stop = new();
    /// <summary>One conversation with Skydimo at a time: a poll, a mode change or a dial value.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);
    /// <summary>Guards the cache and the unsent dial values. Never held while waiting for Skydimo.</summary>
    private readonly Lock _state = new();
    private readonly SortedDictionary<(string Device, Dial Dial), double> _unsent = [];
    private bool _sending;
    private volatile IReadOnlyList<SkydimoDevice> _devices = [];

    // Changed only while holding _gate.
    private SkydimoConnection? _connection;
    private readonly Dictionary<string, string> _ownParams = [];

    /// <summary>The mode each device was put in from the deck and the state from before the first one.</summary>
    private readonly Dictionary<string, (SkydimoMode Mode, SkydimoDevice Before)> _modes = [];

    public IReadOnlyList<SkydimoDevice> Devices => _devices;
    public IReadOnlyList<SkydimoEffect> Effects { get; private set; } = [];
    public bool Connected { get; private set; }

    /// <summary>The argument is true when the set of devices or the connection changed, not only their state.</summary>
    public event Action<bool>? Changed;

    public void Start() => _ = Task.Run(RunAsync);

    public IReadOnlyList<SkydimoDevice> Find(string? deviceId) =>
        string.IsNullOrEmpty(deviceId) ? _devices : _devices.Where(d => d.Id == deviceId).ToArray();

    // ───────── modes ─────────

    /// <summary>A mode stays active when its brightness is changed by dial; one never chosen here is active when the lights look like it.</summary>
    public bool IsActive(string? deviceId, SkydimoMode mode)
    {
        lock (_state)
        {
            var devices = Find(deviceId);
            return devices.Count > 0 && devices.All(d => !d.IsOff &&
                (_modes.TryGetValue(d.Id, out var current) ? current.Mode == mode : mode.Matches(d)));
        }
    }

    /// <summary>Sets the mode, or brings back the state from before the first mode when it is already active.</summary>
    public Task ToggleModeAsync(string? deviceId, SkydimoMode mode)
    {
        bool? restore = null;
        return ChangeAsync(deviceId, async (connection, device) =>
        {
            restore ??= IsActive(deviceId, mode);
            (SkydimoMode Mode, SkydimoDevice Before) current;
            bool known;
            lock (_state) known = _modes.TryGetValue(device.Id, out current);
            if (restore.Value)
            {
                if (known) await RestoreAsync(connection, device, current.Before).ConfigureAwait(false);
                lock (_state) _modes.Remove(device.Id);
                return;
            }
            // Remembered before sending, so that a mode that fails halfway can still be undone.
            lock (_state) _modes[device.Id] = (mode, known ? current.Before : device);
            await ApplyAsync(connection, device, mode).ConfigureAwait(false);
        });
    }

    private async Task ApplyAsync(SkydimoConnection connection, SkydimoDevice device, SkydimoMode mode)
    {
        await LeaveEffectAsync(connection, device).ConfigureAwait(false);
        await SetEffectAsync(connection, device, mode.Effect).ConfigureAwait(false);
        if (mode.Color is { } color)
        {
            // Skydimo saves parameters per effect. Keep the user's own, to put them back when leaving the mode.
            var fresh = SkydimoDevice.ParseList(await connection.CallAsync("get_devices").ConfigureAwait(false)).FirstOrDefault(d => d.Id == device.Id);
            if (fresh?.Effect == mode.Effect) _ownParams[device.Id + "\n" + mode.Effect] = fresh.Params;
            await SetParamsAsync(connection, device, new JsonObject { ["color"] = color }).ConfigureAwait(false);
        }
        if (mode.Brightness is { } brightness) await SetBrightnessAsync(connection, device, brightness).ConfigureAwait(false);
        if (device.IsOff) await SetPowerAsync(connection, device, off: false).ConfigureAwait(false);
    }

    private async Task RestoreAsync(SkydimoConnection connection, SkydimoDevice device, SkydimoDevice before)
    {
        // Skydimo turns the lights on when it gets an effect, so off goes last. Sent first as well, to keep the flash short.
        if (before.IsOff) await SetPowerAsync(connection, device, off: true).ConfigureAwait(false);
        await LeaveEffectAsync(connection, device).ConfigureAwait(false);
        await SetEffectAsync(connection, device, before.Effect).ConfigureAwait(false);
        if (before.Effect is not null) await SetParamsAsync(connection, device, JsonNode.Parse(before.Params)!).ConfigureAwait(false);
        await SetBrightnessAsync(connection, device, before.Brightness).ConfigureAwait(false);
        if (before.IsOff || device.IsOff) await SetPowerAsync(connection, device, before.IsOff).ConfigureAwait(false);
    }

    private async Task LeaveEffectAsync(SkydimoConnection connection, SkydimoDevice device)
    {
        if (_ownParams.TryGetValue(device.Id + "\n" + device.Effect, out string? own))
        {
            await SetParamsAsync(connection, device, JsonNode.Parse(own)!).ConfigureAwait(false);
            _ownParams.Remove(device.Id + "\n" + device.Effect);
        }
    }

    // ───────── power and dials ─────────

    /// <summary>Turns everything off when anything is on, so a press never leaves devices in opposite states.</summary>
    public Task TogglePowerAsync(string? deviceId)
    {
        bool? off = null;
        return ChangeAsync(deviceId, (connection, device) =>
            SetPowerAsync(connection, device, off ??= Find(deviceId).Any(d => !d.IsOff)));
    }

    public void AdjustBrightness(string? deviceId, int delta) => Turn(deviceId, device =>
    {
        int brightness = Math.Clamp(device.Brightness + delta, 0, 100);
        if (brightness != device.Brightness) _unsent[(device.Id, Dial.Brightness)] = brightness;
        if (delta > 0 && device.IsOff) _unsent[(device.Id, Dial.Power)] = 1;
    });

    /// <summary>Does nothing on devices that do not mirror the screen.</summary>
    public void AdjustSaturation(string? deviceId, double delta) => SetSaturation(deviceId, current => current + delta);
    public void ResetSaturation(string? deviceId) => SetSaturation(deviceId, _ => 1);

    private void SetSaturation(string? deviceId, Func<double, double> change) => Turn(deviceId, device =>
    {
        if (device.Saturation is not { } current) return;
        double saturation = Math.Round(Math.Clamp(change(current), 0, SkydimoDevice.MaxSaturation), 2);
        if (saturation != current) _unsent[(device.Id, Dial.Saturation)] = saturation;
    });

    /// <summary>Shows new dial values at once and leaves sending them to one background loop.</summary>
    private void Turn(string? deviceId, Action<SkydimoDevice> change)
    {
        bool start;
        lock (_state)
        {
            if (!Connected) return;
            foreach (var device in Find(deviceId)) change(device);
            if (_unsent.Count == 0) return;
            _devices = _devices.Select(WithUnsent).ToArray();
            start = !_sending;
            _sending = true;
        }
        if (start) _ = Task.Run(SendLoopAsync);
        Changed?.Invoke(false);
    }

    private SkydimoDevice WithUnsent(SkydimoDevice device)
    {
        if (_unsent.TryGetValue((device.Id, Dial.Brightness), out double brightness)) device = device with { Brightness = (int)brightness };
        if (_unsent.ContainsKey((device.Id, Dial.Power))) device = device with { IsOff = false };
        if (device.Saturation is not null && _unsent.TryGetValue((device.Id, Dial.Saturation), out double saturation))
            device = device.WithParam("saturation", saturation);
        return device;
    }

    private async Task SendLoopAsync()
    {
        while (true)
        {
            lock (_state)
                if (_unsent.Count == 0 || _stop.IsCancellationRequested) { _sending = false; return; }
            try
            {
                var pause = Task.Delay(SendInterval, _stop.Token);
                await _gate.WaitAsync(_stop.Token).ConfigureAwait(false);
                try { await SendUnsentAsync().ConfigureAwait(false); }
                finally { _gate.Release(); }
                await pause.ConfigureAwait(false);
            }
            catch (Exception) when (_stop.IsCancellationRequested) { }
            catch (Exception exception)
            {
                lock (_state) _unsent.Clear();
                onError(exception);
            }
        }
    }

    /// <summary>Sends the newest value of each dial. One that changes meanwhile stays queued, so the last value always arrives.</summary>
    private async Task SendUnsentAsync()
    {
        KeyValuePair<(string Device, Dial Dial), double>[] batch;
        lock (_state)
        {
            if (_connection is null) _unsent.Clear();
            batch = [.._unsent];
        }
        foreach (var (key, value) in batch)
        {
            if (Find(key.Device).FirstOrDefault() is { } device)
                await (key.Dial switch
                {
                    Dial.Brightness => SetBrightnessAsync(_connection!, device, (int)value),
                    Dial.Power => SetPowerAsync(_connection!, device, off: false),
                    _ when device.Saturation is not null => SetParamsAsync(_connection!, device, new JsonObject { ["saturation"] = value }),
                    _ => Task.CompletedTask
                }).ConfigureAwait(false);
            lock (_state)
                if (_unsent.TryGetValue(key, out double newest) && newest == value) _unsent.Remove(key);
        }
    }

    // ───────── calls ─────────

    private static Task SetEffectAsync(SkydimoConnection c, SkydimoDevice d, string? effectId) =>
        c.CallAsync("set_scope_effect", new { port = d.Port, effectId });
    private static Task SetParamsAsync(SkydimoConnection c, SkydimoDevice d, JsonNode values) =>
        c.CallAsync("update_scope_effect_params", new { port = d.Port, @params = values });
    private static Task SetBrightnessAsync(SkydimoConnection c, SkydimoDevice d, int brightness) =>
        c.CallAsync("set_scope_brightness", new { port = d.Port, brightness });
    private static Task SetPowerAsync(SkydimoConnection c, SkydimoDevice d, bool off) =>
        c.CallAsync("set_scope_power", new { port = d.Port, off });

    private async Task ChangeAsync(string? deviceId, Func<SkydimoConnection, SkydimoDevice, Task> change)
    {
        try
        {
            await _gate.WaitAsync(_stop.Token).ConfigureAwait(false);
            try
            {
                if (_connection is not { } connection)
                {
                    SkydimoApp.Start();
                    return;
                }
                await SendUnsentAsync().ConfigureAwait(false);
                // The state to change, and maybe to remember, must not be up to a second old.
                await RefreshAsync(connection).ConfigureAwait(false);
                try { foreach (var device in Find(deviceId)) await change(connection, device).ConfigureAwait(false); }
                finally { await RefreshAsync(connection).ConfigureAwait(false); }
            }
            finally { _gate.Release(); }
            Changed?.Invoke(false);
        }
        catch (Exception) when (_stop.IsCancellationRequested) { }
        catch (Exception exception) { onError(exception); }
    }

    /// <summary>Reads the devices into the cache. Returns whether the set of devices and whether anything at all changed.</summary>
    private async Task<(bool Structure, bool State)> RefreshAsync(SkydimoConnection connection)
    {
        var devices = SkydimoDevice.ParseList(await connection.CallAsync("get_devices").ConfigureAwait(false));
        lock (_state)
        {
            devices = devices.Select(WithUnsent).ToArray();
            var old = _devices;
            _devices = devices;
            // Another effect was picked in Skydimo itself, so there is no deck mode to go back from.
            foreach (var device in devices)
                if (_modes.TryGetValue(device.Id, out var current) && current.Mode.Effect != device.Effect) _modes.Remove(device.Id);
            return (!devices.Select(d => (d.Id, d.Name)).SequenceEqual(old.Select(d => (d.Id, d.Name))), !devices.SequenceEqual(old));
        }
    }

    // ───────── connection ─────────

    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await _gate.WaitAsync(_stop.Token).ConfigureAwait(false);
                bool structure = false, state = false;
                try
                {
                    if (_connection is null) (_connection, Effects) = await ConnectAsync().ConfigureAwait(false);
                    if (_connection is not null)
                    {
                        (structure, state) = await RefreshAsync(_connection).ConfigureAwait(false);
                        structure |= !Connected;
                        Connected = true;
                    }
                }
                catch (Exception) when (!_stop.IsCancellationRequested)
                {
                    // Skydimo closed or restarted, possibly on another port: look for it again on the next round.
                    _connection?.Dispose();
                    _connection = null;
                    structure = Connected;
                    lock (_state)
                    {
                        _devices = [];
                        _unsent.Clear();
                        Connected = false;
                    }
                }
                finally { _gate.Release(); }

                if (structure || state) Changed?.Invoke(structure);
                await Task.Delay(PollInterval, _stop.Token).ConfigureAwait(false);
            }
            catch (Exception) when (_stop.IsCancellationRequested) { }
            catch (Exception exception) { onError(exception); }
        }
        _connection?.Dispose();
    }

    private async Task<(SkydimoConnection?, IReadOnlyList<SkydimoEffect>)> ConnectAsync()
    {
        // The core also listens on a port that is not the API, so take the first one that answers.
        foreach (int port in CorePort.Find())
        {
            SkydimoConnection? connection = null;
            try
            {
                connection = await SkydimoConnection.OpenAsync(port, _stop.Token).ConfigureAwait(false);
                return (connection, SkydimoEffect.ParseList(await connection.CallAsync("get_effects").ConfigureAwait(false)));
            }
            catch (Exception) when (!_stop.IsCancellationRequested) { connection?.Dispose(); }
        }
        return (null, Effects);
    }

    public void Dispose() => _stop.Cancel();
}
