using System.Text;
using System.Text.RegularExpressions;

namespace ScrcpyWinUI.Services;

public sealed class PhoneNotification
{
    public string Key { get; set; } = "";
    public string Package { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime Time { get; set; } = DateTime.Now;

    /// <summary>Fingerprint includes content so updated notifications (progress, music) are reported.</summary>
    public string Fingerprint => Key + "\u0001" + Title + "\u0001" + Text;
}

/// <summary>
/// Polls Android notification dumpsys and reports new/updated notifications.
/// </summary>
public sealed class NotificationService
{
    private readonly AdbService _adb;
    private readonly Dictionary<string, string> _seen = new();  // key -> last fingerprint
    private bool _primed;
    private string? _serial;
    private int _consecutiveEmpty;

    public event Action<PhoneNotification>? NotificationReceived;
    public string? CurrentSerial => _serial;

    public NotificationService(AdbService adb) => _adb = adb;

    public void SetDevice(string? serial)
    {
        _serial = serial;
        _seen.Clear();
        _primed = false;
        _consecutiveEmpty = 0;
    }

    public async Task PollAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_serial)) return;
        var dump = await _adb.ShellAsync(_serial, "dumpsys notification --noredact", ct);

        // Guard: if dumpsys returned a transient empty/broken result, skip entirely.
        // Never prime from an empty dump (that used to poison _seen permanently).
        if (string.IsNullOrWhiteSpace(dump) || !dump.Contains("NotificationRecord", StringComparison.Ordinal))
        {
            _consecutiveEmpty++;
            if (_consecutiveEmpty >= 3) { _primed = false; _seen.Clear(); }
            return;
        }
        _consecutiveEmpty = 0;

        var items = Parse(dump);
        if (items.Count == 0) return;

        if (!_primed)
        {
            foreach (var n in items) _seen[n.Key] = n.Fingerprint;
            _primed = true;
            return;
        }

        var currentKeys = new HashSet<string>();
        foreach (var n in items)
        {
            currentKeys.Add(n.Key);
            if (_seen.TryGetValue(n.Key, out var old))
            {
                if (old == n.Fingerprint) continue;  // unchanged
                _seen[n.Key] = n.Fingerprint;        // updated content -> report again
            }
            else
            {
                _seen[n.Key] = n.Fingerprint;
            }
            NotificationReceived?.Invoke(n);
        }

        // Remove keys no longer present so a re-posted notification is detected
        if (_seen.Count > 200)
        {
            foreach (var k in _seen.Keys.Where(k => !currentKeys.Contains(k)).ToList())
                _seen.Remove(k);
        }
    }

    public static List<PhoneNotification> Parse(string dump)
    {
        var result = new List<PhoneNotification>();
        var recRegex = new Regex(@"NotificationRecord\(0x[0-9a-fA-F]+: pkg=(\S+)", RegexOptions.Compiled);
        var keyRegex = new Regex(@"key=(\S+?):\s", RegexOptions.Compiled);
        var lines = dump.Replace("\r", "").Split('\n');

        PhoneNotification? current = null;
        foreach (var line in lines)
        {
            var m = recRegex.Match(line);
            if (m.Success)
            {
                var km = keyRegex.Match(line);
                current = new PhoneNotification
                {
                    Key = km.Success ? km.Groups[1].Value : Guid.NewGuid().ToString(),
                    Package = m.Groups[1].Value,
                    Time = DateTime.Now
                };
                result.Add(current);
                continue;
            }
            if (current is null) continue;

            var t = line.Trim();
            if (t.StartsWith("tickerText=") && string.IsNullOrEmpty(current.Title))
            {
                var v = t["tickerText=".Length..];
                if (v != "null") current.Title = v;
            }
            else if (t.StartsWith("android.title="))
            {
                var v = ExtractString(t);
                if (!string.IsNullOrEmpty(v)) current.Title = v;
            }
            else if (t.StartsWith("android.text="))
            {
                var v = ExtractString(t);
                if (!string.IsNullOrEmpty(v)) current.Text = v;
            }
        }
        return result;
    }

    private static string ExtractString(string line)
    {
        int p = line.IndexOf('=');
        if (p < 0) return "";
        var v = line[(p + 1)..].Trim();
        if (v.StartsWith("String (", StringComparison.Ordinal) && v.EndsWith(")"))
            return v[8..^1].Trim();
        if (v.StartsWith("String ", StringComparison.Ordinal)) return v[7..].Trim();
        return v == "null" ? "" : v;
    }

    public static string ExportText(IEnumerable<PhoneNotification> items)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ScrcpyWinUI 通知导出");
        sb.AppendLine("导出时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.AppendLine("========================================");
        foreach (var n in items)
        {
            sb.AppendLine($"[{n.Time:yyyy-MM-dd HH:mm:ss}] {n.Package}");
            sb.AppendLine($"  标题: {n.Title}");
            sb.AppendLine($"  内容: {n.Text}");
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
