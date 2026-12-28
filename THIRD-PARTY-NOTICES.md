# Third-party software in Tandem

Tandem itself is under the MIT licence (see [LICENSE](LICENSE)). It includes or uses:

| Software | Licence | Source |
|---|---|---|
| scrcpy | Apache 2.0 | https://github.com/Genymobile/scrcpy |
| Android Debug Bridge (adb) | Apache 2.0 | https://android.googlesource.com/platform/packages/modules/adb |
| FFmpeg libraries (with scrcpy) | LGPL 2.1 or later | https://ffmpeg.org |
| SDL (with scrcpy) | zlib | https://github.com/libsdl-org/SDL |
| libusb (with scrcpy) | LGPL 2.1 or later | https://github.com/libusb/libusb |
| AdvancedSharpAdbClient | Apache 2.0 | https://github.com/SharpAdb/AdvancedSharpAdbClient |
| QRCoder | MIT | https://github.com/codebude/QRCoder |
| .NET Community Toolkit | MIT | https://github.com/CommunityToolkit/dotnet |
| Velopack (only in the version from GitHub) | MIT | https://github.com/velopack/velopack |
| .NET | MIT | https://github.com/dotnet/runtime |
| Windows App SDK | Microsoft software licence | https://github.com/microsoft/WindowsAppSDK |

The FFmpeg and libusb libraries are separate files in `tools\scrcpy`, unchanged from scrcpy's official release.
Android is a trademark of Google LLC. Tandem isn't made or endorsed by Google, Microsoft or any phone maker.
