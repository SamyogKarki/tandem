using System.Runtime.InteropServices;

namespace Tandem.App.Services;

/// <summary>
/// Which Tandem this process is. The one from GitHub has no Windows app identity, but its call process
/// does ("…!Calls"). The one from the Microsoft Store has "…!Tandem", and so does its call process.
/// </summary>
internal static class AppIdentity
{
    private static readonly string? AppId = ReadAppId();

    /// <summary>Installed by the Microsoft Store: Windows takes care of updates, shortcuts and uninstalling.</summary>
    public static bool IsStore => AppId == "Tandem";

    public static bool IsCallProcess => AppId == "Calls" || (IsStore && Environment.GetCommandLineArgs().Contains(Calls.CallHost.Arg));

    /// <summary>Settings, pairing secrets, logs and pictures.</summary>
    public static string DataFolder { get; } = IsStore
        ? Windows.Storage.ApplicationData.Current.LocalFolder.Path
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tandem");

    /// <summary>First start of the Store version: take over what the version from GitHub knew, so nobody pairs again.</summary>
    public static void MoveIn()
    {
        if (!IsStore) return;
        var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tandem");
        foreach (var name in new[] { "settings.json", "companions.json" })
        {
            var (from, to) = (Path.Combine(old, name), Path.Combine(DataFolder, name));
            try { if (File.Exists(from) && !File.Exists(to)) File.Copy(from, to); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* start fresh */ }
        }
    }

    private static string? ReadAppId()
    {
        var length = 0u;
        if (GetCurrentApplicationUserModelId(ref length, null) != ErrorInsufficientBuffer) return null;
        var text = new char[length];
        if (GetCurrentApplicationUserModelId(ref length, text) != 0) return null;
        var aumid = new string(text).TrimEnd('\0');
        // Another packaged app that starts us may pass its identity on (a terminal, for example).
        return aumid.Contains("Tandem", StringComparison.Ordinal) ? aumid[(aumid.LastIndexOf('!') + 1)..] : null;
    }

    private const int ErrorInsufficientBuffer = 122;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentApplicationUserModelId(ref uint length, [Out] char[]? aumid);
}
