using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Tandem.Core.Devices;

namespace Tandem.App.Services;

/// <summary>
/// The phone Tandem is working with right now, as bindable UI state.
/// Fed by <see cref="DeviceTracker"/>; all property changes happen on the UI thread.
/// </summary>
public sealed partial class PhoneSession : ObservableObject
{
    private readonly DispatcherQueue _ui;
    private readonly SettingsStore _settings;
    private DeviceSnapshot _snapshot = DeviceSnapshot.Empty;
    private readonly PhonePicker _picker;
    private CancellationTokenSource? _batteryCts;
    private CancellationTokenSource? _controlCts;

    public PhoneSession(DeviceTracker tracker, SettingsStore settings, DispatcherQueue ui)
    {
        _ui = ui;
        _settings = settings;
        _picker = new PhonePicker(settings.Current.SelectedPhone);
        tracker.Changed += snapshot => _ui.TryEnqueue(() => Apply(snapshot));
    }

    /// <summary>The list of phones, their names or which are connected changed (UI thread).</summary>
    public event Action? PhonesChanged;

    public IReadOnlyList<KnownPhone> Known => _settings.Current.Phones;
    public IReadOnlyList<PhoneConnection> Connected => _snapshot.Phones;
    public bool IsOnline(string serial) => _snapshot.Phones.Any(p => p.Info.HardwareSerial == serial);

    /// <summary>The phone in use, or the one being waited for. Null before the first phone.</summary>
    public KnownPhone? Current => Known.FirstOrDefault(p => p.Serial == _picker.Wanted);

    /// <summary>Switches to a phone. If it isn't connected, Home says it's looking for it.</summary>
    public void Choose(string serial)
    {
        _picker.Choose(serial);
        if (_settings.Current.SelectedPhone != serial)
        {
            _settings.Current.SelectedPhone = serial;
            _settings.Save();
        }
        Refresh();
        PhonesChanged?.Invoke();
    }

    /// <summary>Takes a phone off the list. It comes back if it connects again.</summary>
    public void Forget(string serial)
    {
        _settings.Current.Phones.RemoveAll(p => p.Serial == serial);
        if (_settings.Current.SelectedPhone == serial) _settings.Current.SelectedPhone = null;
        _settings.Save();
        _picker.Forget(serial);
        Refresh();
        PhonesChanged?.Invoke();
    }

    /// <summary>
    /// Xiaomi phones block mouse/keyboard control until "USB debugging (Security settings)" is on.
    /// While blocked we re-check every couple of seconds, so the Home page notices the switch
    /// being flipped without the user having to press anything.
    /// </summary>
    [ObservableProperty]
    public partial bool ControlBlocked { get; private set; }

    /// <summary>Raised when a blocked phone becomes controllable (for a "you're all set" message).</summary>
    public event Action? ControlUnlocked;

