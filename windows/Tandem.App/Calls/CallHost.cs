using System.Text;
using Tandem.Core.Calls;
using Windows.ApplicationModel.Calls;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Tandem.App.Calls;

/// <summary>
/// The call process: makes this PC the phone's Bluetooth hands-free, reports calls to Tandem and carries
/// out what it asks. Windows itself plays the caller and sends the microphone. It lives as long as
/// Tandem holds the other end of the pipe, and then gives the phone's calls back.
/// </summary>
internal sealed class CallHost
{
    public const string Arg = "--calls";

    private readonly StreamWriter _out;
    private readonly Lock _writeLock = new();
    private readonly SemaphoreSlim _linkLock = new(1, 1);
    private readonly Dictionary<string, PhoneCall> _calls = [];
    private readonly Dictionary<string, CallInfo> _sent = [];
    /// <summary>Calls answered here, whose sound belongs on this PC. Picking up the phone means talking on the phone.</summary>
    private readonly HashSet<string> _answeredHere = [];
    private string? _phoneId;
    private PhoneLineTransportDevice? _device;
    private CallLink _link = CallLink.Off;
    private BluetoothDevice? _bluetooth;
    private int _failedConnects;
    /// <summary>The phone just connected or disconnected, or Tandem picked another one: look right away.</summary>
    private volatile bool _lookNow;
    private readonly Dictionary<Guid, PhoneLine> _lines = [];

