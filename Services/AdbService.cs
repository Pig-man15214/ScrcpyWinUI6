using System.Diagnostics;
using System.Text;

namespace ScrcpyWinUI.Services;

public sealed class AndroidDevice
{
    public string Serial { get; set; } = "";
    public string Model { get; set; } = "";
    public string State { get; set; } = "";
    public string Product { get; set; } = "";
    public Microsoft.UI.Xaml.Media.ImageSource? IconSource { get; set; }
    public bool HasIcon => IconSource is not null;

    public AndroidDevice() { }
    public AndroidDevice(string serial, string model, string state, string product)
    {
        Serial = serial; Model = model; State = state; Product = product;
    }
}

/// <summary>
/// Thin wrapper around adb.exe: device discovery and one-shot shell commands.
/// </summary>
public sealed class AdbService
{
    private readonly string _adbPath;

    public AdbService(string adbPath)
    {
        _adbPath = adbPath;
    }

    public async Task<List<AndroidDevice>> GetDevicesAsync(CancellationToken ct = default)
    {
        var (stdout, _) = await RunAsync("devices -l", ct);
        var list = new List<AndroidDevice>();
        foreach (var raw in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            var serial = parts[0];
            var state = parts[1];
            string model = "", product = "";
            foreach (var p in parts.Skip(2))
            {
                if (p.StartsWith("model:", StringComparison.Ordinal)) model = p[6..];
                else if (p.StartsWith("product:", StringComparison.Ordinal)) product = p[8..];
            }
            list.Add(new AndroidDevice(serial, model, state, product));
        }
        return list;
    }

    public async Task<string> ShellAsync(string serial, string command, CancellationToken ct = default)
    {
        var (stdout, _) = await RunAsync($"-s {Quote(serial)} shell {command}", ct);
        return stdout;
    }

    public async Task<(string stdout, string stderr)> RunAsync(string args, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _adbPath,
            Arguments = args,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("无法启动 adb.exe");
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync(ct);
        return (await outTask, await errTask);
    }

    public static string Quote(string s) => $"\"{s.Replace("\"", "\\\"")}\"";
}
