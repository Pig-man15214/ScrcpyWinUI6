using System.Diagnostics;
using System.Text;

namespace ScrcpyWinUI.Services;

/// <summary>
/// Reverse tethering: lets the phone use the PC's network over USB.
/// Wraps gnirehtet (Genymobile, Rust build): installs its VPN client APK on the
/// device and runs the relay process on the PC. No root required.
/// </summary>
public sealed class ReverseTetherService
{
    private readonly string _adbPath;
    private readonly string _exePath;
    private readonly string _apkPath;
    private Process? _relay;
    private string? _serial;

    public event Action<string>? StatusChanged;

    public bool IsRunning => _relay is { HasExited: false };

    public ReverseTetherService(string adbPath)
    {
        _adbPath = adbPath;
        var dir = AppContext.BaseDirectory;
        var toolDir = Path.Combine(dir, "Tools");
        if (!Directory.Exists(toolDir) || !File.Exists(Path.Combine(toolDir, "gnirehtet.exe")))
            toolDir = dir;   // fallback: files next to the exe
        _exePath = Path.Combine(toolDir, "gnirehtet.exe");
        _apkPath = Path.Combine(toolDir, "gnirehtet.apk");
    }

    public bool IsAvailable => File.Exists(_exePath) && File.Exists(_apkPath);

    /// <summary>
    /// Start reverse tethering for one device: install client if needed, then
    /// launch the relay (which also starts the device-side VPN via adb).
    /// </summary>
    public async Task StartAsync(string serial, bool turnOffWifi, CancellationToken ct = default)
    {
        if (!IsAvailable)
            throw new FileNotFoundException("未找到 gnirehtet.exe / gnirehtet.apk（应放在程序目录）");
        if (IsRunning) return;

        _serial = serial;

        // install the VPN client if missing
        var (listed, _) = await RunAdbAsync($"-s {AdbService.Quote(serial)} shell pm list packages com.genymobile.gnirehtet", ct);
        if (!listed.Contains("com.genymobile.gnirehtet", StringComparison.OrdinalIgnoreCase))
        {
            StatusChanged?.Invoke("正在安装手机端客户端…");
            await RunAdbAsync($"-s {AdbService.Quote(serial)} push {AdbService.Quote(_apkPath)} /data/local/tmp/gnirehtet.apk", ct);
            var (install, _) = await RunAdbAsync($"-s {AdbService.Quote(serial)} shell pm install -r /data/local/tmp/gnirehtet.apk", ct);
            if (!install.Contains("Success", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("手机端客户端安装失败：" + install.Trim());
        }

        if (turnOffWifi)
            await RunAdbAsync($"-s {AdbService.Quote(serial)} shell svc wifi disable", ct);

        StatusChanged?.Invoke("正在建立 USB 网络隧道…");

        var psi = new ProcessStartInfo
        {
            FileName = _exePath,
            Arguments = $"run {AdbService.Quote(serial)}",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        psi.Environment["PATH"] = Path.GetDirectoryName(_adbPath) + Path.PathSeparator +
                                  (Environment.GetEnvironmentVariable("PATH") ?? "");
        var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 gnirehtet 转发进程");
        _relay = proc;
        proc.Exited += (_, _) =>
        {
            if (_relay == proc) _relay = null;
            StatusChanged?.Invoke("USB 网享已断开");
        };
        proc.EnableRaisingEvents = true;
        _ = ConsumeAsync(proc);

        // wait for the device-side VPN to come up (tun0 gets an address)
        for (int i = 0; i < 20; i++)
        {
            await Task.Delay(500, ct);
            var (ip, _) = await RunAdbAsync($"-s {AdbService.Quote(serial)} shell ip addr show tun0", ct);
            if (ip.Contains("inet ", StringComparison.Ordinal))
            {
                StatusChanged?.Invoke("已连接 · 手机正在通过电脑上网");
                return;
            }
            if (proc.HasExited) throw new InvalidOperationException("转发进程提前退出");
        }
        StatusChanged?.Invoke("隧道已启动（等待手机 VPN 授权）");
    }

    /// <summary>Stop the device VPN and relay; optionally restore the phone WiFi.</summary>
    public async Task StopAsync(bool restoreWifi, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(_serial))
        {
            try { await RunExeAsync($"stop {AdbService.Quote(_serial)}", ct); }
            catch { /* best effort */ }
            if (restoreWifi)
            {
                try { await RunAdbAsync($"-s {AdbService.Quote(_serial)} shell svc wifi enable", ct); }
                catch { /* best effort */ }
            }
        }
        if (_relay is not null)
        {
            try { if (!_relay.HasExited) _relay.Kill(); } catch { /* already gone */ }
            _relay = null;
        }
        _serial = null;
        StatusChanged?.Invoke("已关闭 USB 网享");
    }

    private async Task ConsumeAsync(Process proc)
    {
        try
        {
            // drain both streams so the process never blocks on a full buffer
            _ = proc.StandardError.ReadToEndAsync();
            await proc.StandardOutput.ReadToEndAsync();
        }
        catch { }
    }

    private async Task<(string stdout, string stderr)> RunAdbAsync(string args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _adbPath,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("无法运行 adb");
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync(ct);
        return (await outTask, await errTask);
    }

    private async Task RunExeAsync(string args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _exePath,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        psi.Environment["PATH"] = Path.GetDirectoryName(_adbPath) + Path.PathSeparator +
                                  (Environment.GetEnvironmentVariable("PATH") ?? "");
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("无法运行 gnirehtet");
        await p.WaitForExitAsync(ct);
    }
}
