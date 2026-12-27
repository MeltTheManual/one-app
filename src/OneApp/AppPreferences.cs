using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OneApp;

public sealed class AppPreferences
{
    public const int CurrentSchemaVersion = 6;

    // Clockwise from the top. Users can rearrange it in Settings.
    public static readonly ServiceId[] DefaultWheelOrder =
    {
        ServiceId.Reddit, ServiceId.GitHub, ServiceId.YouTube, ServiceId.Spotify,
        ServiceId.X, ServiceId.WhatsApp, ServiceId.Instagram, ServiceId.HackerTube,
        ServiceId.LinkedIn,
    };

    // Left to right, row by row. Users can rearrange it in Settings.
    public static readonly ServiceId[] DefaultStartOrder =
    {
        ServiceId.YouTube, ServiceId.Spotify, ServiceId.X, ServiceId.Reddit, ServiceId.WhatsApp,
        ServiceId.Instagram, ServiceId.GitHub, ServiceId.HackerTube, ServiceId.LinkedIn,
    };

    public int SchemaVersion { get; set; }
    public ServiceId[] EnabledServices { get; set; } = Enum.GetValues<ServiceId>();
    public bool CloseToTray { get; set; } = true;
    public bool KeepSpotifyPlaying { get; set; }
    public WindowPlacement? Window { get; set; }
    public bool HasSeenQuickGuide { get; set; } = true;
    public ServiceId[] WheelOrder { get; set; } = DefaultWheelOrder.ToArray();
    public ServiceId[] StartOrder { get; set; } = DefaultStartOrder.ToArray();

    /// <summary>The settings file exists but another program holds it; these are only defaults.</summary>
    [JsonIgnore]
    public bool IsFileUnavailable { get; private set; }

    // Keeps saved positions and adds any missing service in its default place order.
    internal static ServiceId[] NormalizeWheelOrder(IEnumerable<ServiceId>? order) =>
        NormalizeOrder(order, DefaultWheelOrder);

    internal static ServiceId[] NormalizeStartOrder(IEnumerable<ServiceId>? order) =>
        NormalizeOrder(order, DefaultStartOrder);

    private static ServiceId[] NormalizeOrder(IEnumerable<ServiceId>? order, ServiceId[] defaults) =>
        (order ?? Array.Empty<ServiceId>())
            .Where(id => Enum.IsDefined(id))
            .Concat(defaults)
            .Distinct()
            .ToArray();

    internal static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OneApp", "settings.json");

    public static AppPreferences Load(out bool recovered)
        => LoadFrom(SettingsPath, out recovered);

    internal static AppPreferences LoadFrom(string path, out bool recovered)
    {
        recovered = false;
        try
        {
            if (!File.Exists(path)) return CreateDefaults();
            var result = JsonSerializer.Deserialize<AppPreferences>(ReadSettingsFile(path));
            if (result is null) throw new JsonException();
            result.EnabledServices = (result.EnabledServices ?? Array.Empty<ServiceId>())
                .Where(id => Enum.IsDefined(id)).Distinct().ToArray();
            if (result.EnabledServices.Length == 0)
            {
                result.EnabledServices = Enum.GetValues<ServiceId>();
                recovered = true;
            }

            if (result.SchemaVersion < 1)
            {
                result.EnabledServices = result.EnabledServices
                    .Concat(new[] { ServiceId.WhatsApp, ServiceId.GitHub })
                    .Distinct()
                    .ToArray();
            }

            if (result.SchemaVersion < 3)
                result.EnabledServices = result.EnabledServices
                    .Append(ServiceId.Instagram)
                    .Distinct()
                    .ToArray();

            if (result.SchemaVersion < 4)
                result.EnabledServices = result.EnabledServices
                    .Append(ServiceId.HackerTube)
                    .Distinct()
                    .ToArray();

            // Schema 5 replaced YouTube Music with Spotify in the same place, so a
            // hidden YouTube Music must not hide Spotify.
            if (result.SchemaVersion < 5)
                result.EnabledServices = result.EnabledServices
                    .Append(ServiceId.Spotify)
                    .Distinct()
                    .ToArray();

            if (result.SchemaVersion < 6)
                result.EnabledServices = result.EnabledServices
                    .Append(ServiceId.LinkedIn)
                    .Distinct()
                    .ToArray();

            result.WheelOrder = NormalizeWheelOrder(result.WheelOrder);
            result.StartOrder = NormalizeStartOrder(result.StartOrder);

            if (result.SchemaVersion < CurrentSchemaVersion)
                result.SchemaVersion = CurrentSchemaVersion;

            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            recovered = true;
            var defaults = CreateDefaults();
            defaults.IsFileUnavailable = ex is not JsonException;
            return defaults;
        }
    }

    // A backup or antivirus program can hold the file for a moment.
    private static string ReadSettingsFile(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return File.ReadAllText(path); }
            catch (IOException) when (attempt < 5) { Thread.Sleep(100); }
        }
    }

    /// <summary>Keeps the old file next to the new one before defaults replace it.</summary>
    internal static void BackUp(string path)
    {
        if (File.Exists(path))
            File.Copy(path, Path.Combine(Path.GetDirectoryName(path)!, "settings.backup.json"), overwrite: true);
    }

    private static AppPreferences CreateDefaults() => new()
    {
        SchemaVersion = CurrentSchemaVersion,
        HasSeenQuickGuide = false,
    };

    public void Save()
        => SaveTo(SettingsPath);

    internal void SaveTo(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this,
                new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

public sealed class WindowPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }

    public bool IsValid => double.IsFinite(Left) && double.IsFinite(Top)
        && double.IsFinite(Width) && double.IsFinite(Height)
        && Width >= 540 && Height >= 460 && Width < 100000 && Height < 100000;
}

public enum LyricsSize { Full, TwoLines, OneLine }

public sealed class LyricsPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; } = LyricsWindow.DefaultWidth;
    public double Height { get; set; } = LyricsWindow.DefaultHeight;
    public bool Pinned { get; set; } = true;
    // Full is the default; the smaller sizes keep their own width.
    public LyricsSize Size { get; set; } = LyricsSize.Full;
    public double CompactWidth { get; set; } = LyricsWindow.DefaultWidth;

    public bool IsValid => double.IsFinite(Left) && double.IsFinite(Top)
        && double.IsFinite(Width) && double.IsFinite(Height)
        && Width >= 240 && Height >= 220 && Width < 100000 && Height < 100000;
}
