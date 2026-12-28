using System.Text.Json;
using Tandem.Core.Mirroring;

namespace Tandem.App.Services;

public sealed class AppSettings
{
    public int MirrorMaxSize { get; set; } = 1600;
    public int MirrorBitRateMbps { get; set; } = 8;
    public int MirrorMaxFps { get; set; } = 60;
    public bool MirrorAudio { get; set; } = true;
    public bool MirrorScreenOff { get; set; }
    public bool MirrorAlwaysOnTop { get; set; }
    public bool ShareClipboard { get; set; } = true;
    public bool ShowHiddenFiles { get; set; }
    public bool ShowNotifications { get; set; } = true;
    /// <summary>Apps whose notifications stay on the phone: package → app name (for the "turned off" list).</summary>
    public Dictionary<string, string> MutedApps { get; set; } = [];
    /// <summary>No pop-ups until then (calls still ring). Null = not paused.</summary>
    public DateTime? NotificationsPausedUntil { get; set; }
    /// <summary>When off, pop-ups say only which app a notification is from (privacy on shared screens).</summary>
    public bool ShowMessageText { get; set; } = true;
    /// <summary>Phones (hardware serials) where the user allowed HyperOS clipboard access; re-applied after the phone restarts.</summary>
    public List<string> ClipboardAllowedPhones { get; set; } = [];
    /// <summary>The Store's rules: nothing starts by itself until the user says so.</summary>
    public bool StartWithWindows { get; set; } = !AppIdentity.IsStore;
    /// <summary>Whether we've told the user that closing the window keeps Tandem in the tray.</summary>
    public bool TrayHintShown { get; set; }
    /// <summary>Phones that have connected to this PC, for the switcher.</summary>
    public List<KnownPhone> Phones { get; set; } = [];
    /// <summary>Hardware serial of the phone the user last picked (or first connected).</summary>
    public string? SelectedPhone { get; set; }
    /// <summary>Take the phone's calls over Bluetooth, and which phone (a Windows device id).</summary>
    public bool CallsOn { get; set; }
    public string? CallsPhone { get; set; }
    /// <summary>Name of the last phone that connected; when set, a disconnected Home shows "Looking for …" rather than the full setup guide.</summary>
    public string? LastPhoneName { get; set; }
    /// <summary>BrandGuide id, for brand-specific wording ("OS version" vs "Build number").</summary>
    public string? PhoneBrand { get; set; }
    public string DownloadFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Tandem");

    public MirrorOptions ToMirrorOptions(string windowTitle, bool clipboardBridgeRunning) => new()
    {
        MaxSize = MirrorMaxSize,
        BitRateMbps = MirrorBitRateMbps,
        MaxFps = MirrorMaxFps,
        ForwardAudio = MirrorAudio,
        TurnScreenOff = MirrorScreenOff,
        AlwaysOnTop = MirrorAlwaysOnTop,
        ClipboardAutosync = !clipboardBridgeRunning,
        WindowTitle = windowTitle,
    };
}

/// <summary>A phone Tandem has seen. <paramref name="Brand"/> is a BrandGuide id.</summary>
public sealed record KnownPhone(string Serial, string Name, string Brand);

/// <summary>Settings live in %LOCALAPPDATA%\Tandem\settings.json.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;

    public SettingsStore()
    {
        var dir = AppIdentity.DataFolder;
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "settings.json");
        Current = Load();
    }

    public AppSettings Current { get; }

    public event Action? Changed;

    public void Save()
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Json));
        File.Move(tmp, _path, overwrite: true);
        Changed?.Invoke();
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Json) ?? new AppSettings();
        }
        catch (JsonException)
        {
            // Corrupt file: start fresh rather than refusing to launch.
        }
        return new AppSettings();
    }
}
