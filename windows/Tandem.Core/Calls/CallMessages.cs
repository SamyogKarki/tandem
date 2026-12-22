using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tandem.Core.Calls;

public enum CallStatus { Ringing, Dialing, Talking, Held, Ended }

/// <summary>Where the phone's Bluetooth calls stand.</summary>
public enum CallLink
{
    /// <summary>Not taking calls.</summary>
    Off,
    Connecting,
    /// <summary>Calls on the phone show up here.</summary>
    Ready,
    /// <summary>The phone isn't paired with this PC over Bluetooth.</summary>
    NotPaired,
    /// <summary>Windows gives a phone's calls to one app at a time; another one (Phone Link) has them.</summary>
    TakenByAnotherApp,
    /// <summary>Paired, but out of reach or Bluetooth is off on one side.</summary>
    Unreachable,
}

/// <summary>A phone Windows can take calls from. <paramref name="Address"/> is its Bluetooth address (12 hex digits), if known.</summary>
public sealed record CallPhone(string Id, string Name, string? Address);

/// <summary>One call as it is right now. The name and number are shown, never logged.</summary>
public sealed record CallInfo(string Id, CallStatus Status, string? Name, string? Number, bool SoundOnPc, bool Muted, bool Outgoing);

/// <summary>What the call host tells Tandem. Exactly one of the parts is set.</summary>
public sealed record FromCallHost(
    IReadOnlyList<CallPhone>? Phones = null,
    CallLink? Link = null,
    CallInfo? Call = null,
    bool? CanPlayHere = null,
    string? Error = null);

public enum CallCommand { Use, Release, Answer, Decline, HangUp, Mute, Unmute, SoundToPc, SoundToPhone }

/// <summary>What Tandem asks of the call host. <paramref name="Id"/> is a phone for Use, otherwise a call.</summary>
public sealed record ToCallHost(CallCommand Command, string? Id = null);

/// <summary>
/// The call host is a second Tandem process with a Windows app identity, which Windows requires for
/// phone calls. The two talk in JSON lines over a pipe.
/// </summary>
public static class CallProtocol
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string Write<T>(T message) => JsonSerializer.Serialize(message, Json);

    /// <summary>Null for a line that isn't a message we know (e.g. from a different version).</summary>
    public static T? Read<T>(string line) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(line, Json); }
        catch (JsonException) { return null; }
    }
}
