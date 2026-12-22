using Windows.Devices.Bluetooth;
using Windows.Media.Audio;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Calls;
using Windows.Devices.Enumeration;

// tandem-callcheck list                     what Windows offers, changes nothing
// tandem-callcheck connect <part of name>   register for that phone's calls and connect (undo with "off")
// tandem-callcheck watch <seconds>          report calls and move their audio to this PC
// tandem-callcheck off <part of name>       undo "connect"
// tandem-callcheck hold <name> <seconds>    stay registered, keep trying to connect, report what changes
// tandem-callcheck auto <name> <minutes>    wait until the phone is free, take its calls, report each call
// tandem-callcheck probe <part of name>     can this PC reach the phone over Bluetooth at all?
// The sandboxed variant can't be started with arguments, so it reads them from LocalState\command.txt.
// Output also goes to LocalState\<app id>.log.
var state = Windows.Storage.ApplicationData.Current.LocalFolder.Path;
var appId = Try(() => AppInfo.Current.Id);
if (args.Length == 0 && File.Exists(Path.Combine(state, "command.txt")))
    args = File.ReadAllText(Path.Combine(state, "command.txt")).Trim().Split(' ');
// Windows starts the app by itself when a call comes in (that's what phoneCallActivation asks for).
using var single = new Mutex(true, "TandemCallCheck", out var first);
if (!first)
{
    File.AppendAllText(Path.Combine(state, "activated.log"), $"{DateTime.Now:HH:mm:ss} started by Windows\n");
    return;
}
Console.SetOut(new Tee(Console.Out, new StreamWriter(Path.Combine(state, appId + ".log")) { AutoFlush = true }));
var command = args.Length > 0 ? args[0] : "list";
var name = args.Length > 1 ? args[1] : "";

Console.WriteLine($"app: {appId}   identity: {Try(() => Package.Current.Id.FamilyName)}   Windows {Environment.OSVersion.Version}");

if (command == "watch")
{
    await WatchAsync(int.TryParse(name, out var s) ? s : 60);
    return;
}

if (command == "auto")
{
    await AutoAsync(name, args.Length > 2 && int.TryParse(args[^1], out var m) ? m : 30);
    return;
}
if (command == "hold")
{
    await HoldAsync(name, args.Length > 2 && int.TryParse(args[^1], out var h) ? h : 40);
    return;
}
if (command == "probe")
{
    await ProbeAsync(name);
    return;
}

var found = await DeviceInformation.FindAllAsync(PhoneLineTransportDevice.GetDeviceSelector(PhoneLineTransport.Bluetooth));
Console.WriteLine($"phones Windows can take calls from: {found.Count}");
foreach (var info in found)
{
    var device = PhoneLineTransportDevice.FromId(info.Id);
    Console.WriteLine($"- {info.Name}: transport={device.Transport}, registered={Try(() => device.IsRegistered().ToString())}, " +
                      $"inband ringing={Try(() => device.InBandRingingEnabled.ToString())}, audio={Try(() => device.AudioRoutingStatus.ToString())}");
    if (command == "list" || name.Length == 0 || !info.Name.Contains(name, StringComparison.OrdinalIgnoreCase)) continue;

    if (command == "off")
    {
        await device.RequestAccessAsync(); // or UnregisterApp throws "access denied"
        Console.WriteLine($"  UnregisterApp: {Try(() => { device.UnregisterApp(); return "ok"; })}, registered={device.IsRegistered()}");
        continue;
    }
    Console.WriteLine($"  RequestAccessAsync: {await TryAsync(async () => (await device.RequestAccessAsync()).ToString())}");
    Console.WriteLine($"  RegisterApp: {Try(() => { device.RegisterApp(); return "returned"; })}, registered={Try(() => device.IsRegistered().ToString())}");
    var user = (await Windows.System.User.FindAllAsync()).FirstOrDefault();
    if (user is not null)
        Console.WriteLine($"  RegisterAppForUser: {Try(() => { device.RegisterAppForUser(user); return "returned"; })}, registered={Try(() => device.IsRegistered().ToString())}");
    Console.WriteLine($"  ConnectAsync: {await TryAsync(async () => (await device.ConnectAsync()).ToString())}");
}

