using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace ScrcpyWinUI.Services;

public sealed record EncoderInfo(string Codec, string Name, string Kind);

public sealed record ScrcpyOptions
{
    public string Serial { get; set; } = "";
    public int MaxSize { get; set; } = 0;       // 0 = native
    public int MaxFps { get; set; } = 0;        // 0 = unlimited
    public string VideoBitRate { get; set; } = "8M";
    public string VideoCodec { get; set; } = "h264";   // h264/h265/av1/vp8/vp9
    public string VideoEncoder { get; set; } = "";     // empty = scrcpy default
    public bool ShowTouches { get; set; }
    public bool TurnScreenOff { get; set; }
    public bool StayAwake { get; set; }
    public bool NoAudio { get; set; }
    public bool AudioSourceMic { get; set; }   // forward phone mic audio to PC
    public bool AlwaysOnTop { get; set; }
    public int Rotation { get; set; }          // 0/90/180/270
    public bool Vsync { get; set; }            // SDL 渲染垂直同步（防撕裂，略增延迟）
}

public sealed class ScrcpyController
{
    private readonly string _scrcpyPath;
    private Process? _process;
    private IntPtr _hostHwnd;
    private IntPtr _scrcpyHwnd;
    private string _windowTitle = "";
    private CancellationTokenSource? _watchCts;
    private int _instanceSeq;
    private ScrcpyOptions? _lastOptions;      // 用于音频失败后降级重连
    private bool _audioFallbackTried;          // 每次用户主动 Start 只降级一次，防死循环

    public event Action<string>? StatusChanged;
    public event Action? PlaybackEnded;
    public event Action? AudioFallbackTriggered;  // 音频设备被占用，已自动静音（UI 置灰提示）

    public bool IsRunning => _process is { HasExited: false };
    public IntPtr WindowHandle => _scrcpyHwnd;

    public ScrcpyController(string scrcpyPath)
    {
        _scrcpyPath = scrcpyPath;
    }

    public void SetHostWindow(IntPtr hwnd) => _hostHwnd = hwnd;

    /// <summary>
    /// Ask scrcpy to enumerate encoders on the connected device (no projection started).
    /// </summary>
    public async Task<List<EncoderInfo>> ListEncodersAsync(CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _scrcpyPath,
            Arguments = "--list-encoders",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("无法启动 scrcpy.exe");
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync(ct);
        var output = await outTask + "\n" + await errTask;

        var list = new List<EncoderInfo>();
        var rx = new Regex(@"--video-codec=(\S+)\s+--video-encoder=(\S+)\s+(\(hw\)|\(sw\))",
            RegexOptions.IgnoreCase);
        foreach (Match m in rx.Matches(output))
        {
            string codec = m.Groups[1].Value;
            string name = m.Groups[2].Value;
            string kind = m.Groups[3].Value == "(hw)" ? "硬件" : "软件";
            if (list.All(x => x.Name != name))
                list.Add(new EncoderInfo(codec, name, kind));
        }
        return list;
    }

    public void Start(ScrcpyOptions options)
    {
        if (IsRunning) Stop();
        _lastOptions = options;
        _audioFallbackTried = false;   // 用户每次点「开始投屏」都给音频一次新机会
        Launch(options);
    }

