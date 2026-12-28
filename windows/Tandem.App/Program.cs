using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Tandem.App.Services;
using Velopack;

namespace Tandem.App;

/// <summary>
/// Custom entry point (DISABLE_XAML_GENERATED_MAIN) so only one Tandem runs: launching it
/// again, e.g. from the Start menu while it sits in the tray, just brings the window back.
/// </summary>
public static class Program
{
    /// <summary>Must match the Start menu shortcut and the toast registration (ToastPresenter).</summary>
    public const string AppUserModelId = "SamyogKarki.Tandem";

    [STAThread]
    private static int Main(string[] args)
    {
        // This is the call process, not the app.
        if (AppIdentity.IsCallProcess) return Calls.CallHost.Run(args);
        // Windows starts the Store version by itself when a call comes in. A running Tandem already shows
        // the call, and opening its window on top would only be in the way.
        if (AppIdentity.IsStore && IsStartedForCall()) return 0;

        if (!AppIdentity.IsStore) SetUpInstalledCopy();
        WinRT.ComWrappersSupport.InitializeComWrappers();

        // The version from GitHub and the one from the Store can both be on a PC, but not run together:
        // they'd take the phone's link from each other.
        using var only = new Mutex(true, "SamyogKarki.Tandem.Running", out var first);
        var main = AppInstance.FindOrRegisterForKey("Tandem.Main");
        if (!main.IsCurrent)
        {
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            // Redirect off the STA thread; blocking on it here could deadlock.
            Task.Run(() => main.RedirectActivationToAsync(activation).AsTask()).Wait();
            return 0;
        }
        if (!first && !WaitForPrevious(only))
        {
            MessageBox(IntPtr.Zero, "The other version of Tandem is running. Quit it first: right-click its icon next to the clock and choose Quit Tandem.",
                "Tandem", MbIconInformation);
            return 0;
        }

        AppIdentity.MoveIn();
        Application.Start(init =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
        return 0;
    }

    private static bool IsStartedForCall()
    {
        try { return Windows.ApplicationModel.AppInstance.GetActivatedEventArgs()?.Kind == Windows.ApplicationModel.Activation.ActivationKind.PhoneCallActivation; }
        catch (Exception) { return false; } // then it's an ordinary start
    }

    /// <summary>After an update or a quick restart, the Tandem before this one may still be closing.</summary>
    private static bool WaitForPrevious(Mutex running)
    {
        try { return running.WaitOne(TimeSpan.FromSeconds(4)); }
        catch (AbandonedMutexException) { return true; }
    }

    /// <summary>What the Store does by itself for its version.</summary>
    private static void SetUpInstalledCopy()
    {
        // First of all: when the installer starts Tandem to install, update or uninstall it, this
        // does that part and exits. It also finishes an update that downloaded last time.
        VelopackApp.Build()
            .SetAppUserModelId(AppUserModelId)
            .OnBeforeUninstallFastCallback(_ => InstallHooks.BeforeUninstall())
            .Run();

        // Before any window exists: ties taskbar grouping, pinning and notifications to one identity.
        SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
    }

    private const uint MbIconInformation = 0x40;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, PreserveSig = false)]
    private static extern void SetCurrentProcessExplicitAppUserModelID(string appId);
}