static async Task AutoAsync(string name, int minutes)
{
    var until = DateTime.UtcNow.AddMinutes(minutes);
    var last = "";
    void Say(string text) { if (text != last) Console.WriteLine($"{DateTime.Now:HH:mm:ss} {last = text}"); }
    for (; DateTime.UtcNow < until; await Task.Delay(3000))
    {
        var info = (await DeviceInformation.FindAllAsync(PhoneLineTransportDevice.GetDeviceSelector(PhoneLineTransport.Bluetooth)))
            .FirstOrDefault(i => i.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        if (info is null) { Say("not paired"); continue; }
        var device = PhoneLineTransportDevice.FromId(info.Id);
        var access = await device.RequestAccessAsync();
        if (access != DeviceAccessStatus.Allowed) { Say($"paired, but access is {access} (another app has its calls)"); continue; }
        if (!device.IsRegistered()) device.RegisterApp();
        if (!device.IsRegistered()) { Say("access allowed, but not registered"); continue; }
        if (!await device.ConnectAsync()) { Say("registered, connect False"); continue; }
        Say($"CONNECTED for calls, audio {device.AudioRoutingStatus}");
        device.AudioRoutingStatusChanged += (d, _) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} audio routing {d.AudioRoutingStatus}");
        // Unpairing clears the registration without telling us, so keep checking that it's still ours.
        await WatchAsync((int)(until - DateTime.UtcNow).TotalSeconds, async () =>
            (await DeviceInformation.FindAllAsync(PhoneLineTransportDevice.GetDeviceSelector(PhoneLineTransport.Bluetooth)))
                .Any(i => i.Id == info.Id) && PhoneLineTransportDevice.FromId(info.Id).IsRegistered());
        Say("the phone's calls are no longer ours; starting over");
    }
    Say("time is up");
}

static async Task HoldAsync(string name, int seconds)
{
    var info = (await DeviceInformation.FindAllAsync(PhoneLineTransportDevice.GetDeviceSelector(PhoneLineTransport.Bluetooth)))
        .FirstOrDefault(i => i.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
    var radio = (await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)))
        .FirstOrDefault(i => i.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
    if (info is null || radio is null) { Console.WriteLine("not paired"); return; }
    using var bluetooth = await BluetoothDevice.FromIdAsync(radio.Id);
    var device = PhoneLineTransportDevice.FromId(info.Id);
    void Say(string text) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {text}");
    bluetooth.ConnectionStatusChanged += (b, _) => Say($"bluetooth {b.ConnectionStatus}");
    device.AudioRoutingStatusChanged += (d, _) => Say($"audio routing {d.AudioRoutingStatus}");
    Say($"access {await device.RequestAccessAsync()}");
    if (!device.IsRegistered()) device.RegisterApp();
    Say($"registered {device.IsRegistered()}");

    var store = await PhoneCallManager.RequestStoreAsync();
    var watcher = store.RequestLineWatcher();
    async void Report(string what, Guid id)
    {
        var line = await PhoneLine.FromIdAsync(id);
        if (line is not null) Say($"line {what}: network={line.NetworkState}, name='{line.NetworkName}', can dial={line.CanDial}");
    }
    watcher.LineAdded += (_, e) => Report("added", e.LineId);
    watcher.LineUpdated += (_, e) => Report("updated", e.LineId);
    watcher.Start();

    // A phone's audio link keeps Bluetooth up while we try.
    AudioPlaybackConnection? audio = null;
    foreach (var a in await DeviceInformation.FindAllAsync(AudioPlaybackConnection.GetDeviceSelector()))
        if (a.Name.Contains(name, StringComparison.OrdinalIgnoreCase)) audio = AudioPlaybackConnection.TryCreateFromId(a.Id);
    if (audio is not null)
    {
        await audio.StartAsync();
        Say($"audio link {(await audio.OpenAsync()).Status}");
    }

    var last = "";
    for (var until = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < until; await Task.Delay(3000))
    {
        if (bluetooth.ConnectionStatus != BluetoothConnectionStatus.Connected)
            await bluetooth.GetRfcommServicesAsync(BluetoothCacheMode.Uncached); // brings the link up
        var result = await TryAsync(async () => (await device.ConnectAsync()).ToString());
        if (result != last) Say($"connect {last = result}");
        if (result == "True") break;
    }
    audio?.Dispose();
    Say("done");
    watcher.Stop();
}

