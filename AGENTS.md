## What this project is

**WKC (Walking Kiger Camera)** is an open standard for the link between a controller (a phone) and smart Kigurumi gear (the device). This repository is the **reference controller implementation**: .NET MAUI, currently built for Android only.

Android is the supported platform. Platform-specific code lives in `Platforms/`; contributions that
add other platforms are welcome as long as the Android build and the protocol behaviour stay intact.

## Basic rules

1. **Keep older protocol versions working.** Devices in the field speak v0.2 and v0.3. Gate new  behaviour on `ConnectedDevice.ProtocolVersion` and keep the legacy path alive  (`AdapterManager.IsDeviceLegacy`, `LegacySettingsBorder`, time sync). A new protocol revision may  never require a device update.
2. **Do not guess how the device behaves.** When device-side detail is needed, ask the user for  evidence first: a UVC capture of the device screen, serial logs, firmware source. Never invent a  device behaviour (timing, packet layout, notification order) from the app side alone.
3. **One device address is one `WkcDeviceInfo`.** `AdapterManager.GetOrCreateDevice` /  `ResolveDevice` own creation; deleting a device calls `ForgetDevice`, so the next advertisement  produces a new instance. Compare devices by reference; do not re-implement duplicate checks.
4. **Views only on the UI thread.** BLE callbacks arrive on a binder thread. New values are applied  through `MainThread` / `Dispatcher` (see the private helper `TableItemControl.RunOnMainThread`,  which also avoids blocking the UI thread).
5. **Detach a view before disconnecting it.** `DisconnectHandlers()` on a view that is still in a  layout makes the later removal throw (`MauiContext should have been set on parent`):  copy the children, `Clear()` the layout, then disconnect.
6. **Popups go through `App.ShowCommonPopupAsync` / `App.ClosePopupSafeAsync`.** They share one  screen: a second popup shown while the previous one is dismissing crashes the window.
7. **Table reloads are coalesced and serialized.** `AdapterManager` debounces whole-table  notifications (private `RequestTableReload`), pages run at most one clear+load at a time, and  `InsetTableToLayout` removes an old copy of the same table before adding a new one.
8. **Follow Material 3 styles.** Due to current limitations of MAUI, some controls may not well adapt to the lastest Material 3 styles, so redesigning some controls, such as replacing default handlers is allowed. For example, MAUI does not directly provide tonal buttons but accented, but changing background and text color of button to imitate tonal style does not cover ripple or highlight colors, so replacing handlers is necessary.

## Protocol facts worth knowing

* Commands are the `CommandType` enum (key code, read/write shortcut and settings items/tables).
* Notifications: `0x10` = one item changed (`[0x10, category]` then a UTF-8 item name from 0.3 on), `0x11` = table changed (`[0x11, category]` then a UTF-8 group name; an empty name means the whole table must be reloaded).
* Category `0` = shortcut table, `1` = settings table.
* `App.ProtocolVersion` is the controller's own protocol version; the device reports its own in its advertisement and the app adapts to it.
* One device at a time: the manager keeps a single `ConnectedDevice`.

### Attribute sets

A device serves two attribute sets and keeps the one that belongs to the client version the authentication reported. The set is chosen by the **characteristic the authentication is written to**, not by a message field:

| | 0.2 and older (16-bit) | 0.3 and later (128-bit) |
| --- | --- | --- |
| Service | `0000a000-…-00805f9b34fb` | `d80a299e-97fe-4d47-b85d-f7cb232f57d7` |
| Security (key read, auth write, response notify) | `0000a001-…` | `3aef5b0f-1638-471f-97f9-a898e94e8855` |
| Command (commands, responses, updates) | `0000a002-…` | `0913290d-e7ba-4830-8252-b839386261d9` |
| Chat | `0000a003-…` | `2b3ffd95-6555-4538-b2a1-515bf682b0ba` |
| Response transport | notify | **indicate** |
| Advertising marker | appearance `0x3b1e` | the service UUID (service data / 128-bit list) |

## Code structure

The code is mainly divided into three parts: **UI code**, **business logic code**, and **platform code**. Code positions rely as little as possible on explicit definitions, and instead are located through traversal or search.

* Typically, UI code is initially designed by the developer to outline its framework, and can then be visually optimized and refined by an Agent.

* The business code is first written by the developer according to the communication protocol to ensure that the logic meets the protocol requirements, and then checked by the Agent for problems like any asynchronous race conditions or other logical errors and corrected; if possible, it can further be compared with the firmware code to point out any conflicts between the two protocols, and if there are any, guide the developer to make modifications.

* Platform code adaptation is mainly done by the Agent. For example, adapting the UI to match native styles, and handling differences across platforms in protocol backend, permission granting, and system calls.

**Follow the principle of minimal changes**, ensuring that the code logic is simplified as much as possible, such as reducing the use of complex state machines or waits. Try to modify only one type of code: for example, when adapting UI styles for different platforms, try to modify only the platform code without changing the UI code, to ensure the simplicity and universality of the UI code; when modifying business logic code, if it does not involve UI presentation, there is no need to change the UI code.

Icons are rendered from the Material Symbols font by `tools/IconPack/` during the build; the font itself is not shipped.
Referencing a new icon name in `IconsHelper.GetIcon("...")`, `{utils:Icon Name=...}` or
`IconImage.Name` is enough. An unknown name fails the build.

About code style: Tabs, `partial` classes, file-scoped namespaces on pages. Comments explain why, not what. All
user-facing text lives in `Resources/AppResources*.resx` (English, zh-Hans, zh-Hant).

## Build, install, debug

```sh
dotnet build WkcCommunicator.csproj -f net10.0-android -c Debug \ -p:UseSharedCompilation=false -p:EmbedAssembliesIntoApk=true -p:RuntimeIdentifier=android-arm64

adb -s <serial> install -r bin/Debug/net10.0-android/android-arm64/com.lthoms.wkccomm-Signed.apk
adb -s <serial> logcat -b crash     # unhandled exception stack traces
```

* `Debug.WriteLine` output appears in logcat under the tag `app_process64`.
* After installing a new build, force-stop and start the app instead of expecting a hot reload.
* **Never delete the user's saved device while testing without permission** — that discards the pairing key and the device has to be paired again.
* Debugging might run into performance issues. For example, when testing whether transition animations are complete and smooth, the debugging overhead can cause stutters compared to the actual release version. If you run into this, you can later build and install using the Release configuration with the same signing as the debug package, and then test the actual animation effects by simulating clicks, key presses, and so on.

## Working with real hardware

* Don't assume the OSD stays in the same place after disconnecting, and the menu might have to be re-navigated after every reconnect.
* Keys can be sent from `My Devices` (or as key-code commands); a UVC capture of the device screen (`ffmpeg -f dshow -i "video=<capture>"`) is the reliable way to see what the device shows, but its frames may lag behind the real screen by a few hundred milliseconds.
* Everything that cannot be observed from the phone belongs to the user: ask instead of assuming.

## About modifying this file
* Do not modify this file without the developer's permission.
* Ensure the conciseness of the document, and do not add entries to it directly every time a problem is solved.