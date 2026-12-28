using AdvancedSharpAdbClient.Models;
using Tandem.Core.Adb;

namespace Tandem.Core.Devices;

public sealed record DeviceSnapshot(
    IReadOnlyList<PhoneConnection> Phones,
    bool HasUnauthorizedDevice,
    bool HasOfflineDevice)
{
    public static readonly DeviceSnapshot Empty = new([], false, false);
}

/// <summary>
/// Polls adb for devices and keeps one <see cref="PhoneConnection"/> per physical phone.
/// The same phone plugged in over USB while also on wireless debugging shows up twice in
/// adb; we keep the USB transport because it's faster.
/// </summary>
public sealed class DeviceTracker(AdbHost adb)
{
    private readonly Dictionary<string, PhoneInfo> _infoCache = new(StringComparer.Ordinal);
    private DeviceSnapshot _current = DeviceSnapshot.Empty;

    public event Action<DeviceSnapshot>? Changed;
    public DeviceSnapshot Current => _current;

    /// <summary>Why the phone list couldn't be read, for the log. Raised once until it works again.</summary>
    public event Action<string>? Problem;
    private string? _lastProblem;

    /// <summary>Hardware serials of the phones used with this PC: the ones to look for when they're missing.</summary>
    public Func<IReadOnlyCollection<string>> KnownPhones { get; set; } = () => [];
    /// <summary>A phone adb didn't find by itself was found and connected (its address), for the log.</summary>
    public event Action<string>? FoundDirectly;
    private DateTime _nextSearch = DateTime.UtcNow.AddSeconds(4); // adb usually manages by itself first
    private DateTime _missingSince = DateTime.UtcNow;
    private readonly Dictionary<string, DateTime> _tried = [];

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RefreshAsync(ct).ConfigureAwait(false);
                _lastProblem = null;
                await SearchAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                // adb server restarting or momentarily unreachable; try again next tick.
                if (e.Message != _lastProblem) Problem?.Invoke(_lastProblem = e.Message);
                Publish(DeviceSnapshot.Empty);
                try { await adb.StartServerAsync(ct).ConfigureAwait(false); } catch (Exception) when (!ct.IsCancellationRequested) { }
            }
            await Task.Delay(TimeSpan.FromSeconds(1.5), ct).ConfigureAwait(false);
        }
    }

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        var devices = await adb.GetDevicesAsync(ct).ConfigureAwait(false);
        var phones = new List<PhoneConnection>();
        foreach (var d in devices.Where(d => d.State == DeviceState.Online && !d.IsEmpty))
        {
            if (!_infoCache.TryGetValue(d.Serial, out var info))
            {
                try
                {
                    info = await PhoneConnection.ReadInfoAsync(adb, d, ct).ConfigureAwait(false);
                }
                catch (Exception e) when (e is not OperationCanceledException && devices.Count > 1)
                {
                    // One device going away mid-question shouldn't hide the others.
                    if (e.Message != _lastProblem) Problem?.Invoke(_lastProblem = $"{d.Serial}: {e.Message}");
                    continue;
                }
                _infoCache[d.Serial] = info;
            }
            phones.Add(new PhoneConnection(adb, d, info));
        }

        var deduped = OnePerPhone(phones, _current.Phones);

        var snapshot = new DeviceSnapshot(
            deduped,
            devices.Any(d => d.State is DeviceState.Unauthorized or DeviceState.Authorizing),
            devices.Any(d => d.State == DeviceState.Offline));

        // Forget serials that went away so a re-plugged phone gets fresh info.
        foreach (var gone in _infoCache.Keys.Except(devices.Select(d => d.Serial)).ToList())
            _infoCache.Remove(gone);

        if (!SameAs(_current, snapshot))
            Publish(snapshot);
    }

    /// <summary>
    /// adb can list one phone several times: over USB and Wi-Fi, or under two Wi-Fi names for a
    /// while after a reconnect. Keep USB if there is one, otherwise the connection already in use:
    /// switching would drop the mirror window, clipboard and notifications for nothing.
    /// </summary>
    public static IReadOnlyList<PhoneConnection> OnePerPhone(IEnumerable<PhoneConnection> connections, IReadOnlyList<PhoneConnection> current) =>
        connections
            .GroupBy(p => p.Info.HardwareSerial)
            .Select(g => g.OrderBy(p => p.Info.Transport == PhoneTransport.Usb ? 0 : 1)
                          .ThenBy(p => current.Any(c => c.Serial == p.Serial) ? 0 : 1)
                          .First())
            .OrderBy(p => p.Info.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>
    /// Looks for known phones that aren't connected, in case adb can't hear them. Only phones we know:
    /// other devices on the network may offer adb too, and they're not ours to connect to.
    /// </summary>
    private async Task SearchAsync(CancellationToken ct)
    {
        var missing = KnownPhones().Except(_current.Phones.Select(p => p.Info.HardwareSerial)).ToList();
        if (missing.Count == 0) { _missingSince = DateTime.UtcNow; return; }
        if (DateTime.UtcNow < _nextSearch) return;
        // Often at first, then now and then: a tablet can be away for weeks.
        _nextSearch = DateTime.UtcNow.AddSeconds(DateTime.UtcNow - _missingSince < TimeSpan.FromMinutes(3) ? 5 : 20);

        foreach (var service in await DirectDiscovery.FindAsync(TimeSpan.FromMilliseconds(900), ct).ConfigureAwait(false))
        {
            if (!missing.Any(service.IsPhone)) continue;
            if (_tried.TryGetValue(service.Endpoint, out var last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(30)) continue;
            _tried[service.Endpoint] = DateTime.UtcNow;
            try
            {
                await adb.ConnectAsync(service.Endpoint, ct).ConfigureAwait(false);
                FoundDirectly?.Invoke(service.Endpoint);
                await RefreshAsync(ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is AdbCommandException or TimeoutException)
            {
                // Forgotten pairing, or the port just changed. The next round has the new one.
                Problem?.Invoke($"found {service.Endpoint} but couldn't connect: {e.Message}");
            }
        }
    }

    private void Publish(DeviceSnapshot snapshot)
    {
        if (SameAs(_current, snapshot)) return;
        _current = snapshot;
        Changed?.Invoke(snapshot);
    }

    private static bool SameAs(DeviceSnapshot a, DeviceSnapshot b) =>
        a.HasUnauthorizedDevice == b.HasUnauthorizedDevice &&
        a.HasOfflineDevice == b.HasOfflineDevice &&
        a.Phones.Select(p => p.Serial).SequenceEqual(b.Phones.Select(p => p.Serial));
}
