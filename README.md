# WKC Communicator
[简体中文](./README_CN.md)

<p align="center">
    <img src="./Resources/Images/banner.png" width="600">
</p>

WKC Communicator is an Android application written in .NET MAUI that acts as the controller side of the [WKC protocol](https://github.com/l-thoms/wkc-develop-guide) over BLE. This application is a reference implementation of the WKC protocol controller and isn't designed for any specific hardware. As long as the device supports the WKC protocol, it can communicate normally.

## Features

- **Discovery and connection**: scan for advertising WKC-compatible devices, keep saved devices, and tell apart the saved, the chat-only and the nearby ones.
- **Card style device list**: a configurable card view, with the card title, the card information shown on it and the image style.
- **Key control**: the direction keys, OK, menu and back, used to operate the mask interface.
- **Device tables**: read the shortcut and settings tables of the device and write the values the device accepts, with the outcome of every write.
- **Chat**: chat with the wearer of a WKC-compatible mask. Whether chat is available is decided by the device.
- **Pairing and verification**: the protocol handshake after connecting, a passkey prompt when the device asks for one, and re-verification of a saved device.
- **Device actions**: disconnect, request elevated access and delete a saved device (with confirmation).
- **Kig mask firmware debugging**: Check if the mask firmware using the WKC protocol meets the protocol requirements.

## Getting started

1. Open the application and grant the Bluetooth/location permissions; scanning starts by itself.
2. Pick the target device from the nearby devices and choose to connect to it.
3. Enter the passkey if the device asks for one; the protocol verification runs afterwards.
4. Use the device page for the keys, the chat page to talk to the wearer, and the settings page for the device  tables.
5. The toolbar button opens the preferences, where the device view (classic or card, card information, image  style) can be changed.

## Troubleshooting

**No device is found.** Make sure the mask is advertising and connectable, Bluetooth is on, and (on the Android versions that require it) location permission is granted and the location switch is enabled.

**The device panel warns about the protocol version.** The device advertises a version the controller does not know, or requires a newer one than it runs. Connecting is still attempted, but it may be rejected or unstable; updating the firmware or the application resolves it.

**Chat is unavailable.** Whether chat is available is decided by the device; the device page shows its state.

## Building from source

Prerequisites:

- The .NET SDK and `maui-android` workload the project targets (see `TargetFrameworks` in `WkcCommunicator.csproj`): `dotnet workload install maui-android`
- A JDK and the Android SDK, matching what the project and the CI use (see `.github/workflows/release.yml`)

Build and publish:

```bash
# debug build
dotnet build WkcCommunicator.csproj -f <target-framework> -c Debug

# release build; the signed APK is written to bin/Release/<target-framework>/publish/
dotnet publish WkcCommunicator.csproj -f <target-framework> -c Release
```

`<target-framework>` is the Android target framework declared in the project file (for example `net10.0-android`).

### Signing

Release APKs must always be signed with the same key, otherwise an update cannot be installed over the previous
copy. The project reads the signing information from these environment variables and falls back to the debug key
when they are absent:

| Variable | Meaning |
| --- | --- |
| `KEYSTORE_PATH` | path of the keystore file |
| `KEYSTORE_ALIAS` | key alias |
| `KEYSTORE_KEYPASS` | key password |
| `KEYSTORE_STOREPASS` | keystore password |

The release workflow restores the keystore from the repository secrets, publishes, verifies with `apksigner` that the APK carries that certificate, and creates the release.

### Icons

Icons are not rendered at run time. `tools/IconPack` scans the sources during the build for icon references (the `utils:IconImage` attached property, the `{utils:Icon ...}` markup extension and `IconsHelper.GetIcon(...)`) and renders them from the bundled icon font. An icon that is used must be referenced through one of these forms, and a name that does not exist in the font fails the build.

## License and third-party components

The project is licensed under **GNU GPL v3.0**; see `LICENSE`. Third-party components keep their original
licenses:

| Component | License |
| --- | --- |
| [Plugin.BLE](https://github.com/dotnet-bluetooth-le/dotnet-bluetooth-le) | Apache License 2.0 |
| [Material Symbols](https://github.com/google/material-design-icons) | Apache License 2.0 |
| [CommunityToolkit.Maui](https://github.com/CommunityToolkit/Maui), [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | MIT |
| [SkiaSharp](https://github.com/mono/SkiaSharp) (build-time icon tool only) | MIT |
| [PeachImage](https://github.com/jhaygood86/PeachImage) | MIT |

## Acknowledgements

Thanks to all the pioneers in Kigurumi mask technology evolutions. Whether it’s improvements in vision, fans, or locks, your upgrades and innovations have continuously fueled this project and the ongoing updates to the protocol. For all smart Kigurumi mask developers, using this protocol as a template is welcomed. We aims to explore how to make Kigurumi masks even smarter, and to collaboratively advance the evolution of Kigurumi technology.