using System.Text.RegularExpressions;
using AdvancedSharpAdbClient.Models;

namespace Tandem.Core.Adb;

/// <summary>
/// Reads adb's device list ("host:devices-l"). Ours instead of AdvancedSharpAdbClient's, which
/// throws on the whole list if one name has a space in it. That's an everyday name: when Wireless
/// debugging goes off and on quickly, Android advertises the phone as
/// <c>adb-9d397901-NZFVkZ (2)._adb-tls-connect._tcp</c>, because the old name hasn't expired yet.
/// </summary>
public static partial class AdbDeviceList
{
    public static IReadOnlyList<DeviceData> Parse(string output)
    {
        var devices = new List<DeviceData>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = DeviceLine().Match(line);
            if (!m.Success) continue; // "List of devices attached", or something new: skip the line, not the phone
            devices.Add(new DeviceData
            {
                Serial = m.Groups["serial"].Value,
                State = m.Groups["state"].Value switch
                {
                    "device" => DeviceState.Online,
                    "offline" => DeviceState.Offline,
                    "unauthorized" => DeviceState.Unauthorized,
                    "authorizing" => DeviceState.Authorizing,
                    _ => DeviceState.Unknown,
                },
                Product = Property(line, "product"),
                Model = Property(line, "model"),
                Name = Property(line, "device"),
                TransportId = Property(line, "transport_id"),
            });
        }
        return devices;
    }

    private static string Property(string line, string name) =>
        Regex.Match(line, $@"\s{name}:(\S+)") is { Success: true } m ? m.Groups[1].Value : "";

    // The serial is everything before the first word that is an adb connection state.
    [GeneratedRegex(@"^(?<serial>\S.*?)\s+(?<state>device|offline|unauthorized|authorizing|connecting|recovery|rescue|sideload|bootloader|host|detached|no permissions)(\s|$)")]
    private static partial Regex DeviceLine();
}
