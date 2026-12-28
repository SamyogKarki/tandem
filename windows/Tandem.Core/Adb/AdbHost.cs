using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;

namespace Tandem.Core.Adb;

public sealed record AdbResult(int ExitCode, string StdOut, string StdErr)
{
    public string Combined => (StdOut + "\n" + StdErr).Trim();
}

/// <summary>
/// Owns the local adb server (always the bundled adb.exe) and runs the few adb commands
/// that are simplest through the CLI: mDNS discovery, pairing and connecting.
/// Everything else goes through <see cref="Client"/> over the adb server socket.
/// </summary>
public sealed partial class AdbHost(ToolPaths tools)
{
    public ToolPaths Tools { get; } = tools;
    public AdbClient Client { get; } = new();

    public async Task StartServerAsync(CancellationToken ct = default)
    {
        var server = new AdbServer(Client);
        await server.StartServerAsync(Tools.AdbExe, restartServerIfNewer: false, ct).ConfigureAwait(false);
    }

    /// <summary>Everything adb knows about right now, online or not (see <see cref="AdbDeviceList"/>).</summary>
    public async Task<IReadOnlyList<DeviceData>> GetDevicesAsync(CancellationToken ct = default)
    {
        using var socket = Client.CreateAdbSocket();
        await socket.SendAdbRequestAsync("host:devices-l", ct).ConfigureAwait(false);
        await socket.ReadAdbResponseAsync(ct).ConfigureAwait(false);
        return AdbDeviceList.Parse(await socket.ReadStringAsync(ct).ConfigureAwait(false));
    }

    public async Task<AdbResult> RunAsync(IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(Tools.AdbExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start adb.exe");
        var stdout = proc.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = proc.StandardError.ReadToEndAsync(CancellationToken.None);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException($"adb {string.Join(' ', args)} timed out");
        }
        return new AdbResult(proc.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }

    /// <summary>Phones on the network, from adb and from asking ourselves (see <see cref="DirectDiscovery"/>).</summary>
    public async Task<IReadOnlyList<MdnsService>> GetMdnsServicesAsync(CancellationToken ct = default)
    {
        var direct = DirectDiscovery.FindAsync(TimeSpan.FromSeconds(1), ct);
        var r = await RunAsync(["mdns", "services"], TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
        // Ours first: those answered just now, while adb also lists ones that are gone.
        return (await direct.ConfigureAwait(false)).Concat(MdnsService.ParseList(r.StdOut)).DistinctBy(s => (s.Type, s.Endpoint)).ToList();
    }

    /// <summary>Returns the device guid (e.g. "adb-R58M123-AbCdEf") on success.</summary>
    public async Task<string> PairAsync(string endpoint, string password, CancellationToken ct = default)
    {
        var r = await RunAsync(["pair", endpoint, password], TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
        return ParsePairOutput(r.Combined);
    }

    public async Task ConnectAsync(string endpoint, CancellationToken ct = default)
    {
        var r = await RunAsync(["connect", endpoint], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        // adb connect exits 0 even on failure; the text is the only reliable signal.
        if (!r.Combined.Contains("connected to", StringComparison.OrdinalIgnoreCase) ||
            r.Combined.Contains("failed", StringComparison.OrdinalIgnoreCase))
            throw new AdbCommandException("Could not connect: " + r.Combined);
    }

    /// <summary>
    /// Removes port forwards left behind by a previous Tandem that didn't exit cleanly
    /// (crash, killed from Task Manager). Leftovers keep dead connections alive on the phone,
    /// which then stops answering new ones. Only Tandem forwards to these socket names:
    /// the companion's and the clipboard bridge's (scrcpy's own mirroring uses reverse tunnels).
    /// </summary>
    public async Task<int> RemoveStaleForwardsAsync(CancellationToken ct = default)
    {
        var list = await RunAsync(["forward", "--list"], TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
        var removed = 0;
        foreach (var (serial, local) in ParseStaleForwards(list.StdOut))
        {
            var r = await RunAsync(["-s", serial, "forward", "--remove", local], TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            if (r.ExitCode == 0) removed++;
        }
        return removed;
    }

    /// <summary>Lines of `adb forward --list` ("serial local remote") that point at Tandem's sockets.</summary>
    public static IEnumerable<(string Serial, string Local)> ParseStaleForwards(string forwardList)
    {
        foreach (var line in forwardList.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // From the end: the serial itself can contain spaces ("adb-… (2)._adb-tls-connect._tcp").
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) continue;
            var remote = parts[^1];
            if (remote == "localabstract:tandem_companion" || remote.StartsWith("localabstract:scrcpy_", StringComparison.Ordinal))
                yield return (string.Join(' ', parts[..^2]), parts[^2]);
        }
    }

    public static string ParsePairOutput(string output)
    {
        var m = PairSuccessRegex().Match(output);
        if (!m.Success)
            throw new AdbCommandException(string.IsNullOrWhiteSpace(output) ? "Pairing failed." : output.Trim());
        return m.Groups["guid"].Value;
    }

    [GeneratedRegex(@"Successfully paired to \S+ \[guid=(?<guid>[^\]]+)\]")]
    private static partial Regex PairSuccessRegex();
}

public sealed class AdbCommandException(string message) : Exception(message);