    public BrandGuide Brand => Phone is { } p ? BrandGuide.ForManufacturer(p.Info.Manufacturer) : BrandGuide.ById(_settings.Current.PhoneBrand);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected), nameof(Name), nameof(Details), nameof(TransportGlyph))]
    public partial PhoneConnection? Phone { get; private set; }

    [ObservableProperty]
    public partial bool HasUnauthorizedDevice { get; private set; }

    [ObservableProperty]
    public partial bool AdbReady { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BatteryText), nameof(BatteryGlyph))]
    public partial BatteryInfo? Battery { get; private set; }

    public bool IsConnected => Phone is not null;
    public string Name => Phone?.Info.Name ?? "";

    public string Details
    {
        get
        {
            if (Phone is not { } p) return "";
            var via = p.Info.Transport == PhoneTransport.Usb ? "USB" : "Wi-Fi";
            var maker = p.Info.Manufacturer.Length > 0 && !p.Info.Name.StartsWith(p.Info.Manufacturer, StringComparison.OrdinalIgnoreCase)
                ? p.Info.Manufacturer + " · "
                : "";
            return $"{maker}Android {p.Info.AndroidVersion} · Connected over {via}";
        }
    }

    public string TransportGlyph => Phone?.Info.Transport == PhoneTransport.Usb ? "\uE88E" : "\uE701";

    public string BatteryText => Battery is { } b ? $"{b.Level}%{(b.Charging ? " · Charging" : "")}" : "";

    /// <summary>Segoe Fluent Icons Battery0–10 (EBA0–EBAA) and BatteryCharging0–10 (EBAB–EBB5).</summary>
    public string BatteryGlyph => Battery is { } b
        ? ((char)((b.Charging ? 0xEBAB : 0xEBA0) + Math.Clamp((int)Math.Round(b.Level / 10.0), 0, 10))).ToString()
        : "";

    private void Apply(DeviceSnapshot snapshot)
    {
        _snapshot = snapshot;
        HasUnauthorizedDevice = snapshot.HasUnauthorizedDevice;
        Remember(snapshot.Phones);
        Refresh();
        PhonesChanged?.Invoke();
    }

    /// <summary>Adds new phones to the list and keeps names current (people rename their phones).</summary>
    private void Remember(IReadOnlyList<PhoneConnection> phones)
    {
        var known = _settings.Current.Phones;
        var changed = false;
        foreach (var info in phones.Select(p => p.Info))
        {
            var entry = new KnownPhone(info.HardwareSerial, info.Name, BrandGuide.ForManufacturer(info.Manufacturer).Id);
            var i = known.FindIndex(p => p.Serial == entry.Serial);
            if (i >= 0 && known[i] == entry) continue;
            if (i >= 0) known[i] = entry;
            else known.Add(entry);
            changed = true;
        }
        if (changed) _settings.Save();
    }

    /// <summary>Works out which phone to use now (see <see cref="PhonePicker"/>).</summary>
    private void Refresh()
    {
        var next = _picker.Update(_snapshot.Phones);
        if (_picker.AskAgainIn is { } wait)
        {
            // Another phone is here, but the one in use gets a little time to come back.
            _ = Task.Delay(wait + TimeSpan.FromMilliseconds(200)).ContinueWith(_ => _ui.TryEnqueue(() =>
            {
                if (Phone is not null) return;
                Refresh();
                PhonesChanged?.Invoke();
            }), TaskScheduler.Default);
        }
        if (next?.Serial != Phone?.Serial) Use(next);
    }

    private void Use(PhoneConnection? next)
    {
        Phone = next;
        Battery = null;
        ControlBlocked = false;
        _batteryCts?.Cancel();
        _controlCts?.Cancel();
        if (next is not null)
        {
            _batteryCts = new CancellationTokenSource();
            _ = PollBatteryAsync(next, _batteryCts.Token);
            _controlCts = new CancellationTokenSource();
            _ = WatchControlAsync(next, _controlCts.Token);

            // Remember the phone: next time Home says "Looking for …" instead of the full guide.
            _settings.Current.LastPhoneName = next.Info.Name;
            _settings.Current.PhoneBrand = BrandGuide.ForManufacturer(next.Info.Manufacturer).Id;
            _settings.Current.SelectedPhone ??= next.Info.HardwareSerial;
            _settings.Save();
        }
    }

    private async Task WatchControlAsync(PhoneConnection phone, CancellationToken ct)
    {
        var wasBlocked = false;
        while (!ct.IsCancellationRequested)
        {
            bool allowed;
            try
            {
                allowed = await PhoneChecks.CanControlAsync(phone, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return; // can't tell; don't nag
            }
            catch (OperationCanceledException)
            {
                return;
            }
            _ui.TryEnqueue(() =>
            {
                if (ct.IsCancellationRequested) return;
                ControlBlocked = !allowed;
                if (allowed && wasBlocked) ControlUnlocked?.Invoke();
            });
            if (allowed) return;
            wasBlocked = true;
            try { await Task.Delay(TimeSpan.FromSeconds(2), ct); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task PollBatteryAsync(PhoneConnection phone, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var battery = await phone.GetBatteryAsync(ct);
                _ui.TryEnqueue(() => { if (!ct.IsCancellationRequested) Battery = battery; });
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Transient adb hiccup; the tracker will notice a real disconnect.
            }
            try { await Task.Delay(TimeSpan.FromSeconds(45), ct); } catch (OperationCanceledException) { return; }
        }
    }
}
