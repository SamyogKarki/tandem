using System.Runtime.InteropServices;

namespace Tandem.App.Calls;

/// <summary>Windows' own ring sound, for phones that don't send theirs over Bluetooth.</summary>
internal static class Ringer
{
    private const uint Async = 0x0001, NoDefault = 0x0002, Loop = 0x0008, FileName = 0x00020000;
    private static bool _ringing;

    public static void Set(bool ring)
    {
        if (ring == _ringing) return;
        _ringing = ring;
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Ring01.wav");
        PlaySound(ring ? file : null, IntPtr.Zero, ring ? Async | NoDefault | Loop | FileName : 0);
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string? sound, IntPtr module, uint flags);
}
