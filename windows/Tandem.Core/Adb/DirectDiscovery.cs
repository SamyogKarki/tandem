using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Tandem.Core.Adb;

/// <summary>
/// Finds phones by asking the network itself and requesting direct answers. adb only listens for
/// multicast ones, which some routers stop passing on (often after a restart); then adb never finds
/// a phone although everything is switched on.
/// </summary>
public static class DirectDiscovery
{
    private static readonly IPEndPoint Group = new(IPAddress.Parse("224.0.0.251"), 5353);

    public static async Task<IReadOnlyList<MdnsService>> FindAsync(TimeSpan listenFor, CancellationToken ct = default)
    {
        var query = DnsMessage.Query([MdnsService.ConnectType, MdnsService.PairingType]);
        // Every network separately: with a VPN running, "the default one" is the wrong one.
        var results = await Task.WhenAll(LocalAddresses().Select(a => AskAsync(a, query, listenFor, ct))).ConfigureAwait(false);
        return results.SelectMany(r => r).Distinct().ToList();
    }

    private static List<IPAddress> LocalAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.SupportsMulticast &&
                            n.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .ToList();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    private static async Task<IReadOnlyList<MdnsService>> AskAsync(IPAddress local, byte[] query, TimeSpan listenFor, CancellationToken ct)
    {
        var found = new List<MdnsService>();
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
            socket.Bind(new IPEndPoint(local, 0));
            using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
            time.CancelAfter(listenFor);
            // Twice: phones doze, and Wi-Fi loses multicast more easily than anything else.
            var again = Task.Run(async () =>
            {
                await socket.SendToAsync(query, Group, time.Token).ConfigureAwait(false);
                await Task.Delay(listenFor / 3, time.Token).ConfigureAwait(false);
                await socket.SendToAsync(query, Group, time.Token).ConfigureAwait(false);
            }, time.Token);
            var buffer = new byte[9000];
            try
            {
                while (true)
                {
                    try
                    {
                        var r = await socket.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0), time.Token).ConfigureAwait(false);
                        found.AddRange(DnsMessage.ReadServices(buffer.AsSpan(0, r.ReceivedBytes), ((IPEndPoint)r.RemoteEndPoint).Address.ToString()));
                    }
                    catch (SocketException e) when (e.SocketErrorCode is SocketError.ConnectionReset or SocketError.MessageSize) { /* someone else's trouble */ }
                }
            }
            catch (OperationCanceledException) { /* time's up */ }
            try { await again.ConfigureAwait(false); } catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
        }
        catch (SocketException) { /* this network went away */ }
        ct.ThrowIfCancellationRequested();
        return found;
    }
}