static async Task ProbeAsync(string name)
{
    foreach (var info in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)))
    {
        if (!info.Name.Contains(name, StringComparison.OrdinalIgnoreCase)) continue;
        using var device = await BluetoothDevice.FromIdAsync(info.Id);
        Console.WriteLine($"- {info.Name}: {device.ConnectionStatus}, class={device.ClassOfDevice.MajorClass}");
        // Uncached: really asks the phone, so it needs a working radio link but no call permission.
        var started = DateTime.UtcNow;
        var services = await device.GetRfcommServicesAsync(BluetoothCacheMode.Uncached);
        Console.WriteLine($"  asked the phone for its services: {services.Error} in {(DateTime.UtcNow - started).TotalSeconds:0.0} s, " +
                          $"{services.Services.Count} answered, now {device.ConnectionStatus}");
        foreach (var service in services.Services)
            Console.WriteLine($"    {Name(service.ServiceId.Uuid)}");
    }

    // The other thing a PC can be for a phone: a speaker. Same link, no call permission.
    foreach (var info in await DeviceInformation.FindAllAsync(AudioPlaybackConnection.GetDeviceSelector()))
    {
        if (!info.Name.Contains(name, StringComparison.OrdinalIgnoreCase)) continue;
        using var audio = AudioPlaybackConnection.TryCreateFromId(info.Id);
        if (audio is null) { Console.WriteLine("  as a speaker: not offered"); continue; }
        await audio.StartAsync();
        var opened = await audio.OpenAsync();
        Console.WriteLine($"  as a speaker: {opened.Status} {(opened.ExtendedError is { } e ? $"0x{e.HResult:X8}" : "")} state={audio.State}");
    }

    static string Name(Guid id) => id.ToString()[4..8] switch
    {
        "111f" => "111f hands-free (calls)", "1112" => "1112 headset", "112f" => "112f phone book",
        "1132" => "1132 messages", "1105" => "1105 file push", "1115" or "1116" => "network", var other => other,
    };
}

static async Task WatchAsync(int seconds, Func<Task<bool>>? stillOurs = null)
{
    var store = await PhoneCallManager.RequestStoreAsync();
    var lines = new List<PhoneLine>();
    var watcher = store.RequestLineWatcher();
    var ready = new TaskCompletionSource();
    watcher.LineAdded += async (_, e) =>
    {
        var line = await PhoneLine.FromIdAsync(e.LineId);
        lock (lines) lines.Add(line);
        Console.WriteLine($"line: {line.DisplayName}, transport={line.Transport}, can dial={line.CanDial}");
    };
    watcher.EnumerationCompleted += (_, _) => ready.TrySetResult();
    watcher.Start();
    await Task.WhenAny(ready.Task, Task.Delay(3000));
    Console.WriteLine($"watching for {seconds} s; call the phone now");

    var seen = new Dictionary<string, string>();
    var ticks = 0;
    for (var until = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < until; await Task.Delay(500))
    {
        if (stillOurs is not null && ++ticks % 8 == 0 && !await stillOurs()) break;
        PhoneLine[] now;
        lock (lines) now = [.. lines];
        foreach (var line in now)
        {
            var result = await line.GetAllActivePhoneCallsAsync();
            foreach (var call in result.AllActivePhoneCalls ?? [])
            {
                // Never print the caller: this output gets shared.
                var state = $"{call.Status}, audio on {call.AudioDevice}";
                if (seen.GetValueOrDefault(call.CallId) == state) continue;
                seen[call.CallId] = state;
                Console.WriteLine($"{DateTime.Now:HH:mm:ss} call: {state}");
                if (call.Status == PhoneCallStatus.Talking && call.AudioDevice != PhoneCallAudioDevice.LocalDevice)
                    Console.WriteLine($"  move audio to this PC: {await call.ChangeAudioDeviceAsync(PhoneCallAudioDevice.LocalDevice)}");
            }
        }
    }
    watcher.Stop();
}

static string Try(Func<string> f)
{
    try { return f(); } catch (Exception e) { return $"{e.GetType().Name} 0x{e.HResult:X8}"; }
}

static async Task<string> TryAsync(Func<Task<string>> f)
{
    try { return await f(); } catch (Exception e) { return $"{e.GetType().Name} 0x{e.HResult:X8} {e.Message.Trim()}"; }
}

sealed class Tee(TextWriter a, TextWriter b) : TextWriter
{
    public override System.Text.Encoding Encoding => a.Encoding;
    public override void Write(char value) { a.Write(value); b.Write(value); }
    public override void WriteLine(string? value) { a.WriteLine(value); b.WriteLine(value); }
}
