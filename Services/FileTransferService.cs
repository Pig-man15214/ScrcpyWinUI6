using System.Diagnostics;
using System.Text;

namespace ScrcpyWinUI.Services;

public sealed record TransferResult(bool Success, string Message, string RemotePath);

/// <summary>
/// Pushes local files to the device, sorted by type into standard Android folders.
/// </summary>
public sealed class FileTransferService
{
    private readonly string _adbPath;
    private static readonly HashSet<string> ImageExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".svg", ".tiff"
    };
    private static readonly HashSet<string> DocumentExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".pdf", ".txt", ".md",
        ".rtf", ".odt", ".ods", ".odp", ".csv", ".epub", ".mobi", ".json", ".xml",
        ".log", ".conf", ".ini", ".yaml", ".yml", ".html", ".htm", ".tex"
    };

    public FileTransferService(string adbPath) => _adbPath = adbPath;

    /// <summary>
    /// Decide the destination folder on the device for a local file.
    /// </summary>
    public static string GetRemoteFolder(string localPath)
    {
        var ext = Path.GetExtension(localPath);
        if (ImageExt.Contains(ext)) return "/sdcard/Pictures/scrcpywinui";
        if (DocumentExt.Contains(ext)) return "/sdcard/Documents";
        return "/sdcard/Download";
    }

    public async Task<TransferResult> PushAsync(string serial, string localPath,
        CancellationToken ct = default)
    {
        string folder = GetRemoteFolder(localPath);
        string name = Path.GetFileName(localPath);
        string remote = folder + "/" + name;

        // create folder if needed
        await RunAdbAsync($"-s {AdbService.Quote(serial)} shell mkdir -p {AdbService.Quote(folder)}", ct);

        var (exit, err) = await RunAdbWithExitAsync(
            $"-s {AdbService.Quote(serial)} push {AdbService.Quote(localPath)} {AdbService.Quote(remote)}", ct);
        return exit == 0
            ? new TransferResult(true, $"已发送 {name}", remote)
            : new TransferResult(false, $"失败：{err.Trim()}", remote);
    }

    private async Task RunAdbAsync(string args, CancellationToken ct)
        => await RunAdbWithExitAsync(args, ct);

    private async Task<(int exit, string err)> RunAdbWithExitAsync(string args, CancellationToken ct)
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
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 adb.exe");
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync(ct);
        return (proc.ExitCode, await errTask);
    }
}
