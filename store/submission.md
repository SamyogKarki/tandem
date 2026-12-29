# Microsoft Store submission

What to paste where in Partner Center. `<VIDEO>` is the unlisted video for the testers; its link isn't kept in this public repository. The package comes from `tools\make-store-package.ps1`.

The name in the Store is **Tandem Phone** ("Tandem" was taken; reserved on 28 December 2026, submit within three months). The app calls itself Tandem.

The Store refuses versions that start with 0, and the package's PublisherDisplayName has to be the one on the Product identity page (`store\identity.json`).

## Properties

- **Category:** Utilities & tools
- **Privacy policy URL:** https://github.com/SamyogKarki/tandem/blob/main/docs/privacy.md
- **Website:** https://github.com/SamyogKarki/tandem. **Support contact:** tandemphone@outlook.com
- **Price:** free. **Markets:** all.
- **Personal information:** yes (notifications, calls and files of the user's own phone), with the privacy policy URL.
- **Product declarations:** untick "Windows can include this product's data in automatic backups to OneDrive": the app's data holds the keys to the phone, and Tandem promises no cloud.
- **Store logo (1:1, 300 x 300):** `store\store-icon-300.png`

## Store listing (English)

**Description**

> Tandem needs an Android phone or tablet with Android 11 or newer, on the same Wi-Fi as your PC. A guide shows how to connect it, step by step for your phone's brand. For notifications, Tandem installs its own small companion app on the phone, after asking you.
>
> Use your Android phone from your PC:
>
> • Answer calls on the PC and talk through its microphone and speakers.
> • See your phone's notifications, and reply right from them.
> • Show the phone's screen on the PC and control it with mouse and keyboard.
> • Browse the phone's files, and drag them in and out.
> • Copy on one device, paste on the other.
> • Switch between several phones and tablets.
>
> Private by design: phone and PC talk directly to each other. No account, no cloud, no ads, no tracking. Tandem is free and open source.
>
> Calls need Windows 11 and a phone paired with the PC over Bluetooth.
> Android is a trademark of Google LLC. Tandem isn't affiliated with Google, Microsoft or any phone maker.

**Short description:** Calls, notifications, files, clipboard and screen of your Android phone, on your PC.

**Search terms:** android phone, phone mirroring, phone calls on pc, notifications, file transfer, clipboard sync, screen control

**Screenshots:** `store\screenshots\1-phone.png` to `6-two-devices.png` (1860 x 1080), in that order, with the captions in `captions.txt`.

## Submission options: restricted capabilities

**runFullTrust**

> Tandem is a desktop app (WinUI 3, .NET). It runs Google's adb and the open-source scrcpy as separate programs to reach the user's own phone over Android's Wireless debugging, shows an icon in the notification area, and moves files between the phone and folders the user picks. None of this is possible in the app container.

**phoneLineTransportManagement**

The first request (28 December 2026) was denied under 10.6.3 "based on the information provided". Asking again needs new or expanded information and a support contact or developer website, hence `docs/calls-permission.md`. Keep this under 500 characters.

> Core feature: answer your own phone's calls on the PC. Windows has one API for that, PhoneLineTransportDevice, and it needs this capability; without it, calls can't work at all. Off until the user turns it on, only for a phone they paired. Nothing is recorded or stored. Same use as Phone Link and Sefirah (9PJV6D1JPG0H). Real call at 1:24: <VIDEO> Full details: https://github.com/SamyogKarki/tandem/blob/main/docs/calls-permission.md Support: tandemphone@outlook.com

## Notes for certification

> Tandem works with the user's own Android phone, so testing needs one with Android 11 or newer on the same Wi-Fi as the PC. No account or login is needed.
>
> A video of the main features, filmed on real devices: <VIDEO>
>
> NEW IN THIS SUBMISSION, about phoneLineTransportManagement (10.6.3): a full explanation of why Tandem needs it, how it is used, why no other API can do it, what protects the user, and how to test it: https://github.com/SamyogKarki/tandem/blob/main/docs/calls-permission.md A real call starts at 1:24 in the video. The package is unchanged.
>
> 1. Start Tandem, pick the phone's brand and follow the 3 steps (Developer options, Wireless debugging, scan the QR code). About 2 minutes.
> 2. Mirroring, files and clipboard then work from the Phone page.
> 3. Notifications: "Set up" next to Phone notifications installs our own companion app (source: android/ in our repository) on the phone, after a dialog that explains it. "Send a test notification" shows the result.
> 4. Calls (Windows 11): pair the phone in Windows' Bluetooth settings, turn on "Phone calls" at the bottom of the Phone page, and call the phone. If the phone is linked in Phone Link, remove it there first: Windows gives a phone's calls to one app at a time. Build 26300.10248 to 26300.10252 has a Windows bug that stops all Bluetooth calls (fixed by KB5143899).
>
> Without a phone, the app shows its setup guide.
> Uninstalling removes the app and its settings. Only adb's own key file stays in the user's .android folder, as with every adb installation. The companion app is uninstalled on the phone like any other app.
> Source code: https://github.com/SamyogKarki/tandem
> Support: tandemphone@outlook.com

## Before each submission

- `store\identity.json` has the values from Partner Center → Product identity.
- The version is higher than the last one in the Store.
- The manifest has one `<Application>` and no `AppListEntry="none"`: Partner Center refuses "headless" entries (1.0.1 was refused for that).
- Install the package with `-Register` and try it: connect, a pretend call, a reply, start with Windows.