    private CallHost(Stream pipe) => _out = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };

    public static int Run(string[] args)
    {
        // Windows also starts this by itself when a call comes in. Then there's no Tandem to talk to.
        var i = Array.IndexOf(args, Arg);
        if (i < 0 || i + 1 >= args.Length) return 0;
        try
        {
            Task.Run(() => RunAsync(args[i + 1])).Wait();
            return 0;
        }
        catch (AggregateException)
        {
            return 1; // Tandem notices the closed pipe
        }
    }

    private static async Task RunAsync(string pipeName)
    {
        await using var pipe = CallPipe.CreateClient(pipeName);
        await pipe.ConnectAsync(10_000);
        var host = new CallHost(pipe);
        using var stop = new CancellationTokenSource();
        // On its own thread, so that whatever it waits for, Tandem's messages are still read.
        var watch = Task.Run(() => host.WatchAsync(stop.Token));
        var listen = host.ListenAsync(pipe);
        // Without the watch nothing works, so if it breaks, end: Tandem then starts a new call process.
        await Task.WhenAny(listen, watch);
        if (watch.IsFaulted) host.Send(new FromCallHost(Error: "watching the phone: " + watch.Exception.GetBaseException().Message.Trim()));
        stop.Cancel();
        try { await watch; } catch (Exception) { /* cancelled, or reported above */ }
        await host.ReleaseAsync();
    }

    private async Task ListenAsync(Stream pipe)
    {
        using var reader = new StreamReader(pipe, Encoding.UTF8);
        try
        {
            while (await reader.ReadLineAsync() is { } line)
                if (CallProtocol.Read<ToCallHost>(line) is { } message)
                    await HandleAsync(message);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { /* Tandem is gone */ }
    }

    private void Send(FromCallHost message)
    {
        try
        {
            lock (_writeLock) _out.WriteLine(CallProtocol.Write(message));
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { /* closing */ }
    }

    private void SetLink(CallLink link)
    {
        if (_link == link) return;
        _link = link;
        Send(new FromCallHost(Link: link));
    }

    private async Task HandleAsync(ToCallHost message)
    {
        try
        {
            if (message.Command == CallCommand.Use)
            {
                if (_phoneId != message.Id) await ReleaseAsync();
                _phoneId = message.Id;
                _failedConnects = 0;
                _lookNow = true;
                return;
            }
            if (message.Command == CallCommand.Release)
            {
                _phoneId = null;
                await ReleaseAsync();
                return;
            }
            PhoneCall? call;
            lock (_calls) call = message.Id is null ? null : _calls.GetValueOrDefault(message.Id);
            if (call is null) return;
            var status = message.Command switch
            {
                CallCommand.Answer => await AnswerAsync(call),
                CallCommand.Decline => await call.RejectIncomingAsync(),
                CallCommand.HangUp => await call.EndAsync(),
                CallCommand.Mute => await call.MuteAsync(),
                CallCommand.Unmute => await call.UnmuteAsync(),
                CallCommand.SoundToPc => await call.ChangeAudioDeviceAsync(PhoneCallAudioDevice.LocalDevice),
                CallCommand.SoundToPhone => await call.ChangeAudioDeviceAsync(PhoneCallAudioDevice.RemoteDevice),
                _ => PhoneCallOperationStatus.OtherFailure,
            };
            if (status != PhoneCallOperationStatus.Succeeded) Send(new FromCallHost(Error: $"{message.Command}: {status}"));
            await ReportAsync(call);
        }
        catch (Exception e)
        {
            Send(new FromCallHost(Error: $"{message.Command}: {e.Message.Trim()}"));
        }
    }

    private async Task<PhoneCallOperationStatus> AnswerAsync(PhoneCall call)
    {
        lock (_calls) _answeredHere.Add(call.CallId);
        return await call.AcceptIncomingAsync();
    }

    // ---------- the phone ----------

    /// <summary>Keeps the phone connected and looks for calls. The API reports little by itself, so this checks regularly.</summary>
    private async Task WatchAsync(CancellationToken ct)
    {
        var store = await PhoneCallManager.RequestStoreAsync();
        var watcher = store.RequestLineWatcher();
        watcher.LineAdded += async (_, e) => await KeepLineAsync(e.LineId);
        watcher.LineUpdated += async (_, e) => await KeepLineAsync(e.LineId);
        watcher.LineRemoved += (_, e) => { lock (_lines) _lines.Remove(e.LineId); };
        watcher.Start();
        PhoneCallManager.CallStateChanged += OnCallStateChanged;

        IReadOnlyList<CallPhone> phones = [];
        var first = true;
        var nextLinkCheck = DateTime.MinValue;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (_lookNow || DateTime.UtcNow >= nextLinkCheck)
                {
                    _lookNow = false;
                    var now = await FindPhonesAsync();
                    if (first || !now.SequenceEqual(phones)) Send(new FromCallHost(Phones: phones = now));
                    first = false;
                    await CheckLinkAsync(now);
                    // A phone that's away is tried less and less often, up to once a minute. When it comes
                    // back by itself, _lookNow makes this immediate.
                    nextLinkCheck = DateTime.UtcNow.AddSeconds(_link == CallLink.Unreachable ? Math.Min(60, 4 << Math.Min(_failedConnects, 4)) : 5);
                }
                await FindCallsAsync();
                bool busy;
                lock (_calls) busy = _calls.Count > 0;
                await Task.Delay(busy ? 400 : 1000, ct);
            }
        }
        finally
        {
            PhoneCallManager.CallStateChanged -= OnCallStateChanged;
            watcher.Stop();
        }
    }

    private static async Task<IReadOnlyList<CallPhone>> FindPhonesAsync()
    {
        const string address = "System.DeviceInterface.Bluetooth.DeviceAddress";
        var found = await DeviceInformation.FindAllAsync(PhoneLineTransportDevice.GetDeviceSelector(PhoneLineTransport.Bluetooth), [address]);
        return found.Select(d => new CallPhone(d.Id, d.Name, d.Properties.GetValueOrDefault(address) as string)).OrderBy(p => p.Id, StringComparer.Ordinal).ToList();
    }

    private async Task KeepLineAsync(Guid id)
    {
        try
        {
            var line = await PhoneLine.FromIdAsync(id);
            if (line is null) return;
            lock (_lines) _lines[id] = line;
        }
        catch (Exception) { /* it went away again */ }
    }

    /// <summary>
    /// Whether the phone is connected over Bluetooth. (Its PhoneLine can't tell: CanDial stays true even
    /// when the phone's Bluetooth is off.)
    /// </summary>
    private async Task<bool> IsConnectedAsync(CallPhone phone)
    {
        if (phone.Address is not { } address) return true; // can't tell
        if (_bluetooth is null)
        {
            _bluetooth = await BluetoothDevice.FromBluetoothAddressAsync(Convert.ToUInt64(address.Replace(":", ""), 16));
            if (_bluetooth is null) return true;
            _bluetooth.ConnectionStatusChanged += (_, _) => _lookNow = true;
        }
        return _bluetooth.ConnectionStatus == BluetoothConnectionStatus.Connected;
    }

    private void ForgetPhone()
    {
        _device = null;
        _bluetooth?.Dispose();
        _bluetooth = null;
    }

    private async Task CheckLinkAsync(IReadOnlyList<CallPhone> phones)
    {
        await _linkLock.WaitAsync();
        try
        {
            if (_phoneId is not { } id) { SetLink(CallLink.Off); return; }
            if (phones.FirstOrDefault(p => p.Id == id) is not { } phone) { ForgetPhone(); SetLink(CallLink.NotPaired); return; }
            if (_device?.DeviceId != id)
            {
                ForgetPhone();
                _device = PhoneLineTransportDevice.FromId(id);
                _device.AudioRoutingStatusChanged += (d, _) => SendRouting(d);
            }
            // Pairing the phone again silently clears the registration, so look every time.
            var connected = await IsConnectedAsync(phone);
            if (_link == CallLink.Ready && _device.IsRegistered() && connected) return;

            if (_link is CallLink.Off or CallLink.Ready or CallLink.NotPaired) SetLink(CallLink.Connecting);
            if (await _device.RequestAccessAsync() != DeviceAccessStatus.Allowed) { SetLink(CallLink.TakenByAnotherApp); return; }
            if (!_device.IsRegistered()) _device.RegisterApp();
            if (!_device.IsRegistered()) { SetLink(CallLink.TakenByAnotherApp); return; }
            if (!await _device.ConnectAsync()) { _failedConnects++; SetLink(CallLink.Unreachable); return; }
            _failedConnects = 0;
            SetLink(CallLink.Ready);
            SendRouting(_device);
        }
        catch (Exception e)
        {
            _failedConnects++;
            Send(new FromCallHost(Error: "connect: " + e.Message.Trim()));
            SetLink(CallLink.Unreachable);
        }
        finally
        {
            _linkLock.Release();
        }
    }

    private void SendRouting(PhoneLineTransportDevice device) =>
        Send(new FromCallHost(CanPlayHere: device.AudioRoutingStatus != TransportDeviceAudioRoutingStatus.CannotRouteToLocalDevice));

    /// <summary>Gives the phone's calls back, so Phone Link or nobody gets them and the phone stops connecting.</summary>
    private async Task ReleaseAsync()
    {
        await _linkLock.WaitAsync();
        try
        {
            if (_device is not { } device) return;
            ForgetPhone();
            if (await device.RequestAccessAsync() == DeviceAccessStatus.Allowed && device.IsRegistered()) device.UnregisterApp();
            SetLink(CallLink.Off);
        }
        catch (Exception) { /* unpaired meanwhile */ }
        finally
        {
            _linkLock.Release();
        }
    }

    // ---------- calls ----------

    private async void OnCallStateChanged(object? sender, object e) => await FindCallsAsync();

    private readonly SemaphoreSlim _callsLock = new(1, 1);

    private async Task FindCallsAsync()
    {
        if (!await _callsLock.WaitAsync(0)) return;
        try
        {
            List<PhoneLine> lines;
            lock (_lines) lines = _lines.Values.Where(l => l.TransportDeviceId == _phoneId).ToList();
            var active = new HashSet<string>();
            foreach (var line in lines)
            {
                var result = await line.GetAllActivePhoneCallsAsync();
                foreach (var call in result.AllActivePhoneCalls ?? [])
                {
                    active.Add(call.CallId);
                    lock (_calls) _calls[call.CallId] = call;
                    await ReportAsync(call);
                }
            }
            List<string> gone;
            lock (_calls) gone = _calls.Keys.Where(id => !active.Contains(id)).ToList();
            foreach (var id in gone) End(id);
        }
        catch (Exception) { /* the line went away mid-question; next round */ }
        finally
        {
            _callsLock.Release();
        }
    }

    private void End(string id)
    {
        CallInfo? last;
        lock (_calls)
        {
            _calls.Remove(id);
            _answeredHere.Remove(id);
            _sent.Remove(id, out last);
        }
        if (last is not null && last.Status != CallStatus.Ended) Send(new FromCallHost(Call: last with { Status = CallStatus.Ended }));
    }

    private async Task ReportAsync(PhoneCall call)
    {
        var status = call.Status switch
        {
            PhoneCallStatus.Incoming => CallStatus.Ringing,
            PhoneCallStatus.Dialing => CallStatus.Dialing,
            PhoneCallStatus.Talking => CallStatus.Talking,
            PhoneCallStatus.Held => CallStatus.Held,
            PhoneCallStatus.Ended or PhoneCallStatus.Lost => CallStatus.Ended,
            _ => (CallStatus?)null,
        };
        if (status is null) return;
        if (status == CallStatus.Ended) { End(call.CallId); return; }

        bool toPc;
        lock (_calls) toPc = status == CallStatus.Talking && _answeredHere.Contains(call.CallId);
        // Windows leaves the sound where the phone puts it, unless the app moves it.
        if (toPc && call.AudioDevice != PhoneCallAudioDevice.LocalDevice)
        {
            var moved = await call.ChangeAudioDeviceAsync(PhoneCallAudioDevice.LocalDevice);
            if (moved != PhoneCallOperationStatus.Succeeded) Send(new FromCallHost(Error: $"sound to PC: {moved}"));
        }
        if (toPc) lock (_calls) _answeredHere.Remove(call.CallId); // once; after that the user decides

        var info = await call.GetPhoneCallInfoAsync();
        var now = new CallInfo(call.CallId, status.Value, Clean(info?.DisplayName), Clean(info?.PhoneNumber),
            call.AudioDevice == PhoneCallAudioDevice.LocalDevice, call.IsMuted, info?.CallDirection == PhoneCallDirection.Outgoing);
        lock (_calls)
        {
            if (_sent.TryGetValue(call.CallId, out var before) && before == now) return;
            _sent[call.CallId] = now;
        }
        Send(new FromCallHost(Call: now));
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
