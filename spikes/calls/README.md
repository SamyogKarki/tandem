# Can Tandem take a phone's calls on the PC?

A throwaway test for phase 3, separate from Tandem. It uses only Microsoft's documented calling API
(`PhoneLineTransportDevice`, `PhoneCall.ChangeAudioDevice`) from an app with package identity.

```powershell
dotnet build
Add-AppxPackage -Register bin\Debug\net10.0-windows10.0.26100.0\win-x64\AppxManifest.xml   # needs Developer Mode
tandem-callcheck list             # changes nothing
tandem-callcheck connect Samsung  # register for the phone's calls; prints whether Windows accepted it
tandem-callcheck watch 60         # call the phone, answer it: is the audio on the PC?
tandem-callcheck off Samsung      # undo
Get-AppxPackage SamyogKarki.TandemCallCheck | Remove-AppxPackage
```

It passes only if `registered=True` after `connect`, and a real call is heard and spoken through the PC.

## Results (Windows 11 build 26300, MediaTek adapter, Samsung Galaxy A04e)

| Manifest | RequestAccessAsync | RegisterApp → IsRegistered | ConnectAsync |
|---|---|---|---|
| `phoneLineTransportManagement` only | Allowed | **False**, no error | False |
| plus `uap13:Extension Category="windows.phoneCallActivation"` | Allowed | **True** | False while the phone isn't connected over Bluetooth |

The extension is documented for `PhoneCallActivatedEventArgs`, not for `RegisterApp`, but without it
registration fails silently (same as Microsoft Q&A 6041632). Works for a full-trust app and a sandboxed
one. `RegisterAppForUser` is denied either way and isn't needed.

- Removing the phone and pairing it again clears the registration. Until an app registers again, nothing on
  the PC accepts calls, and the phone says "Couldn't connect".
- With the registration in place, the link up and `phoneCallSystem` declared as well, `ConnectAsync` still
  returned False (the phone didn't accept). Same PC to phone: service discovery and playing the phone's
  audio on the PC (`AudioPlaybackConnection`) both work.
- `UnregisterApp` needs `RequestAccessAsync` first in the same process, or it throws 0x80070005.
- Other apps that do this (Sefirah, TwinDesk; both GPL, so read for facts only, nothing copied) use the same
  order of calls, no unlock key on Windows 11, and report that call audio can't come to the PC while a
  Bluetooth headset is connected to it.
- The phone's own log (`adb logcat`, `dumpsys bluetooth_manager`) shows it is not the phone refusing. When the
  phone connects, its RFCOMM link to the PC's hands-free channel opens and is closed again 8 ms later
  ("failed to setup SLC"). When the PC calls `ConnectAsync`, no attempt reaches the phone. Windows refuses
  locally, both ways, although `IsRegistered` is True, also after a clean unregister + register.
- `round.sh` runs a whole round without touching the phone: when the PC opens the audio link, the phone
  tries calls by itself about 6 s later. Needs the phone on Wireless debugging.
- Ruled out, same result each time (registered=True, ConnectAsync False, the phone's link closed at once):
  PC Bluetooth off/on after registering; Phone Link not running and never set up; clean unregister, reinstall
  and register; declaring the extension once or twice; `phoneCallSystem`; `win32App`/`mediumIL`; started by
  Explorer instead of a terminal; audio link open or not. Phone-call and microphone permissions are on.
- TwinDesk reports it working (Oct 2026) with the same extension. Known differences: their package is signed
  with a certificate the PC trusts, ours is an unsigned Developer Mode registration; and another PC/adapter.
- **Cause found: a Windows bug.** Phone Link fails on this PC in the same way (the phone's log shows the same
  hang-up). KB5135566 (8 Dec 2026, build x.10248) broke the Bluetooth hands-free profile on Windows 11
  24H2 to 26H2. Fixed by KB5143899 (11 Dec 2026, build 26300.10253 and later). This PC is on 26300.10251.
  https://learn.microsoft.com/en-us/windows/release-health/status-windows-11-26h2
- **With KB5143899 (26300.10253): ConnectAsync = True.** Phone Link works, and once the phone was removed from
  Phone Link this app took over within seconds, no re-pairing needed: line "Galaxy A04e", can dial, audio can
  go to the PC; the phone's log shows the hands-free connection fully up. While Phone Link has the phone,
  RequestAccessAsync is DeniedBySystem.
- Unpairing clears the registration without any event. An app has to notice and register again (`auto` does).
- **A real call worked** (22 Dec 2026, answered on the phone): the caller was heard through the laptop's
  speakers. The app saw it ring 16 s before it was answered, `ChangeAudioDeviceAsync(LocalDevice)` moved the
  sound within the same second, and the end was reported. Answering on the phone puts the sound on the phone,
  so an app has to move it. Windows also starts the app by itself for a call (`phoneCallActivation`).
- Still to check: the PC's microphone, and answering from the PC (`PhoneCall.AcceptIncomingAsync`).
- To ship it, Tandem needs package identity. Outside Developer Mode that means a package signed with a
  certificate Windows trusts, or the Microsoft Store.
- For Tandem: check the Windows build before offering calls, and point people on x.10248 to x.10252 to the update.
