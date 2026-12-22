using AdvancedSharpAdbClient.Models;
using Tandem.Core.Adb;

namespace Tandem.Core.Pairing;

public enum PairingStage
{
    WaitingForScan,
    Pairing,
    Connecting,
    Connected,
}

/// <summary>Pairs a phone over wireless debugging and waits until adb sees it online.</summary>
public sealed class PairingService(AdbHost adb)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan AutoConnectGrace = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Waits for the phone to scan the QR code, pairs, and returns the connected device serial.
    /// Runs until paired or <paramref name="ct"/> is cancelled.
    /// </summary>
    public async Task<string> PairWithQrAsync(QrPairing qr, IProgress<PairingStage>? progress, CancellationToken ct)
    {
        progress?.Report(PairingStage.WaitingForScan);
        MdnsService service;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var services = await adb.GetMdnsServicesAsync(ct).ConfigureAwait(false);
            var match = services.FirstOrDefault(s => s.Type == MdnsService.PairingType && s.Instance == qr.ServiceName);
            if (match is not null)
            {
                service = match;
                break;
            }
            await Task.Delay(PollInterval, ct).ConfigureAwait(false);
        }

        progress?.Report(PairingStage.Pairing);
        var guid = await adb.PairAsync(service.Endpoint, qr.Password, ct).ConfigureAwait(false);
        return await WaitForConnectionAsync(guid, service.Host, progress, ct).ConfigureAwait(false);
    }

    /// <summary>Fallback: "Pair device with pairing code" on the phone shows an IP:port and a 6-digit code.</summary>
    public async Task<string> PairWithCodeAsync(string endpoint, string code, IProgress<PairingStage>? progress, CancellationToken ct)
    {
        if (!MdnsService.TryParseEndpoint(endpoint.Trim(), out var host, out _))
            throw new ArgumentException("Enter the IP address and port shown on the phone, like 192.168.1.20:37123.");
        progress?.Report(PairingStage.Pairing);
        var guid = await adb.PairAsync(endpoint.Trim(), code.Trim(), ct).ConfigureAwait(false);
        return await WaitForConnectionAsync(guid, host, progress, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// After pairing, adb's mDNS auto-connect normally brings the device online within a
    /// couple of seconds. If it doesn't, connect explicitly. The phone can be advertised more than
    /// once, with old ports that no longer answer, so try each address until one works.
    /// </summary>
    private async Task<string> WaitForConnectionAsync(string guid, string host, IProgress<PairingStage>? progress, CancellationToken ct)
    {
        progress?.Report(PairingStage.Connecting);
        var started = DateTime.UtcNow;
        var tried = new HashSet<string>(StringComparer.Ordinal);
        while (DateTime.UtcNow - started < ConnectTimeout)
        {
            ct.ThrowIfCancellationRequested();
            var devices = await adb.GetDevicesAsync(ct).ConfigureAwait(false);
            var online = devices.FirstOrDefault(d => d.State == DeviceState.Online &&
                (d.Serial.StartsWith(guid, StringComparison.Ordinal) || d.Serial.StartsWith(host + ":", StringComparison.Ordinal)));
            if (online is not null)
            {
                progress?.Report(PairingStage.Connected);
                return online.Serial;
            }

            if (DateTime.UtcNow - started > AutoConnectGrace)
            {
                var services = await adb.GetMdnsServicesAsync(ct).ConfigureAwait(false);
                if (services.Where(s => IsThisPhone(s, guid, host)).Select(s => s.Endpoint).FirstOrDefault(tried.Add) is { } endpoint)
                {
                    try { await adb.ConnectAsync(endpoint, ct).ConfigureAwait(false); continue; }
                    catch (Exception e) when (e is AdbCommandException or TimeoutException) { /* an old port; try the next one */ }
                }
            }
            await Task.Delay(PollInterval, ct).ConfigureAwait(false);
        }
        throw new TimeoutException("Paired, but your phone didn't connect. On the phone, turn Wireless debugging off and on again. " +
                                   "Tandem then connects by itself.");
    }

    public static bool IsThisPhone(MdnsService service, string guid, string host) =>
        service.Type == MdnsService.ConnectType && (service.BaseInstance == guid || service.Host == host);
}
