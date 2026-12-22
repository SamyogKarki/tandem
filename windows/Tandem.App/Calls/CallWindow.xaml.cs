using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Tandem.Core.Calls;

namespace Tandem.App.Calls;

/// <summary>
/// The small window in the corner while the phone rings or a call is on. Shown without taking the
/// keyboard away from what the user is doing, and hidden, not closed, between calls.
/// </summary>
public sealed partial class CallWindow : Window
{
    private const int WidthDip = 400;
    private readonly CallService _calls;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private CallInfo? _call;
    private DateTime? _talkingSince;
    private bool _positioned;

    public CallWindow(CallService calls)
    {
        InitializeComponent();
        _calls = calls;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragArea);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "tandem.ico"));
        AppWindow.IsShownInSwitchers = false;
        var presenter = OverlappedPresenter.CreateForDialog();
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.Closing += (_, e) => e.Cancel = true; // Alt+F4 isn't an answer; the buttons are
        _clock.Tick += (_, _) => Tick();
        _calls.CallChanged += OnCallChanged;
    }

    private void OnCallChanged(CallInfo call)
    {
        // A second call while talking: keep showing the first until it's over.
        if (_call is not null && _call.Id != call.Id && _call.Status is CallStatus.Talking && call.Status != CallStatus.Talking) return;
        if (call.Status == CallStatus.Ended && _call?.Id != call.Id) return;

        if (call.Status == CallStatus.Talking) _talkingSince ??= DateTime.UtcNow;
        _call = call;
        Render(call);
        if (call.Status == CallStatus.Ended)
        {
            _talkingSince = null;
            _ = HideSoonAsync(call.Id);
        }
        else
        {
            Show();
        }
    }

    private void Render(CallInfo call)
    {
        var phone = _calls.Phones.FirstOrDefault(p => p.Id == _calls.SelectedPhone)?.Name ?? "Your phone";
        CallerText.Text = call.Name ?? call.Number ?? "Unknown caller";
        Picture.DisplayName = call.Name ?? "";
        RingingButtons.Visibility = Ui.Show(call.Status == CallStatus.Ringing);
        TalkingButtons.Visibility = Ui.Show(call.Status is CallStatus.Talking or CallStatus.Dialing or CallStatus.Held);
        // Phones that send their own ringtone play it through the PC already.
        Ringer.Set(call.Status == CallStatus.Ringing && !call.SoundOnPc);

        MuteButton.IsChecked = call.Muted;
        MuteButton.Content = call.Muted ? "Muted" : "Mute";
        MuteButton.IsEnabled = call.SoundOnPc && call.Status == CallStatus.Talking;
        SoundButton.Content = call.SoundOnPc ? "To phone" : "To PC";
        SoundButton.IsEnabled = call.SoundOnPc || _calls.CanPlayHere;
        StatusText.Text = call.Status switch
        {
            CallStatus.Ringing when call.Name is not null && call.Number is not null => $"{call.Number} · {phone}",
            CallStatus.Ringing => $"Incoming call · {phone}",
            CallStatus.Dialing => $"Calling… · {phone}",
            CallStatus.Held => "On hold",
            CallStatus.Ended => "Call ended",
            _ => StatusText.Text,
        };
        Tick();
        CheckMicrophone();
        if (call.Status == CallStatus.Ended) _clock.Stop();
        else _clock.Start();
    }

    private void Tick()
    {
        if (_call is not { Status: CallStatus.Talking } call || _talkingSince is not { } since) return;
        var time = DateTime.UtcNow - since;
        StatusText.Text = $"{(time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss"))} · " +
                          (call.SoundOnPc ? "talking on this PC" : "talking on the phone");
        CheckMicrophone(); // the user may press the mute key, or unmute in Windows
    }

    private void CheckMicrophone()
    {
        var matters = _call is { } c && (c.Status == CallStatus.Ringing || c is { Status: CallStatus.Talking, SoundOnPc: true });
        var status = matters ? Microphone.Check() : Microphone.Status.Ok;
        var show = status != Microphone.Status.Ok;
        if (show == MicBar.IsOpen) return;
        MicBar.Message = status == Microphone.Status.Missing
            ? "This PC has no microphone. The caller can't hear you."
            : "Your microphone is muted in Windows. The caller can't hear you.";
        UnmuteMicButton.Visibility = Ui.Show(status == Microphone.Status.Muted);
        MicBar.Visibility = Ui.Show(show);
        MicBar.IsOpen = show;
        if (_positioned) Place();
    }

    private void Show()
    {
        if (AppWindow.IsVisible) return;
        Place();
        AppWindow.Show(activateWindow: false);
    }

    /// <summary>Bottom right, above the clock, where call pop-ups usually are.</summary>
    private void Place()
    {
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        var width = (int)(WidthDip * scale);
        var height = (int)((MicBar.IsOpen ? 270 : 168) * scale);
        var area = DisplayArea.Primary.WorkArea;
        var margin = (int)(16 * scale);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            area.X + area.Width - width - margin, area.Y + area.Height - height - margin, width, height));
        _positioned = true;
    }

    private async Task HideSoonAsync(string callId)
    {
        Ringer.Set(false);
        await Task.Delay(1800);
        if (_call?.Id != callId || _call.Status != CallStatus.Ended) return;
        _call = null;
        AppWindow.Hide();
    }

    private async void Answer_Click(object sender, RoutedEventArgs e)
    {
        if (_call is null) return;
        Ringer.Set(false);
        await _calls.AnswerAsync(_call);
    }

    private async void Decline_Click(object sender, RoutedEventArgs e)
    {
        if (_call is null) return;
        Ringer.Set(false);
        await _calls.DeclineAsync(_call);
    }

    private async void HangUp_Click(object sender, RoutedEventArgs e) { if (_call is not null) await _calls.HangUpAsync(_call); }

    private async void Mute_Click(object sender, RoutedEventArgs e) { if (_call is not null) await _calls.SetMutedAsync(_call, !_call.Muted); }

    private async void Sound_Click(object sender, RoutedEventArgs e) { if (_call is not null) await _calls.SetSoundAsync(_call, !_call.SoundOnPc); }

    private void UnmuteMic_Click(object sender, RoutedEventArgs e)
    {
        try { Microphone.Unmute(); }
        catch (Exception ex) { CrashLog.Info("calls: couldn't unmute the microphone: " + ex.Message); }
        CheckMicrophone();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
