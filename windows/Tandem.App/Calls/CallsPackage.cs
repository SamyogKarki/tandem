using System.Runtime.InteropServices;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace Tandem.App.Calls;

/// <summary>
/// Registers the small package that gives Tandem's call process an app identity, and starts that
/// process. Windows only accepts it unsigned in Developer Mode; elsewhere it has to be signed with a
/// certificate Windows trusts, which Tandem doesn't have yet.
/// </summary>
internal static class CallsPackage
{
    public const string Name = "SamyogKarki.Tandem.Calls";
    private const string Publisher = "CN=Samyog Karki";
    private static readonly Version Version = new(1, 0, 0, 0);

    /// <summary>Windows 11, and allowed to register the package.</summary>
    public static bool IsSupported => Environment.OSVersion.Version.Build >= 22000 && IsDeveloperMode;

    private static bool IsDeveloperMode =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock",
            "AllowDevelopmentWithoutDevLicense", 0) is 1;

    /// <summary>True in the call process: this Tandem.exe was started through the package.</summary>
    public static bool IsThisProcess
    {
        get
        {
            var length = 0u;
            if (GetCurrentPackageFullName(ref length, null) == AppModelErrorNoPackage || length == 0) return false;
            var name = new char[length];
            return GetCurrentPackageFullName(ref length, name) == 0 && new string(name).StartsWith(Name + "_", StringComparison.Ordinal);
        }
    }

    /// <summary>Registers the package for this copy of Tandem, unless it already is.</summary>
    public static async Task EnsureRegisteredAsync()
    {
        var manager = new PackageManager();
        var here = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        if (Find(manager) is { } existing)
        {
            var v = existing.Id.Version;
            var where = Path.TrimEndingDirectorySeparator(existing.EffectiveExternalPath ?? "");
            if (new Version(v.Major, v.Minor, v.Build, v.Revision) == Version && where.Equals(here, StringComparison.OrdinalIgnoreCase)) return;
            await manager.RemovePackageAsync(existing.Id.FullName);
        }
        var result = await manager.RegisterPackageByUriAsync(new Uri(Path.Combine(here, "Calls", "AppxManifest.xml")),
            new RegisterPackageOptions { ExternalLocationUri = new Uri(here), DeveloperMode = true });
        if (!result.IsRegistered)
            throw new InvalidOperationException($"Windows didn't accept Tandem's calling part: {result.ErrorText.Trim()} (0x{result.ExtendedErrorCode?.HResult:X8})");
    }

    public static async Task RemoveAsync()
    {
        var manager = new PackageManager();
        if (Find(manager) is { } existing) await manager.RemovePackageAsync(existing.Id.FullName);
    }

    /// <summary>Starts the call process. Only a start through Windows' app activation gives it the identity.</summary>
    public static int Start(string arguments)
    {
        var package = Find(new PackageManager()) ?? throw new InvalidOperationException("Tandem's calling part isn't registered.");
        var manager = (IApplicationActivationManager)new ApplicationActivationManager();
        Marshal.ThrowExceptionForHR(manager.ActivateApplication(package.Id.FamilyName + "!Calls", arguments, 0, out var pid));
        return pid;
    }

    private static Package? Find(PackageManager manager) => manager.FindPackagesForUser("", Name, Publisher).FirstOrDefault();

    private const int AppModelErrorNoPackage = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint length, [Out] char[]? name);

    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    private class ApplicationActivationManager;

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D")]
    private interface IApplicationActivationManager
    {
        [PreserveSig]
        int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, [MarshalAs(UnmanagedType.LPWStr)] string arguments, int options, out int processId);
    }
}
