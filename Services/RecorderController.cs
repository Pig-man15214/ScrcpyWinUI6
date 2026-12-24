using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace ScrcpyWinUI.Services;

/// <summary>
/// Runs a separate headless scrcpy process to record the device screen to a file.
/// Independent from the projection process, so starting/stopping recording never
/// interrupts the live view.
/// </summary>
public sealed class RecorderController
{
    private const int CREATE_NEW_CONSOLE = 0x00000010;
    private readonly string _scrcpyPath;
    private Process? _process;

    public event Action<string>? StatusChanged;
    public bool IsRecording => _process is { HasExited: false };

    public RecorderController(string scrcpyPath) => _scrcpyPath = scrcpyPath;

    public void Start(string serial, string outputPath, string codec, string encoder)
    {
        Stop();

        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.Append($"--no-window ");                       // no SDL window, no playback
        sb.Append($"--record={AdbService.Quote(outputPath)} ");
        sb.Append($"-s {AdbService.Quote(serial)} ");
        if (!string.IsNullOrWhiteSpace(codec)) sb.Append($"--video-codec={codec} ");
        if (!string.IsNullOrWhiteSpace(encoder)) sb.Append($"--video-encoder={AdbService.Quote(encoder)} ");
        // AAC is universally supported by players; scrcpy's default opus is not
        // decodable by Windows Media Player / many hardware players.
        sb.Append("--audio-codec=aac ");

        var psi = new ProcessStartInfo
        {
            FileName = _scrcpyPath,
            Arguments = sb.ToString().Trim(),
            UseShellExecute = false,
            // CREATE_NEW_CONSOLE gives scrcpy its own console so we can send Ctrl+C
            // on stop; that's how it finalizes the MP4 (writes the moov atom).
            CreateNoWindow = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        // Set creation flags via reflection (ProcessStartInfo has no public setter).
        typeof(ProcessStartInfo).GetField("_creationFlags", BindingFlags.NonPublic | BindingFlags.Instance)
            ?.SetValue(psi, CREATE_NEW_CONSOLE);

        _process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动录制进程");
        // Hide the console window that CREATE_NEW_CONSOLE created.
        NativeMethods.HideConsoleOf((uint)_process.Id);
        _ = ConsumeAsync(_process);
        _process.Exited += (_, _) =>
        {
            _process = null;
            StatusChanged?.Invoke("录制已结束");
        };
        _process.EnableRaisingEvents = true;
        StatusChanged?.Invoke($"正在录制：{Path.GetFileName(outputPath)}");
    }

    private async Task ConsumeAsync(Process proc)
    {
        try
        {
            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            await Task.WhenAll(outTask, errTask);
            var all = (await outTask + "\n" + await errTask)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in all)
                if (line.Contains("Recording complete", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("error", StringComparison.OrdinalIgnoreCase))
                    StatusChanged?.Invoke(line.Trim());
        }
        catch { /* process gone */ }
    }

    public void Stop()
    {
        var proc = _process;
        if (proc is { HasExited: false })
        {
            // Ask scrcpy to stop gracefully (SIGINT) so FFmpeg finalizes the MP4
            // and writes the moov atom. Killing it here is what produced unplayable
            // files with only ftyp/free/mdat and no moov.
            bool sent = NativeMethods.SendCtrlC((uint)proc.Id);
            if (sent)
            {
                try { proc.WaitForExit(5000); } catch { /* ignore */ }
            }
            if (!proc.HasExited)
            {
                // last resort: force kill (file will be incomplete)
                try { proc.Kill(entireProcessTree: true); } catch { /* already gone */ }
            }
        }
        _process = null;
    }
}
