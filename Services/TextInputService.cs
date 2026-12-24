using System.Text;

namespace ScrcpyWinUI.Services;

/// <summary>
/// Sends text (including Chinese) to the device via the ADBKeyboard IME.
/// ADB_INPUT_B64 carries base64 so no escaping issues; IME is switched temporarily
/// and restored afterwards.
/// 长文本按 UTF-8 字节分块逐段发送：Windows CreateProcess 命令行上限 32767 字符，
/// 单条 am broadcast 的 base64 一旦超限整条命令会被截断，导致注入失效。
/// </summary>
public sealed class TextInputService
{
    private const string AdbIme = "com.android.adbkeyboard/.AdbIME";
    // 每块原始 UTF-8 字节上限。4000 字节 → base64 约 5336 字符，远低于 32767。
    private const int ChunkByteBudget = 4000;
    private readonly AdbService _adb;

    public TextInputService(AdbService adb) => _adb = adb;

    public async Task<bool> IsAvailableAsync(string serial, CancellationToken ct = default)
    {
        var outp = await _adb.ShellAsync(serial, "ime list -s", ct);
        return outp.Contains("com.android.adbkeyboard", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<string> SendAsync(string serial, string text, bool restoreIme = true,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return "文本为空";

        string previous = (await _adb.ShellAsync(serial, "settings get secure default_input_method", ct)).Trim();
        bool needSwitch = !previous.Contains("adbkeyboard", StringComparison.OrdinalIgnoreCase);

        if (needSwitch)
            await _adb.ShellAsync(serial, $"ime set {AdbIme}", ct);

        try
        {
            var chunks = SplitByUtf8Bytes(text, ChunkByteBudget).ToList();
            for (int i = 0; i < chunks.Count; i++)
            {
                // ADBKeyboard 2.0: ADB_INPUT_B64 with --es msg <base64>
                var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(chunks[i]));
                await _adb.ShellAsync(serial,
                    $"am broadcast -a ADB_INPUT_B64 --es msg {b64}", ct);
            }
            return chunks.Count > 1
                ? $"已输入 {text.Length} 个字符（分 {chunks.Count} 段）"
                : $"已输入 {text.Length} 个字符";
        }
        finally
        {
            if (needSwitch && restoreIme && !string.IsNullOrWhiteSpace(previous) && previous != "null")
            {
                await Task.Delay(300, ct);
                await _adb.ShellAsync(serial, $"ime set {previous}", ct);
            }
        }
    }

    /// <summary>
    /// 按 UTF-8 字节预算切分字符串，且不在多字节字符（中文/emoji 代理对）中间切断。
    /// 用 Rune 遍历保证代理对完整；单块超预算时（极端长 rune）仍单独成块。
    /// </summary>
    private static IEnumerable<string> SplitByUtf8Bytes(string text, int maxBytes)
    {
        var chunk = new StringBuilder();
        int bytes = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            int n = rune.Utf8SequenceLength;
            if (bytes + n > maxBytes && chunk.Length > 0)
            {
                yield return chunk.ToString();
                chunk.Clear();
                bytes = 0;
            }
            chunk.Append(rune.ToString());
            bytes += n;
        }
        if (chunk.Length > 0) yield return chunk.ToString();
    }

    public async Task SendKeyEventAsync(string serial, string key, CancellationToken ct = default)
        => await _adb.ShellAsync(serial, $"input keyevent {key}", ct);
}
