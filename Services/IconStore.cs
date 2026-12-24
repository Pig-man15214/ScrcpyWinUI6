using System.Text.Json;

namespace ScrcpyWinUI.Services;

/// <summary>
/// Persists per-device custom icons. Icons are copied into %LOCALAPPDATA%\ScrcpyWinUI\Icons
/// so they survive the original file being moved/deleted.
/// </summary>
public sealed class IconStore
{
    private readonly string _root;
    private readonly string _mapPath;
    private Dictionary<string, string> _map = new(StringComparer.OrdinalIgnoreCase);

    public IconStore()
    {
        _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ScrcpyWinUI", "Icons");
        Directory.CreateDirectory(_root);
        _mapPath = Path.Combine(_root, "icons.json");
        Load();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_mapPath)) return;
            var json = File.ReadAllText(_mapPath);
            _map = JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch { _map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
    }

    private void Save()
    {
        try { File.WriteAllText(_mapPath, JsonSerializer.Serialize(_map)); }
        catch { /* ignore */ }
    }

    /// <summary>
    /// Copy an image into our store and associate it with a serial.
    /// </summary>
    public string SetIcon(string serial, string sourcePath)
    {
        var ext = Path.GetExtension(sourcePath);
        if (string.IsNullOrWhiteSpace(ext)) ext = ".png";
        var safe = string.Concat(serial.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-'));
        var dest = Path.Combine(_root, safe + ext);
        File.Copy(sourcePath, dest, overwrite: true);
        _map[serial] = dest;
        Save();
        return dest;
    }

    public void ClearIcon(string serial)
    {
        if (_map.Remove(serial)) Save();
    }

    public string? GetIcon(string serial) =>
        _map.TryGetValue(serial, out var path) && File.Exists(path) ? path : null;
}
