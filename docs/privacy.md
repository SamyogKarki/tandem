# Tandem privacy policy

*Last changed: 28 December 2026*

Tandem connects your Android phone to your Windows PC. **What it handles stays on your two devices.** There is no account, no server, no advertising and no usage tracking. The developer receives nothing.

## What Tandem works with

| What | What for | Where it goes |
|---|---|---|
| Phone notifications (text, sender, picture) | To show them on the PC and let you reply | From phone to PC. Sender pictures and app icons are kept in Tandem's folder on the PC |
| Clipboard text | To copy on one device and paste on the other | Between phone and PC. Never stored. Text that password managers mark as private is not sent |
| Files you open or move | To browse and copy them | Between phone and PC |
| Phone screen and sound | Mirroring | From phone to PC, live. Never recorded |
| Calls: name, number, sound, microphone | To answer calls on the PC | Between phone and PC over Bluetooth. Never stored or recorded |
| Phone name, model, serial number, battery | To recognise your phone | Kept in Tandem's settings on the PC (not the battery) |

Phone and PC talk directly over your own Wi-Fi (encrypted with Android's Wireless debugging), a USB cable, or Bluetooth. Only phones you have paired can connect.

**Log files** on the PC record events such as "connected" or "call ended", to find faults. They contain no message text, names of callers, phone numbers, clipboard text or file names. They stay on the PC unless you send them to someone.

## The internet

The version from the Microsoft Store doesn't use the internet; the Store updates it. The version from GitHub asks github.com for new versions a few times a day, and GitHub sees your IP address then ([GitHub's privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement)).

## Your choices

- Notifications, clipboard and calls can each be switched off in Tandem.
- **On the PC:** uninstall Tandem in Settings → Apps. For the version from GitHub, also delete the folder `%LOCALAPPDATA%\Tandem`. Google's connection tool (adb) keeps its key in `%USERPROFILE%\.android`; delete `adbkey` and `adbkey.pub` there too, unless you use other Android developer tools on this PC.
- **On the phone:** uninstall the "Tandem" app, and remove the PC under Developer options → Wireless debugging.

## Questions

Write to tandemphone@outlook.com or open an issue at https://github.com/SamyogKarki/tandem/issues.
