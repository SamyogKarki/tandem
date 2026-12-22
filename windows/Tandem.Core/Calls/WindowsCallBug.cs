namespace Tandem.Core.Calls;

/// <summary>
/// The Windows update of 8 December 2026 (KB5135566) broke phone calls over Bluetooth for every app,
/// Phone Link included. KB5143899 (11 December) fixes it, but it's an optional update, so PCs can stay
/// in between. https://learn.microsoft.com/windows/release-health/status-windows-11-26h2
/// </summary>
public static class WindowsCallBug
{
    public const string FixKb = "KB5143899";
    private const int FirstBroken = 10248;
    private const int FirstFixed = 10253;

    /// <param name="build">e.g. 26300</param>
    /// <param name="revision">The number after the dot (UBR), e.g. 10251</param>
    public static bool Affects(int build, int revision) =>
        build is 26100 or 26200 or 26300 && revision is >= FirstBroken and < FirstFixed;
}
