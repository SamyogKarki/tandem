# Why Tandem needs the phone calls permission

Tandem (in the Microsoft Store: **Tandem Phone**, Store ID 9NJQX5LT2G9P) lets people use their own Android phone from their Windows PC. Answering the phone's calls on the PC is one of its main features. For that, its Store package declares the restricted capability `phoneLineTransportManagement`. This page explains what it's for.

## What people use it for

- Taking a call while the phone is charging in another room or in a bag.
- Talking through the PC's microphone and speakers while typing or looking something up.
- Muting, hanging up or declining without reaching for the phone. This also helps people who find a phone hard to hold or to operate.

## How the capability is used

Only for the class it exists for, [`PhoneLineTransportDevice`](https://learn.microsoft.com/uwp/api/windows.applicationmodel.calls.phonelinetransportdevice) in `Windows.ApplicationModel.Calls`:

| When | What Tandem calls |
|---|---|
| The user turns on "Phone calls" | `RequestAccessAsync`, `RegisterApp`, `ConnectAsync`, for the one phone they chose |
| A call comes in | `PhoneCall`: answer, decline, mute, hang up, and move the sound between phone and PC |
| The user turns "Phone calls" off, or quits Tandem | `UnregisterApp`: the phone's calls no longer come to the PC |

The code is public: [`CallHost.cs`](../windows/Tandem.App/Calls/CallHost.cs).

## Why nothing else will do

- **`phoneCall` alone** gives access to phone lines Windows already has. A phone paired over Bluetooth only becomes such a line through `PhoneLineTransportDevice`.
- **The general Bluetooth API** doesn't give an app the sound of a call.
- **Sending the sound over Wi-Fi from the phone** isn't possible: Android lets only pre-installed apps [capture a call's sound](https://developer.android.com/media/platform/sharing-audio-input).

Without the capability there are no calls in Tandem at all.

## What protects the user

- **Off until the user turns it on.** Nothing is registered before that.
- **Only their own phone,** which they paired with the PC themselves in Windows' Bluetooth settings.
- **It doesn't take calls away from another app.** If Phone Link has the phone's calls, Tandem says so and leaves them there.
- **Nothing is recorded or stored:** no sound, no names, no numbers, no call history. The number is shown while the call lasts. Windows itself carries the sound. See the [privacy policy](privacy.md).
- **No account, no server, no ads, no payments.** Tandem is free and open source (MIT).

Microsoft's Phone Link uses the same capability for the same purpose, and so does another independent app in the Store, Sefirah (9PJV6D1JPG0H).

## How to test it

1. Use Windows 11 and a phone with a SIM card. Pair them in Windows: Settings → Bluetooth & devices.
2. If the phone is linked in Phone Link, remove it there first. Windows gives a phone's calls to one app at a time.
3. In Tandem, connect the phone (the guide shows how), then turn on **Phone calls** at the bottom of the Phone page. It says when calls ring on the PC.
4. Call the phone, and answer in the window that appears on the PC.

Windows 11 builds 26300.10248 to 26300.10252 have a bug that stops all Bluetooth calls, in Phone Link too. KB5143899 fixes it.

## Contact

Developer: Samyog Karki. Questions and support: tandemphone@outlook.com or https://github.com/SamyogKarki/tandem/issues
