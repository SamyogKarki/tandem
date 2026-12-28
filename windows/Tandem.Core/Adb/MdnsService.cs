using System.Text.RegularExpressions;

namespace Tandem.Core.Adb;

/// <summary>One line of `adb mdns services`.</summary>
public sealed partial record MdnsService(string Instance, string Type, string Host, int Port)
{
    public const string PairingType = "_adb-tls-pairing._tcp";
    public const string ConnectType = "_adb-tls-connect._tcp";

    /// <summary>
    /// The phone's own name for this service. Android adds " (2)" and so on when an earlier
    /// advertisement hasn't expired yet, e.g. after Wireless debugging went off and on again.
    /// </summary>
    public string BaseInstance => DuplicateSuffix().Replace(Instance, "");

    /// <summary>Whether this is the Wireless debugging of the phone with this hardware serial ("adb-[serial]-[random]").</summary>
    public bool IsPhone(string hardwareSerial) =>
        Type == ConnectType && hardwareSerial.Length > 0 && Instance.StartsWith($"adb-{hardwareSerial}-", StringComparison.Ordinal);

    public string Endpoint => Host.Contains(':') ? $"[{Host}]:{Port}" : $"{Host}:{Port}";

    /// <summary>
    /// Parses the output of `adb mdns services`:
    /// <code>
    /// List of discovered mdns services
    /// adb-2A221FDH2003RV-vWgGlL	_adb-tls-connect._tcp	192.168.1.10:37153
    /// </code>
    /// Names can contain spaces. Unrecognised lines are skipped.
    /// </summary>
    public static IReadOnlyList<MdnsService> ParseList(string output)
    {
        var result = new List<MdnsService>();
        foreach (var raw in output.Split('\n'))
        {
            var m = ServiceLine().Match(raw.Trim());
            if (!m.Success || !TryParseEndpoint(m.Groups["endpoint"].Value, out var host, out var port)) continue;
            result.Add(new MdnsService(m.Groups["name"].Value, m.Groups["type"].Value.TrimEnd('.'), host, port));
        }
        return result;
    }

    [GeneratedRegex(@"^(?<name>\S.*?)\s+(?<type>_adb\S*)\s+(?<endpoint>\S+)$")]
    private static partial Regex ServiceLine();

    [GeneratedRegex(@" \(\d+\)$")]
    private static partial Regex DuplicateSuffix();

    public static bool TryParseEndpoint(string endpoint, out string host, out int port)
    {
        host = "";
        port = 0;
        var colon = endpoint.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(endpoint[(colon + 1)..], out port) || port is <= 0 or > 65535)
            return false;
        host = endpoint[..colon].Trim('[', ']');
        return host.Length > 0;
    }
}
