using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Tandem.App.Services;
using Tandem.Core.Calls;

namespace Tandem.App.Calls;

public enum CallsState { NotSupported, Off, Starting, Ready, Connecting, NoPhone, NotPaired, TakenByAnotherApp, Unreachable, Problem }

/// <summary>
/// Phone calls on this PC over Bluetooth. Runs the call process (<see cref="CallHost"/>) while calls
/// are turned on, and holds what the call window and the Phone page show. UI thread only, except where noted.
/// </summary>
public sealed partial class CallService : ObservableObject
{
    private readonly SettingsStore _settings;
    private readonly PhoneSession _session;
    private readonly DispatcherQueue _ui;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly HashSet<string> _announced = [];
    private StreamWriter? _host;
    private Stream? _pipe;
    private int _generation;
    private int _failures;

    public CallService(SettingsStore settings, PhoneSession session, DispatcherQueue ui)
    {
        _settings = settings;
        _session = session;
        _ui = ui;
        State = CallsPackage.IsSupported ? CallsState.Off : CallsState.NotSupported;
    }

    /// <summary>A call started, changed or ended.</summary>
    public event Action<CallInfo>? CallChanged;

    public bool IsSupported => State != CallsState.NotSupported;
    public bool IsOn => _settings.Current.CallsOn;
    /// <summary>Calls arrive over Bluetooth, so the phone app's call alerts would be duplicates.</summary>
    public bool IsReady => State == CallsState.Ready;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(IsReady), nameof(HelpButton), nameof(IsWorking))]
    public partial CallsState State { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial IReadOnlyList<CallPhone> Phones { get; private set; } = [];

    /// <summary>False while a Bluetooth headset is connected to the PC: Windows can't play calls here then.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool CanPlayHere { get; private set; } = true;

    public bool HasWindowsBug { get; } = WindowsCallBug.Affects(Environment.OSVersion.Version.Build, WindowsRevision());
    public bool IsWorking => State is CallsState.Starting or CallsState.Connecting;

    private string PhoneName => Phones.FirstOrDefault(p => p.Id == _settings.Current.CallsPhone)?.Name ?? "your phone";

    public string StatusText => State switch
    {
        CallsState.Off => "Answer calls here and talk with this PC's microphone and speakers.",
        CallsState.Starting => "Starting…",
        CallsState.Ready when !CanPlayHere => $"{PhoneName}'s calls ring here. To talk here too, disconnect the Bluetooth headset from this PC.",
        CallsState.Ready => $"{PhoneName}'s calls ring here. Answer them here to talk through this PC.",
        _ when IsOn && HasWindowsBug => $"This Windows version has a bug that stops phone calls. Install {WindowsCallBug.FixKb} under Optional updates, then restart the PC.",
        CallsState.Connecting => $"Connecting to {PhoneName} over Bluetooth…",
        CallsState.NoPhone => "Pair your phone with this PC over Bluetooth, and allow calls on the phone. Tandem does the rest.",
        CallsState.NotPaired => $"{PhoneName} isn't paired with this PC over Bluetooth any more. Pair it again to get its calls.",
        CallsState.TakenByAnotherApp => $"Another app has {PhoneName}'s calls, probably Phone Link. Remove the phone there: Phone Link → Settings → My devices.",
        CallsState.Unreachable => $"Can't reach {PhoneName} over Bluetooth. Check that Bluetooth is on and the phone is close. Tandem keeps trying.",
        CallsState.Problem => Problem ?? "Something went wrong.",
        _ => "",
    };

    /// <summary>Label of the button that opens the right Windows page, or null.</summary>
    public string? HelpButton => State switch
    {
        CallsState.Off or CallsState.NotSupported or CallsState.Starting or CallsState.Ready => null,
        _ when HasWindowsBug => "Open Optional updates",
        CallsState.NoPhone or CallsState.NotPaired or CallsState.Unreachable => "Open Bluetooth settings",
        _ => null,
    };

    public async Task OpenHelpAsync() => await Windows.System.Launcher.LaunchUriAsync(new Uri(
        HasWindowsBug ? "ms-settings:windowsupdate-optionalupdates" : "ms-settings:bluetooth"));

    public void Start()
    {
        if (IsSupported && IsOn) _ = RunAsync(++_generation);
    }

    public void TurnOn()
    {
        _settings.Current.CallsOn = true;
        _settings.Save();
        _failures = 0;
        Start();
    }

    public async Task TurnOffAsync()
    {
        _settings.Current.CallsOn = false;
        _settings.Save();
        await StopAsync();
        if (IsSupported) State = CallsState.Off;
    }

    /// <summary>Ends the call process; it gives the phone's calls back first.</summary>
    public async Task StopAsync()
    {
        _generation++;
        var pipe = _pipe;
        _host = null;
        _pipe = null;
        // The pipe, not the writer: closing the writer fails while a message is still on its way.
        if (pipe is not null) await pipe.DisposeAsync();
    }

    public void UsePhone(CallPhone phone)
    {
        _settings.Current.CallsPhone = phone.Id;
        _settings.Save();
        _ = SendAsync(new ToCallHost(CallCommand.Use, phone.Id));
        OnPropertyChanged(nameof(StatusText));
    }

    public string? SelectedPhone => _settings.Current.CallsPhone;

    public Task AnswerAsync(CallInfo call) => SendAsync(new ToCallHost(CallCommand.Answer, call.Id));
    public Task DeclineAsync(CallInfo call) => SendAsync(new ToCallHost(CallCommand.Decline, call.Id));
    public Task HangUpAsync(CallInfo call) => SendAsync(new ToCallHost(CallCommand.HangUp, call.Id));
    public Task SetMutedAsync(CallInfo call, bool muted) => SendAsync(new ToCallHost(muted ? CallCommand.Mute : CallCommand.Unmute, call.Id));
    public Task SetSoundAsync(CallInfo call, bool onPc) => SendAsync(new ToCallHost(onPc ? CallCommand.SoundToPc : CallCommand.SoundToPhone, call.Id));

    private async Task RunAsync(int generation)
    {
        State = CallsState.Starting;
        try
        {
            await CallsPackage.EnsureRegisteredAsync();
            if (generation != _generation) return;
            var name = "tandem-calls-" + Guid.NewGuid().ToString("N");
            await using var pipe = CallPipe.CreateServer(name);
            CallsPackage.Start($"{CallHost.Arg} {name}");
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                await pipe.WaitForConnectionAsync(timeout.Token);
            if (generation != _generation) return;

            _pipe = pipe;
            _host = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            State = CallsState.Connecting;
            // Never wait for a message to arrive before reading: the call process speaks first too.
            if (_settings.Current.CallsPhone is { } phone) _ = SendAsync(new ToCallHost(CallCommand.Use, phone));
            using var reader = new StreamReader(pipe, Encoding.UTF8);
            using var silence = new CancellationTokenSource(CallPipe.FirstWordLimit);
            while (await reader.ReadLineAsync(silence.Token) is { } line)
            {
                silence.CancelAfter(Timeout.InfiniteTimeSpan); // it's alive; from here on it only speaks when something changes
                if (generation != _generation) return;
                if (CallProtocol.Read<FromCallHost>(line) is { } message) Handle(message);
            }
            throw new IOException("the call process stopped");
        }
        catch (Exception e)
        {
            if (generation != _generation) return;
            _host = null;
            _pipe = null;
            CrashLog.Info("calls: " + (e is OperationCanceledException ? "the call process didn't answer" : e.Message));
            _announced.Clear();
            if (++_failures >= 5)
            {
                Problem = "Calls stopped working. Turn them off and on again. " + e.Message;
                State = CallsState.Problem;
                return;
            }
            State = CallsState.Connecting;
            await Task.Delay(TimeSpan.FromSeconds(3 * _failures));
            if (generation == _generation) _ = RunAsync(++_generation);
        }
    }

    private void Handle(FromCallHost message)
    {
        if (message.Phones is { } phones)
        {
            Phones = phones;
            ChoosePhone();
        }
        if (message.Link is { } link) SetLink(link);
        if (message.CanPlayHere is { } here) CanPlayHere = here;
        if (message.Error is { } error) CrashLog.Info("calls: " + error);
        if (message.Call is { } call)
        {
            if (_announced.Add(call.Id + call.Status)) CrashLog.Info($"calls: {call.Status}, sound on {(call.SoundOnPc ? "PC" : "phone")}");
            if (call.Status == CallStatus.Ended) _announced.Clear();
            CallChanged?.Invoke(call);
        }
    }

    private void SetLink(CallLink link)
    {
        CrashLog.Info($"calls: {link}");
        if (link == CallLink.Ready) _failures = 0;
        State = link switch
        {
            CallLink.Ready => CallsState.Ready,
            CallLink.NotPaired => CallsState.NotPaired,
            CallLink.TakenByAnotherApp => CallsState.TakenByAnotherApp,
            CallLink.Unreachable => CallsState.Unreachable,
            CallLink.Connecting => CallsState.Connecting,
            _ => _settings.Current.CallsPhone is null ? CallsState.NoPhone : CallsState.Connecting,
        };
    }

    /// <summary>
    /// First time: the phone Tandem is using if it's paired over Bluetooth too, or the only one there is.
    /// Pairing again gives a phone a new id, so also find it back by name.
    /// </summary>
    private void ChoosePhone()
    {
        var chosen = _settings.Current.CallsPhone;
        if (Phones.Any(p => p.Id == chosen)) return;
        var name = _session.Current?.Name;
        var phone = Phones.FirstOrDefault(p => p.Name == name) ?? (Phones.Count == 1 ? Phones[0] : null);
        if (phone is not null) UsePhone(phone);
        else if (chosen is null) State = CallsState.NoPhone;
    }

#if DEBUG
    /// <summary>Debug builds only: `Tandem.exe --preview-call` shows the call window without a call.</summary>
    public async Task PreviewAsync()
    {
        var call = new CallInfo("preview", CallStatus.Ringing, "Asha Example", "+977 1-5550100", SoundOnPc: true, Muted: false, Outgoing: false);
        CallChanged?.Invoke(call);
        await Task.Delay(9000);
        CallChanged?.Invoke(call with { Status = CallStatus.Talking });
        await Task.Delay(9000);
        CallChanged?.Invoke(call with { Status = CallStatus.Ended });
    }
#endif

    private async Task SendAsync(ToCallHost message)
    {
        await _writeLock.WaitAsync();
        try { if (_host is { } host) await host.WriteLineAsync(CallProtocol.Write(message)); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { /* RunAsync notices and restarts it */ }
        finally { _writeLock.Release(); }
    }

    private static int WindowsRevision() =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR", 0) is int ubr ? ubr : 0;
}
