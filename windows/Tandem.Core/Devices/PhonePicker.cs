namespace Tandem.Core.Devices;

/// <summary>
/// Which of the connected phones Tandem works with. Phones are told apart by hardware serial.
/// Not thread-safe; the app calls it on the UI thread.
/// </summary>
/// <param name="wanted">The phone used last time, or null.</param>
public sealed class PhonePicker(string? wanted, Func<DateTime>? clock = null)
{
    /// <summary>
    /// How long to wait for the phone in use before turning to another connected one. Wi-Fi drops
    /// last seconds; jumping to another phone each time would send the clipboard to the wrong one.
    /// </summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly Func<DateTime> _now = clock ?? (() => DateTime.UtcNow);
    private DateTime? _missingSince;
    /// <summary>The user picked a phone that isn't here: wait for it, however long it takes.</summary>
    private bool _picked;

    /// <summary>The phone in use, or the one being waited for.</summary>
    public string? Wanted { get; private set; } = wanted;

    /// <summary>Set after <see cref="Update"/> returned null although another phone is connected: ask again after this.</summary>
    public TimeSpan? AskAgainIn { get; private set; }

    public void Choose(string serial)
    {
        Wanted = serial;
        _picked = true;
    }

    public void Forget(string serial)
    {
        if (Wanted != serial) return;
        Wanted = null;
        _picked = false;
    }

    /// <summary>The phone to use, given what's connected now. Null: none yet, keep waiting.</summary>
    public PhoneConnection? Update(IReadOnlyList<PhoneConnection> connected)
    {
        AskAgainIn = null;
        var phone = connected.FirstOrDefault(p => p.Info.HardwareSerial == Wanted);
        if (phone is null)
        {
            _missingSince ??= _now();
            if (connected.Count == 0 || _picked) return null;
            var left = Patience - (_now() - _missingSince.Value);
            if (Wanted is not null && left > TimeSpan.Zero)
            {
                AskAgainIn = left;
                return null;
            }
            phone = connected[0];
        }
        Wanted = phone.Info.HardwareSerial;
        _missingSince = null;
        _picked = false; // found it; from now on a drop is just a drop
        return phone;
    }

    /// <summary>
    /// While adding a phone: the one that just turned up, if it's the one being added. Usually it's
    /// new to Tandem. A phone used before counts too if it's the brand the user is setting up, but
    /// another known phone that happens to reconnect meanwhile doesn't.
    /// </summary>
    public static PhoneConnection? FindAdded(IEnumerable<PhoneConnection> connected, IReadOnlySet<string> before,
        IReadOnlySet<string> known, Func<PhoneConnection, bool> isTheBrand) =>
        connected.FirstOrDefault(p => !before.Contains(p.Info.HardwareSerial) &&
                                      (!known.Contains(p.Info.HardwareSerial) || isTheBrand(p)));
}
