using System.Diagnostics;

namespace LoupixDeck.Plugin.Skydimo.Skydimo;

internal static class SkydimoApp
{
    private static long _lastStart = long.MinValue;

    /// <summary>Starts Skydimo in the tray, the way its own autostart entry does. Does nothing if it already runs.</summary>
    public static void Start()
    {
        long now = Environment.TickCount64;
        if (_lastStart != long.MinValue && now - _lastStart < 10_000 || IsRunning("skydimo") || IsRunning("skydimo-core")) return;
        string launcher = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Skydimo", "launcher.exe");
        if (!File.Exists(launcher)) throw new FileNotFoundException("Skydimo 3 is not installed in the default folder.", launcher);
        _lastStart = now;
        using var process = Process.Start(new ProcessStartInfo(launcher, "--autostart-silent") { UseShellExecute = true });
    }

    private static bool IsRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }
}