    private void Launch(ScrcpyOptions options)
    {
        _instanceSeq++;
        _windowTitle = $"ScrcpyWinUI_Embedded_{_instanceSeq}_{Guid.NewGuid():N}";
        var args = BuildArguments(options, _windowTitle);

        var psi = new ProcessStartInfo
        {
            FileName = _scrcpyPath,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,          // hide the console window
            RedirectStandardOutput = true,  // consume output so pipes never fill up
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        // scrcpy 4.x+ (SDL3) 默认禁用垂直同步以提升响应速度；显式设置可消除画面撕裂。
        // 显式写 "0" 而非留空，避免外部已设置的 SDL_RENDER_VSYNC 干扰"关"状态。
        psi.Environment["SDL_RENDER_VSYNC"] = options.Vsync ? "1" : "0";
        _process = Process.Start(psi)
            ?? throw new InvalidOperationException("无法启动 scrcpy.exe");

        StatusChanged?.Invoke("正在连接设备并等待投屏窗口…");
        _watchCts?.Cancel();
        _watchCts = new CancellationTokenSource();
        var proc = _process;
        var token = _watchCts.Token;
        _ = ConsumeOutputAsync(proc, options, token);
        _ = WatchForWindowAsync(token);
    }

    private async Task ConsumeOutputAsync(Process proc, ScrcpyOptions options, CancellationToken ct)
    {
        try
        {
            var lines = proc.StandardOutput.ReadToEndAsync();
            var errs = proc.StandardError.ReadToEndAsync();
            await Task.WhenAll(lines, errs);
            var all = (await lines + "\n" + await errs)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries);

            // 音频设备打不开（WASAPI 被其它程序独占，如 Salt Player 独占模式）：
            // scrcpy 会报 "Could not open audio device" + "Demuxer error" 并退出。
            // 此时自动以 --no-audio 重连，保住投屏；只有用户主动开始才给一次机会。
            bool audioDeviceFailed = all.Any(l =>
                l.Contains("Could not open audio device", StringComparison.OrdinalIgnoreCase)
                || l.Contains("WASAPI", StringComparison.OrdinalIgnoreCase));
            bool audioWasEnabled = !options.NoAudio || options.AudioSourceMic;
            if (audioDeviceFailed && audioWasEnabled && !_audioFallbackTried
                && !ct.IsCancellationRequested)
            {
                _audioFallbackTried = true;
                var fallback = options with { NoAudio = true, AudioSourceMic = false };
                StatusChanged?.Invoke("音频设备被占用，已自动关闭音频并重连…");
                AudioFallbackTriggered?.Invoke();
                // 进程已退出，直接重启；不用 Start() 以免重置降级标志
                Launch(fallback);
                return;
            }

            foreach (var line in all)
            {
                if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
                    StatusChanged?.Invoke("scrcpy 错误：" + line.Trim());
            }

            // 走到这里说明进程已自然退出（非降级重连）。由输出读取末尾统一收口，
            // 避免原来的 Exited 事件与这里竞态；Stop() 主动停止时 ct 已取消，不触发。
            if (!ct.IsCancellationRequested && proc == _process)
                OnExited();
        }
        catch { /* process gone */ }
    }

    private static string BuildArguments(ScrcpyOptions o, string title)
    {
        var sb = new StringBuilder();
        sb.Append($"--window-title={AdbService.Quote(title)} ");
        sb.Append("--window-borderless ");  // no SDL caption; we draw our own frame
        if (!string.IsNullOrWhiteSpace(o.Serial))
            sb.Append($"-s {AdbService.Quote(o.Serial)} ");
        if (o.MaxSize > 0) sb.Append($"--max-size={o.MaxSize} ");
        if (o.MaxFps > 0) sb.Append($"--max-fps={o.MaxFps} ");
        if (!string.IsNullOrWhiteSpace(o.VideoBitRate))
            sb.Append($"--video-bit-rate={o.VideoBitRate} ");
        if (!string.IsNullOrWhiteSpace(o.VideoCodec))
            sb.Append($"--video-codec={o.VideoCodec} ");
        if (!string.IsNullOrWhiteSpace(o.VideoEncoder))
            sb.Append($"--video-encoder={AdbService.Quote(o.VideoEncoder)} ");
        if (o.ShowTouches) sb.Append("--show-touches ");
        if (o.TurnScreenOff) sb.Append("--turn-screen-off ");
        if (o.StayAwake) sb.Append("--stay-awake ");
        if (o.NoAudio) sb.Append("--no-audio ");
        if (o.AudioSourceMic && !o.NoAudio) sb.Append("--audio-source=mic ");
        if (o.AlwaysOnTop) sb.Append("--always-on-top ");
        if (o.Rotation != 0) sb.Append($"--rotation={o.Rotation} ");
        return sb.ToString().Trim();
    }

    private async Task WatchForWindowAsync(CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            var hwnd = NativeMethods.FindWindowByTitle(_windowTitle);
            if (hwnd != IntPtr.Zero)
            {
                _scrcpyHwnd = hwnd;
                if (_hostHwnd != IntPtr.Zero)
                    NativeMethods.EmbedAsChild(hwnd, _hostHwnd);
                StatusChanged?.Invoke("投屏已连接");
                return;
            }
            if (_process is { HasExited: true })
            {
                StatusChanged?.Invoke("scrcpy 已退出，请查看错误信息");
                return;
            }
            try { await Task.Delay(200, ct); }
            catch (OperationCanceledException) { return; }
        }
        StatusChanged?.Invoke("等待投屏窗口超时，请检查设备连接");
    }

    public void Stop()
    {
        _watchCts?.Cancel();
        _scrcpyHwnd = IntPtr.Zero;
        if (_process is { HasExited: false })
        {
            try { _process.Kill(entireProcessTree: true); }
            catch { /* already gone */ }
        }
        _process = null;
        StatusChanged?.Invoke("投屏已停止");
    }

    private void OnExited()
    {
        _watchCts?.Cancel();
        if (_scrcpyHwnd != IntPtr.Zero) _scrcpyHwnd = IntPtr.Zero;
        _process = null;
        StatusChanged?.Invoke("投屏连接已断开");
        PlaybackEnded?.Invoke();
    }
}
