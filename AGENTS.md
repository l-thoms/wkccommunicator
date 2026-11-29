# AGENTS.md

## What this project is

**WKC (Walking Kiger Camera)** is an open standard for the link between a controller (a phone) and
smart Kigurumi gear (the device). This repository is the **reference controller implementation**:
.NET MAUI, currently built for `net10.0-android` only.

Android is the supported platform. Platform-specific code lives in `Platforms/`; contributions that
add other platforms are welcome as long as the Android build and the protocol behaviour stay intact.

## Rules that must not be broken

1. **Keep older protocol versions working.** Devices in the field speak v0.2 and v0.3. Gate new
   behaviour on `ConnectedDevice.ProtocolVersion` and keep the legacy path alive
   (`AdapterManager.IsDeviceLegacy`, `LegacySettingsBorder`, time sync). A new protocol revision may
   never require a device update.
2. **Do not guess how the device behaves.** When device-side detail is needed, ask the user for
   evidence first: a UVC capture of the device screen, serial logs, firmware source. Never invent a
   device behaviour (timing, packet layout, notification order) from the app side alone.
3. **One device address is one `WkcDeviceInfo`.** `AdapterManager.GetOrCreateDevice` /
   `ResolveDevice` own creation; deleting a device calls `ForgetDevice`, so the next advertisement
   produces a new instance. Compare devices by reference; do not re-implement duplicate checks.
4. **Views only on the UI thread.** BLE callbacks arrive on a binder thread. New values are applied
   through `MainThread` / `Dispatcher` (see the private helper `TableItemControl.RunOnMainThread`,
   which also avoids blocking the UI thread).
5. **Detach a view before disconnecting it.** `DisconnectHandlers()` on a view that is still in a
   layout makes the later removal throw (`MauiContext should have been set on parent`):
   copy the children, `Clear()` the layout, then disconnect.
6. **Popups go through `App.ShowCommonPopupAsync` / `App.ClosePopupSafeAsync`.** They share one
   screen: a second popup shown while the previous one is dismissing crashes the window.
7. **Table reloads are coalesced and serialized.** `AdapterManager` debounces whole-table
   notifications (private `RequestTableReload`), pages run at most one clear+load at a time, and
   `InsetTableToLayout` removes an old copy of the same table before adding a new one.

## Protocol facts worth knowing

* Commands are the `CommandType` enum (key code, read/write shortcut and settings items/tables).
* Notifications: `0x10` = one item changed (`[0x10, category]` then a UTF-8 item name from 0.3 on),
  `0x11` = table changed (`[0x11, category]` then a UTF-8 group name; an empty name means the whole
  table must be reloaded).
* Category `0` = shortcut table, `1` = settings table.
* `App.ProtocolVersion` is the controller's own protocol version; the device reports its own in its
  advertisement and the app adapts to it.
* One device at a time: the manager keeps a single `ConnectedDevice`.

### Attribute sets

A device serves two attribute sets and keeps the one that belongs to the client version the
authentication reported. The set is chosen by the **characteristic the authentication is written
to**, not by a message field:

| | 0.2 and older (16-bit) | 0.3 and later (128-bit) |
| --- | --- | --- |
| Service | `0000a000-…-00805f9b34fb` | `d80a299e-97fe-4d47-b85d-f7cb232f57d7` |
| Security (key read, auth write, response notify) | `0000a001-…` | `3aef5b0f-1638-471f-97f9-a898e94e8855` |
| Command (commands, responses, updates) | `0000a002-…` | `0913290d-e7ba-4830-8252-b839386261d9` |
| Chat | `0000a003-…` | `2b3ffd95-6555-4538-b2a1-515bf682b0ba` |
| Response transport | notify | **indicate** |
| Advertising marker | appearance `0x3b1e` | the service UUID (service data / 128-bit list) |

`Utils/ProtocolUuids.cs` holds them. A device advertising the service UUID, or serving the 128-bit
command characteristic, is handled as a 0.3 device (`WkcDeviceInfo.UsesUuid128`); everything else
stays on the 0.2 path. Because the 0.3 command characteristic indicates, a write response arrives
after `WriteAsync` returned — `AdapterManager.SendCustomCommandAsync` awaits it through
`CommandResponse` instead of reading the last cached value.

## Codebase map

| Path | Role |
| --- | --- |
| `Utils/AdapterManager*.cs` | Process-wide singleton (`AdapterManager.Current`): BLE transport, handshake, device registry, tables, popups, reconnect |
| `Controls/DeviceLabel.*` | One device row; classic and card appearance |
| `Controls/TableItemControl.cs` | One row of a shortcut/settings table (switch, number, picker, action, text) |
| `Controls/TableGroupBorder.cs` | One table group |
| `MainPage`, `MyDevicePage`, `DeviceSettingsPage`, `PreferencePage` | UI; pages never touch the adapter directly |
| `tools/IconPack/` | Build-time icon renderer |

Icons are rendered from the Material Symbols font during the build; the font itself is not shipped.
Referencing a new icon name in `IconsHelper.GetIcon("...")`, `{utils:Icon Name=...}` or
`IconImage.Name` is enough. An unknown name fails the build.

## Build, install, debug

```sh
dotnet build WkcCommunicator.csproj -f net10.0-android -c Debug \
  -p:UseSharedCompilation=false -p:EmbedAssembliesIntoApk=true -p:RuntimeIdentifier=android-arm64

adb -s <serial> install -r bin/Debug/net10.0-android/android-arm64/com.lthoms.wkccomm-Signed.apk
adb -s <serial> logcat -b crash     # unhandled exception stack traces
```

* `Debug.WriteLine` output appears in logcat under the tag `app_process64`.
* After installing a new build, force-stop and start the app instead of expecting a hot reload.
* **Never delete the user's saved device while testing without permission** — that discards the
  pairing key and the device has to be paired again.

## Working with real hardware

* Don't assume the OSD stays in the same place after disconnecting, and the menu might have to be
  re-navigated after every reconnect.
* Keys can be sent from `My Devices` (or as key-code commands); a UVC capture of the device screen
  (`ffmpeg -f dshow -i "video=<capture>"`) is the reliable way to see what the device shows, but its
  frames may lag behind the real screen by a few hundred milliseconds.
* Everything that cannot be observed from the phone belongs to the user: ask instead of assuming.

## Style

Tabs, `partial` classes, file-scoped namespaces on pages. Comments explain why, not what. All
user-facing text lives in `Resources/AppResources*.resx` (English, zh-Hans, zh-Hant).
