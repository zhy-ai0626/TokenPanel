using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TokenPanel;

public enum TrayFigure { Tokens, Cost, None }

/// What the user has chosen, kept in %APPDATA%\TokenPanel\settings.json.
public sealed class Options
{
    public Language Language { get; set; }
    public Span Span { get; set; }
    public bool ByCost { get; set; }
    /// The shares by tool and model as pies instead of bars; the panel is then shorter.
    public bool Pie { get; set; }
    public TrayFigure Tray { get; set; }
    /// Tools whose limits are switched off.
    public HashSet<Agent> Hidden { get; set; } = [];
    /// The hint that the app stays in the tray has been shown.
    public bool TrayHint { get; set; }

    private static readonly JsonSerializerOptions json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private string? file;

    /// Without a file nothing is kept, as the tests want it.
    public static Options Load(string? file)
    {
        Options o = new();
        try { if (file != null && File.Exists(file)) o = JsonSerializer.Deserialize<Options>(File.ReadAllBytes(file), json) ?? o; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        o.Hidden ??= [];
        o.file = file;
        return o;
    }

    public void Save()
    {
        if (file == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file + ".new", JsonSerializer.SerializeToUtf8Bytes(this, json));
            File.Move(file + ".new", file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// WorkBuddy's pass in a file that Windows encrypts for this user on this PC.
public sealed class Drawer(string file) : WorkBuddy.IDrawer
{
    private static readonly byte[] use = "TokenPanel: WorkBuddy"u8.ToArray();

    public byte[]? Load()
    {
        try { return File.Exists(file) ? ProtectedData.Unprotect(File.ReadAllBytes(file), use, DataProtectionScope.CurrentUser) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return null; }
    }

    public void Save(byte[]? data)
    {
        try
        {
            if (data == null) { File.Delete(file); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file + ".new", ProtectedData.Protect(data, use, DataProtectionScope.CurrentUser));
            File.Move(file + ".new", file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { }
    }
}
