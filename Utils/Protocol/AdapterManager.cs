using Android.OS.Strictmode;
using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Behaviors;
using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Views;
using Newtonsoft.Json;
using Plugin.BLE.Abstractions.Contracts;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Threading.Tasks;
using WkcCommunicator.Controls;
using WkcCommunicator.Types;
using WkcCommunicator.Utils.UI;
using System.Threading.Tasks.Dataflow;

namespace WkcCommunicator.Utils.Protocol
{
	internal class CheckPermissions : Permissions.BasePlatformPermission
	{
#if ANDROID
		public override (string androidPermission, bool isRuntime)[] RequiredPermissions => GetRequiredPermissions();

		private (string androidPermission, bool isRuntime)[] GetRequiredPermissions()
		{
			var permissions = new List<string>();

			if (DeviceInfo.Version.Major >= 12)
			{
				permissions.Add(global::Android.Manifest.Permission.BluetoothScan);
				permissions.Add(global::Android.Manifest.Permission.BluetoothConnect);
			}
			permissions.Add(global::Android.Manifest.Permission.Bluetooth);
			permissions.Add(global::Android.Manifest.Permission.BluetoothAdmin);
			permissions.Add(global::Android.Manifest.Permission.AccessCoarseLocation);
			permissions.Add(global::Android.Manifest.Permission.AccessFineLocation);

			var result = new List<(string androidPermission, bool isRuntime)>();
			foreach (var permission in permissions)
			{
				result.Add((permission, true));
			}

			return result.ToArray();
		}
#endif
	}

	public partial class AdapterManager
	{
		/// <summary>
		/// The manager of this process.
		///
		/// The Bluetooth connection belongs to the process, not to a page. Android can destroy and
		/// recreate the activity while the process (and with it the platform connection) keeps
		/// running - for example after leaving the app while a navigation animation is running.
		/// A page owned manager would then come back empty ("not connected") although the device is
		/// still connected, and neither reconnecting nor disconnecting through that fresh manager
		/// could work, while the real connection - and its encryption session - stayed alive.
		/// Keeping one manager per process keeps the connection, the session key and the pending
		/// operation state available to the recreated UI.
		/// </summary>
		public static AdapterManager Current { get; } = new AdapterManager();

		public List<WkcDeviceInfo>? SavedDevices { get; private set; }
		public List<WkcDeviceInfo>? ChatOnlyDevices { get; private set; }
		public IReadOnlyList<WkcDeviceInfo> SavedOrChatOnlyDevices
		{
			get
			{
				List<WkcDeviceInfo> devices = [.. SavedDevices ?? new List<WkcDeviceInfo>(), .. ChatOnlyDevices ?? new List<WkcDeviceInfo>()];
				return devices.AsReadOnly();
			}
		}
		public List<WkcDeviceInfo> ScannedDevices { get; private set; } = new List<WkcDeviceInfo>();
		public List<WkcDeviceInfo> ScanningDevices { get; private set; } = new List<WkcDeviceInfo>();
		// Store MAC Address and MFG bytes before the main advertise set discovered
		public List<NonConnectableDeviceInfo> NonConnectableDevices { get; private set; } = new List<NonConnectableDeviceInfo>();

		/// <summary>
		/// The single instance of every device address. The saved list, the scan lists and the connection
		/// all refer to that instance, so a consumer may compare devices by reference. Deleting a device
		/// drops its instance (<see cref="ForgetDevice"/>), and the next advertisement of the same address
		/// then creates a new one.
		/// </summary>
		private readonly Dictionary<string, WkcDeviceInfo> DevicesByAddress = new(StringComparer.Ordinal);

		private readonly object DevicesLock = new();

		/// <summary>Preference key of the fully verified devices; the image cache reads it too.</summary>
		internal const string SavedDevicesPreference = "SavedDevices";

		/// <summary>Preference key of the chat-only devices; the image cache reads it too.</summary>
		internal const string ChatOnlyDevicesPreference = "ChatOnlyDevices";

		// One pending reload per table type (see RequestTableReload).
		private readonly Dictionary<TableGroupType, CancellationTokenSource> ReloadDebounce = new();

		private static readonly TimeSpan ReloadDebounceDelay = TimeSpan.FromMilliseconds(250);
		private WkcDeviceInfo? _connectedDevice;
		private WkcDeviceInfo? _chatDevice;
		public bool AllowDisconnect { get; set; } = true;
		private List<TableGroupBorder> RegisteredShortcutGroups { get; } = new List<TableGroupBorder>();
		private List<TableGroupBorder> RegisteredSettingsGroups { get; } = new List<TableGroupBorder>();
		private IReadOnlyList<TableGroupBorder> RegisteredGroups
		{
			get => [.. RegisteredShortcutGroups, .. RegisteredSettingsGroups];
		}

		private IReadOnlyList<TableItemControl> RegisteredShortcutControls
		{
			get
			{
				List<TableItemControl> result = new List<TableItemControl>();
				foreach (var group in RegisteredShortcutGroups)
					result.AddRange(GetTableControlsFromGroup(group));
				return result.AsReadOnly();
			}
		}
		private IReadOnlyList<TableItemControl> RegisteredSettingsControls
		{
			get
			{
				List<TableItemControl> result = new List<TableItemControl>();
				foreach (var group in RegisteredSettingsGroups)
					result.AddRange(GetTableControlsFromGroup(group));
				return result.AsReadOnly();
			}
		}
		private IReadOnlyList<TableItemControl> RegisteredControls
		{
			get => [.. RegisteredShortcutControls, .. RegisteredSettingsControls];
		}

		public byte[]? AES { get; set; }
		public DateTime NotifyTimestamp{ get; set; }
		public DateTime ValueTimestamp{ get; set; }

		public event DeviceInfoEventHandler? Connected;
		public event DeviceInfoEventHandler? Disconnected;
		public event DeviceInfoEventHandler? ConnectFailed;
		public event DeviceInfoEventHandler? DeviceDiscovered;
		public event DeviceInfoEventHandler? DeviceUndiscovered;
		public event DeviceInfoEventHandler? DeviceDeleted;
		public event DeviceInfoEventHandler? ChatStarted;
		public event DeviceInfoEventHandler? ChatStopped;
		public event EventHandler? ReloadShortcut;
		public event EventHandler? ReloadSettings;

		/// <summary>
		/// The device the app is connected to. Changing it raises <see cref="Disconnected"/> for the device
		/// that was connected before and <see cref="Connected"/> for the new one, so a view can follow both
		/// directions instead of having to guess them from one "changed" notification.
		/// </summary>
		public WkcDeviceInfo? ConnectedDevice
		{
			get => _connectedDevice;
			set
			{
				value = value == null ? null : ResolveDevice(value);
				WkcDeviceInfo? previous = _connectedDevice;
				if (ReferenceEquals(previous, value))
					return;

				_connectedDevice = value;
				Post(() =>
				{
					if (previous != null)
					{
						Disconnected?.Invoke(this, new DeviceInfoEventArgs(previous));
						ClearAllGroups();
					}
					if (value != null)
						Connected?.Invoke(this, new DeviceInfoEventArgs(value));
				});
			}
		}

		public WkcDeviceInfo? ChatDevice
		{
			get => _chatDevice;
			set
			{
				bool started = value != null;
				bool stopped = _chatDevice != null && value == null;
				var previous = _chatDevice;
				_chatDevice = value;
				if (started) ChatStarted?.Invoke(this, new DeviceInfoEventArgs(value));
				if (stopped) ChatStopped?.Invoke(this, new DeviceInfoEventArgs(previous));
			}
		}

		private async void CommandCharacteristic_ValueUpdated(object? sender, Plugin.BLE.Abstractions.EventArgs.CharacteristicUpdatedEventArgs e)
		{
			if (ConnectedDevice == null) return;
			byte[]? result = DecodeResult(ConnectedDevice, e.Characteristic.Value, true, false);
			if (result is { Length: >= 1 } && result[0] is not (0x10 or 0x11) && CommandResponse is { } pending && ReferenceEquals(pending.Device, ConnectedDevice))
			{
				// A write response (status byte first), not a table update.
				pending.Response.TrySetResult(result);
				return;
			}
			if (result == null || result.Length < 1 || ConnectedDevice.ProtocolVersion == null) return;
			if (ConnectedDevice.ProtocolVersion[1] >= 2)
			{
				switch (result[0])
				{
					case 0x10:
						if (ConnectedDevice.ProtocolVersion[1] >= 3 && result.Length < 2) return;
						string itemName = Encoding.UTF8.GetString(result.Skip(ConnectedDevice.ProtocolVersion[1] >= 3 ? 2 : 1).ToArray());
						IEnumerable<TableItemControl> registered = ConnectedDevice.ProtocolVersion[1] <= 2 ? RegisteredControls :
												 result[1] == 0 ? RegisteredShortcutControls :
												 result[1] == 1 ? RegisteredSettingsControls :
												 Array.Empty<TableItemControl>();
						foreach (var control in registered)
							if (control.Name == itemName)
							{
								await control.UpdateAsync();
							}
						break;
					case 0x11:
						if (ConnectedDevice.ProtocolVersion[1] <= 2 || result.Length < 2) return;
						string groupName = Encoding.UTF8.GetString(result.Skip(2).ToArray());
						List<TableGroupBorder> groups = result[1] switch
						{
							0 => RegisteredShortcutGroups,
							1 => RegisteredSettingsGroups,
							_ => new List<TableGroupBorder>()
						};
						if (groupName == "")
						{
							// Reload all tables. A burst of these notifications (rapid language changes on the
							// device) is coalesced into a single reload, and the table is cleared and reloaded on the
							// UI thread because clearing disconnects the handlers of its views.
							RequestTableReload(result[1] == 0 ? TableGroupType.Shortcut : TableGroupType.Settings);
						}
						else
						{
							// Reload a table
							foreach (var group in groups)
							{
								if (groupName == group.Name)
								{
									await group.UpdateAsync();
								}
							}
						}
						break;
				}
			}
		}

		/// <summary>
		/// Coalesces whole table notifications into one reload. Pressing left and right on the device to change
		/// the language sends a notification per key press, and one reload per notification made the page
		/// append the table again while the previous load was still running.
		/// </summary>
		private void RequestTableReload(TableGroupType type)
		{
			CancellationTokenSource cts = new();
			lock (ReloadDebounce)
			{
				if (ReloadDebounce.TryGetValue(type, out CancellationTokenSource? previous))
					previous.Cancel();

				ReloadDebounce[type] = cts;
			}

			_ = Task.Run(async () =>
			{
				try
				{
					await Task.Delay(ReloadDebounceDelay, cts.Token);
				}
				catch (OperationCanceledException)
				{
					return;
				}

				await MainThread.InvokeOnMainThreadAsync(() =>
				{
					lock (ReloadDebounce)
					{
						if (!ReloadDebounce.TryGetValue(type, out CancellationTokenSource? current) || !ReferenceEquals(current, cts))
							return;

						ReloadDebounce.Remove(type);
					}

					ClearGroup(type);
					if (type == TableGroupType.Shortcut)
						ReloadShortcut?.Invoke(this, new EventArgs());
					else
						ReloadSettings?.Invoke(this, new EventArgs());
				});
			});
		}

		private void ClearGroup(TableGroupType groupType)
		{
			// Only the registry is dropped here. The views belong to the page that shows them, and a view that
			// is disconnected while it is still in a layout can no longer be removed from it (its MauiContext
			// dies with the handler), so detaching and disconnecting is left to that page.
			List<TableGroupBorder> groups = groupType switch
			{
				TableGroupType.Shortcut => RegisteredShortcutGroups,
				TableGroupType.Settings => RegisteredSettingsGroups,
				_ => new List<TableGroupBorder>()
			};
			groups.Clear();
		}

		public void ClearAllGroups()
		{
			ClearGroup(TableGroupType.Shortcut);
			ClearGroup(TableGroupType.Settings);
		}

		/// <summary>
		/// Drops the state that belonged to a UI which no longer exists (see <see cref="Current"/>):
		/// the pending requests, which would otherwise block every later request, and the controls the
		/// old page registered for update notifications.
		/// </summary>
		internal void ResetUiState()
		{
			NotifyTimestamp = InitTime();
			ValueTimestamp = InitTime();
		}

		public static string AddressToString(byte[]? addressBytes)
		{
			string result = "";
			if (addressBytes != null)
				for (int i = 0; i < addressBytes.Length; i++)
				{
					result += addressBytes[i].ToString("X2");
					if (i < addressBytes.Length - 1)
						result += ":";
				}
			else return AppResources.DeviceLabel_Unknown;
			return result;
		}

		public static bool CompareAddress(byte[]? address1, byte[]? address2)
		{
			if (address1 == null || address2 == null) return false;
			return Enumerable.SequenceEqual(address1, address2);
		}

		public static bool CompareAddress(Guid addressGuid, byte[]? addressByte)
		{
			return CompareAddress(addressGuid.ToByteArray().TakeLast(6).ToArray(), addressByte);
		}

		public static bool CompareAddress(IDevice? physicalDevice, WkcDeviceInfo? virtualDevice)
		{
			if (physicalDevice == null || virtualDevice == null) return false;
			return CompareAddress(physicalDevice.Id, virtualDevice.Address);
		}

		/// <summary>The single instance of an address; creates it when the address is still unknown.</summary>
		public WkcDeviceInfo GetOrCreateDevice(byte[]? address)
		{
			string key = AddressToString(address);
			lock (DevicesLock)
			{
				if (DevicesByAddress.TryGetValue(key, out WkcDeviceInfo? known))
					return known;

				var deviceInfo = new WkcDeviceInfo { Address = address?.ToArray() };
				DevicesByAddress[key] = deviceInfo;
				return deviceInfo;
			}
		}

		/// <summary>Looks up the single instance of an address without creating one.</summary>
		public bool TryGetDevice(byte[]? address, out WkcDeviceInfo? deviceInfo)
		{
			lock (DevicesLock)
				return DevicesByAddress.TryGetValue(AddressToString(address), out deviceInfo);
		}

		/// <summary>
		/// Maps an instance to the single instance of its address. The instance that is passed in is kept
		/// when its address is not known yet, so a caller never loses the data it already parsed.
		/// </summary>
		public WkcDeviceInfo ResolveDevice(WkcDeviceInfo deviceInfo)
		{
			lock (DevicesLock)
			{
				string key = AddressToString(deviceInfo.Address);
				if (DevicesByAddress.TryGetValue(key, out WkcDeviceInfo? known))
					return known;

				DevicesByAddress[key] = deviceInfo;
				return deviceInfo;
			}
		}

		/// <summary>
		/// Drops the instance of a deleted device. The instance stays valid for whoever still holds it, but
		/// the next advertisement of the same address produces a new instance.
		/// </summary>
		public void ForgetDevice(WkcDeviceInfo deviceInfo)
		{
			lock (DevicesLock)
			{
				string key = AddressToString(deviceInfo.Address);
				if (DevicesByAddress.TryGetValue(key, out WkcDeviceInfo? known) && ReferenceEquals(known, deviceInfo))
					DevicesByAddress.Remove(key);
			}
		}

		public static IDevice? GetPhysicalDevice(WkcDeviceInfo? deviceInfo)
		{
			if (deviceInfo == null) return null;
			var adapter = Plugin.BLE.CrossBluetoothLE.Current.Adapter;
			foreach (var d in adapter.ConnectedDevices)
			{
				var rawAddress = d.Id.ToByteArray().TakeLast(6).ToArray();
				if (AddressToString(rawAddress) == AddressToString(deviceInfo.Address))
					return d;
			}
			return null;
		}

		private static async Task<ICharacteristic?> GetKnownCharacteristicAsync(IDevice? physicalDevice, Guid serviceId, Guid characteristicId)
		{
			if (physicalDevice == null)
				return null;
			try
			{
				var services = await physicalDevice.GetServicesAsync();
				foreach (var service in services)
				{
					if (service.Id != serviceId) continue;
					var characteristics = await service.GetCharacteristicsAsync();
					foreach (var characteristic in characteristics)
					{
						if (characteristic.Id != characteristicId) continue;
						if (!characteristic.CanRead || !characteristic.CanWrite || !characteristic.CanUpdate) continue;
						return characteristic;
					}
				}
				return null;
			}
			catch { return null; }
		}

		private static async Task<ICharacteristic?> GetKnownCharacteristicAsync(WkcDeviceInfo? device, Guid serviceId, Guid characteristicId)
		{
			if (device == null) return null;
			IDevice? physicalDevice = device.PhysicalDevice;
			return await GetKnownCharacteristicAsync(physicalDevice, serviceId, characteristicId);
		}

		/// <summary>
		/// The characteristic the public key is read from and the authentication is written to. The set it
		/// belongs to decides the attribute set the device serves afterwards: an authentication written to
		/// the 0.2 characteristic gets the 0.2 set, one written to the 0.3 characteristic gets the 128-bit
		/// set. The response to the write is a notification on the same characteristic.
		/// </summary>
		public static async Task<ICharacteristic?> GetSecurityCharacteristicAsync(WkcDeviceInfo? device)
		{
			if (device == null)
				return null;

			return await GetCharacteristicAsync(device,
				ProtocolUuids.Service, ProtocolUuids.Security,
				ProtocolUuids.LegacyService, ProtocolUuids.LegacySecurity);
		}

		/// <summary>
		/// True when the 128-bit (0.3+) attribute set is expected. The advertised protocol version decides,
		/// and a lookup that already succeeded remembers which set the device really serves.
		/// </summary>
		private static bool PrefersUuid128(WkcDeviceInfo device) =>
			device.UsesUuid128Set ?? (device.ProtocolVersion?[1] ?? 0) >= 3;

		/// <summary>
		/// Looks a characteristic up in the attribute set the device is expected to serve and falls back to
		/// the other set when the advertisement and the served set disagree. The set that was used is
		/// remembered on the device, so the handshake message matches the characteristic it is written to
		/// (the firmware derives the attribute set from that write).
		/// </summary>
		private static async Task<ICharacteristic?> GetCharacteristicAsync(WkcDeviceInfo device,
			Guid service, Guid characteristic, Guid legacyService, Guid legacyCharacteristic)
		{
			bool prefersUuid128 = PrefersUuid128(device);
			ICharacteristic? result = prefersUuid128
				? await GetKnownCharacteristicAsync(device, service, characteristic)
				: await GetKnownCharacteristicAsync(device, legacyService, legacyCharacteristic);
			if (result != null)
			{
				device.UsesUuid128Set = prefersUuid128;
				return result;
			}

			result = prefersUuid128
				? await GetKnownCharacteristicAsync(device, legacyService, legacyCharacteristic)
				: await GetKnownCharacteristicAsync(device, service, characteristic);
			if (result != null)
				device.UsesUuid128Set = !prefersUuid128;
			return result;
		}
		/// <summary>
		/// The characteristic that carries commands and their responses: the 16-bit one up to 0.2, the
		/// 128-bit one (which indicates instead of notifying) from 0.3 on.
		/// </summary>
		public static async Task<ICharacteristic?> GetCommandCharacteristicAsync(WkcDeviceInfo? device)
		{
			if (device == null)
				return null;

			return await GetCharacteristicAsync(device,
				ProtocolUuids.Service, ProtocolUuids.Command,
				ProtocolUuids.LegacyService, ProtocolUuids.LegacyCommand);
		}

		/// <summary>Chat is not implemented yet; the lookup follows the attribute set of the device.</summary>
		public static async Task<ICharacteristic?> GetChatCharacteristicAsync(WkcDeviceInfo? device)
		{
			if (device == null)
				return null;

			return await GetCharacteristicAsync(device,
				ProtocolUuids.Service, ProtocolUuids.Chat,
				ProtocolUuids.LegacyService, ProtocolUuids.LegacyChat);
		}

		public static async Task<bool> CheckPermissionAsync()
		{
#if ANDROID
			var status = await Permissions.CheckStatusAsync<CheckPermissions>();
			if (status == PermissionStatus.Granted) return true;

			status = await Permissions.RequestAsync<CheckPermissions>();
			if (status == PermissionStatus.Granted) return true;
			return false;
#else
			return true;
#endif
		}

		public static DateTime InitTime() => new DateTime(0, DateTimeKind.Local).AddYears(1970);

		public static byte[] GetTimeBytes(DateTime time)
		{
			DateTime standardTime = InitTime();
			TimeSpan timeDiff = time - standardTime;
			long timeResult = (long)timeDiff.TotalMicroseconds;
			return [
				.. BitConverter.GetBytes(timeResult)
			];

		}

		public static DateTime GetTimeFromBytes(byte[] data)
		{
			DateTime result = InitTime();
			if (data.Length < 8) return result;
			result = result.AddMicroseconds(BitConverter.ToInt64(data, 0));
			return result;
		}

		public static bool IsDeviceLegacy(WkcDeviceInfo? device)
		{
			if (device == null) return false;
			return device.ProtocolVersion == null || CompareVersion(device.ProtocolVersion, [0, 1, 0, 0]) <= 0;
		}

		private void ExtractPreference(string name, List<WkcDeviceInfo> preferenceList)
		{
			string preference = Preferences.Get(name, "[]");
			WkcDeviceInfo[]? infos = JsonConvert.DeserializeObject<WkcDeviceInfo[]>(preference);
			if (infos != null)
			preferenceList.AddRange(infos);

			// Every address is one instance: an older preference file may still hold the same address twice,
			// and those entries are collapsed here so the rest of the code can rely on that invariant.
			var registeredAddresses = new HashSet<string>(StringComparer.Ordinal);
			for (int i = preferenceList.Count - 1; i >= 0; i--)
			{
				WkcDeviceInfo saved = preferenceList[i];
				string key = AddressToString(saved.Address);
				if (!registeredAddresses.Add(key))
				{
					Debug.WriteLine($"Duplicate saved device {key} removed");
					preferenceList.RemoveAt(i);
					continue;
				}

				DevicesByAddress[key] = saved;
			}
		}

		private AdapterManager()
		{
			if (SavedDevices == null)
			{
				SavedDevices = new List<WkcDeviceInfo>();
				ExtractPreference(SavedDevicesPreference, SavedDevices);
			}
			if (ChatOnlyDevices == null)
			{
				ChatOnlyDevices = new List<WkcDeviceInfo>();
				ExtractPreference(ChatOnlyDevicesPreference, ChatOnlyDevices);
			}

			// Saved devices keep their background images; register them before any card asks for one.
			SyncBackgroundImages();

			// The manager owns the adapter events; pages only listen to the manager.
			AttachAdapter();
		}

		public void SaveDevicePreference()
		{
			Preferences.Set(SavedDevicesPreference, JsonConvert.SerializeObject(SavedDevices));
			// Chat-only keys are as durable as full-access keys: without this the application would have to
			// be repeated after every app restart. The list stays untouched while it has not been loaded yet,
			// so a save before that cannot empty it.
			if (ChatOnlyDevices != null)
				Preferences.Set(ChatOnlyDevicesPreference, JsonConvert.SerializeObject(ChatOnlyDevices));
			SyncBackgroundImages();
		}

		/// <summary>
		/// Keeps the image cache in step with the saved devices: the background image of a saved
		/// device becomes permanent (it has to survive restarts and cache cleanups) and images that no
		/// saved device references any more are dropped again.
		/// </summary>
		public void SyncBackgroundImages()
		{
			var images = ImageResourcesManager.Current;
			var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var device in SavedOrChatOnlyDevices)
			{
				if (device.BackgroundImageUrl is not { Length: > 0 } url)
					continue;

				byte[] hash = ImageResourcesManager.Hash(url);
				images.AppendPernament(hash);
				wanted.Add(Convert.ToHexString(hash));
			}

			foreach (byte[] hash in images.PernamentKeys.ToArray())
			{
				if (!wanted.Contains(Convert.ToHexString(hash)))
					images.RemovePernament(hash);
			}
		}

		/// <summary>
		/// The write response of a command. From 0.3 on the command characteristic indicates instead of
		/// notifying, so the answer arrives after the write returned and has to be awaited.
		/// </summary>
		private (WkcDeviceInfo Device, TaskCompletionSource<byte[]?> Response)? CommandResponse;

		/// <summary>How long a command waits for its write response.</summary>
		private static readonly TimeSpan CommandResponseTimeout = TimeSpan.FromSeconds(5);

		public async Task<byte[]?> SendCustomCommandAsync(byte[]? command)
		{
			if (ConnectedDevice == null) return null;
			var commandCharacteristic = await GetCommandCharacteristicAsync(ConnectedDevice);
			if (commandCharacteristic == null || command == null) return null;

			TaskCompletionSource<byte[]?> response = new(TaskCreationOptions.RunContinuationsAsynchronously);
			CommandResponse = (ConnectedDevice, response);
			try
			{
				byte[]? commandEncoded = EncodeCommand(command);
				if (commandEncoded == null) return null;

				// The answer may arrive before or after the write completes, depending on whether the
				// characteristic notifies (0.2) or indicates (0.3), so it is awaited either way.
				await commandCharacteristic.WriteAsync(commandEncoded);
				return await response.Task.WaitAsync(CommandResponseTimeout);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Command {Convert.ToHexString(command ?? [])} failed: {ex.Message}");
				return null;
			}
			finally
			{
				CommandResponse = null;
			}
		}

		public async Task<byte[]?> GetCommandOutputAsync(Action? failedCallback = null)
		{
			if (ConnectedDevice == null) return null;
			var commandCharacteristic = await GetCommandCharacteristicAsync(ConnectedDevice);
			//byte[]? output = null;
			List<byte> outputList = new List<byte>();
			if (commandCharacteristic != null)
			{
				try
				{
					byte[]? output = null;
					do
					{
						var result = await commandCharacteristic.ReadAsync();
						if (result.resultCode == 0)
						{
							output = DecodeResult(ConnectedDevice, result.data, false, true);
							if (output == null) throw new InvalidDataException();
							outputList.AddRange(output.Skip(1));
						}
						else break;
					} while (output != null && output.Length > 0 && output[0] != 0);
				}
				catch
				{
					if (failedCallback != null)
						failedCallback();
					return null;
				}
			}
			return outputList.ToArray();
		}

		public TableGroup? ParseTableNode(JsonNode node)
		{
			JsonNode? groupNameNode = node["name"];
			JsonNode? groupDisplayNameNode = node["display_name"];
			string groupName, groupDisplayName;
			if (groupNameNode == null || groupNameNode.GetValueKind() != JsonValueKind.String)
			{
				if (IsDeviceLegacy(ConnectedDevice))
				{
					groupName = AppResources.Table_UnnamedGroup;
					groupDisplayName = groupName;
				}
				else return null;
			}
			else
			{
				groupName = groupNameNode.GetValue<string>();
				if (IsDeviceLegacy(ConnectedDevice))
					groupDisplayName = groupName;
				else
				{
					if (groupDisplayNameNode == null || groupDisplayNameNode.GetValueKind() != JsonValueKind.String)
						groupDisplayName = AppResources.Table_UnnamedGroup;
					else
						groupDisplayName = groupDisplayNameNode.GetValue<string>();
				}
			}
			List<TableItem> items = new List<TableItem>();
			JsonNode? itemsNode = node["items"];
			JsonArray itemsArray;
			if (itemsNode != null && itemsNode.GetValueKind() == JsonValueKind.Array)
				itemsArray = itemsNode.AsArray();
			else
			{
				return new TableGroup() { Name = groupName, DisplayName = groupDisplayName, Items = null };
			}

			foreach (var item in itemsArray)
			{
				try
				{
					if (item == null) continue;
					JsonNode? typeNode = item["type"];
					if (typeNode == null || typeNode.GetValueKind() != JsonValueKind.String) continue;
					string typeString = typeNode.GetValue<string>();
					TableItem tableItem = new TableItem();
					JsonNode? itemNameNode = item["name"];
					JsonNode? displayNameNode = item["display_name"];
					JsonNode? optionsNode = item["options"];
					JsonNode? valueNode = item["value"];
					JsonNode? minNode = item["min"];
					JsonNode? maxNode = item["max"];
					JsonNode? lengthNode = item["length"];
					if (itemNameNode == null || itemNameNode.GetValueKind() != JsonValueKind.String)
						continue;
					else
						tableItem.Name = itemNameNode.GetValue<string>();
					if (displayNameNode == null || displayNameNode.GetValueKind() != JsonValueKind.String)
						tableItem.DisplayName = AppResources.Table_UnnamedProperty;
					else
						tableItem.DisplayName = displayNameNode.GetValue<string>();
					tableItem.Type = typeString switch
					{
						"action" => TableItemType.Action,
						"switch" => TableItemType.Switch,
						"integer" => TableItemType.Integer,
						"decimal" => TableItemType.Decimal,
						"picker" => TableItemType.Picker,
						"string" => TableItemType.String,
						_ => TableItemType.Unknown
					};
					switch (tableItem.Type)
					{
						case TableItemType.Action:
						case TableItemType.Picker:
							if (optionsNode != null && optionsNode.GetValueKind() == JsonValueKind.Array)
							{
								List<string> optionsList = new List<string>();
								JsonArray optionsArray = optionsNode.AsArray();
								foreach (var option in optionsArray)
								{
									if (option == null || option.GetValueKind() != JsonValueKind.String)
										optionsList.Add(AppResources.Table_UnnamedOption);
									else
										optionsList.Add(option.GetValue<string>());
								}
								tableItem.Options = optionsList.ToArray();
							}
							if (valueNode != null && valueNode.GetValueKind() == JsonValueKind.Number)
								tableItem.NumberValue = Convert.ToInt32(valueNode.GetValue<double>());
							break;
						case TableItemType.Switch:
							if (valueNode != null && valueNode.GetValueKind() == JsonValueKind.True)
								tableItem.BoolValue = true;
							break;
						case TableItemType.Integer:
						case TableItemType.Decimal:
							if (minNode != null && minNode.GetValueKind() == JsonValueKind.Number)
								tableItem.Min = tableItem.Type == TableItemType.Integer ? Convert.ToInt32(minNode.GetValue<double>()) : minNode.GetValue<double>();
							else
								tableItem.Min = tableItem.Type == TableItemType.Integer ? int.MinValue : double.MinValue;

							if (maxNode != null && maxNode.GetValueKind() == JsonValueKind.Number)
								tableItem.Max = tableItem.Type == TableItemType.Integer ? Convert.ToInt32(maxNode.GetValue<double>()) : maxNode.GetValue<double>();
							else
								tableItem.Max = tableItem.Type == TableItemType.Integer ? int.MaxValue : double.MaxValue;

							if (tableItem.Min > tableItem.Max)
								continue;
							if (valueNode != null && valueNode.GetValueKind() == JsonValueKind.Number)
								tableItem.NumberValue = tableItem.Type == TableItemType.Integer ? Convert.ToInt32(valueNode.GetValue<double>()) : valueNode.GetValue<double>();
							if (tableItem.NumberValue < tableItem.Min) tableItem.NumberValue = tableItem.Min;
							if (tableItem.NumberValue > tableItem.Max) tableItem.NumberValue = tableItem.Max;
							break;
						case TableItemType.String:
							if (lengthNode != null && lengthNode.GetValueKind() == JsonValueKind.Number)
								tableItem.StringLength = Convert.ToInt32(lengthNode.GetValue<double>());
							else
								tableItem.StringLength = 30;
							if (valueNode != null && valueNode.GetValueKind() == JsonValueKind.String)
								tableItem.StringValue = valueNode.GetValue<string>();
							else
								tableItem.StringValue = "";
							break;
						default:
							continue;
					}
					items.Add(tableItem);
				}
				catch
				{
					continue;
				}
			}
			return new TableGroup() { Name = groupName, DisplayName = groupDisplayName, Items = items.ToArray() };
		}

		public TableGroup[]? ParseTableGroups(string tableGroups)
		{
			if (ConnectedDevice == null) return null;
			JsonNode? node;
			try
			{
				node = JsonNode.Parse(tableGroups);
			}
			catch
			{
				return null;
			}

			if (node == null || node.GetValueKind() != JsonValueKind.Array) return null;
			JsonArray array = node.AsArray();
			List<TableGroup> result = new List<TableGroup>();
			foreach (var group in array)
			{
				if (group == null) continue;
				var tableGroup = ParseTableNode(group);
				if (tableGroup != null)
					result.Add(tableGroup);
			}
			return result.ToArray();
		}

		public void ParseGroupToBorder(TableGroupBorder groupBorder, TableGroup group, TableGroupType type)
		{
			StackBase? stack = groupBorder.Content as StackBase;
			if (stack != null)
			{
				foreach (var control in stack)
					control.DisconnectHandlers();
				stack.Clear();
			}
			else
			{
				groupBorder.Content?.DisconnectHandlers();
				groupBorder.Content = stack = new VerticalStackLayout()
				{
					Spacing = 12
				};
			}


			Label groupTitle = new Label()
			{
				FontSize = Convert.ToDouble(new FontSizeConverter().ConvertFromString("Medium")),
				FontAttributes = FontAttributes.Bold,
				Text = group.DisplayName ?? Resources.AppResources.Table_UnnamedGroup
			};
			if (Application.Current != null)
				groupTitle.SetAppTheme(Label.TextColorProperty, Application.Current.Resources["Primary"], Application.Current.Resources["PrimaryDark"]);
			stack.Add(groupTitle);
			if (group.Items != null)
				foreach (var item in group.Items)
				{
					if (item == null) continue;
					TableItemControl control = new TableItemControl(item, type);
					if (control.Name != null)
					{
						stack.Add(control);
					}
					else
					{
						control.DisconnectHandlers();
					}
				}
			groupBorder.Content = stack;
		}

		public void InsetTableToLayout(TableGroup[]? groups, Layout layout, TableGroupType type)
		{
			if (groups == null) return;


			// A reload that overlapped the clear can leave the previous table in the layout: drop it first so
			// the same groups can never be appended twice.
			for (int i = layout.Count - 1; i >= 0; i--)
			{
				if (layout[i] is not TableGroupBorder previousBorder || previousBorder.GroupType != type)
					continue;

				// Detach first: a disconnected view can no longer be removed from its layout (MAUI needs its
				// MauiContext, which dies with the handler) and the removal would throw.
				layout.RemoveAt(i);
				previousBorder.DisconnectHandlers();
			}
			foreach (var group in groups)
			{
				TableGroupBorder groupBorder = new TableGroupBorder(group.Name, type)
				{
					Margin = new Thickness(24, 0),
					Padding = new Thickness(12),
					StrokeThickness = 0,
					StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle()
					{
						CornerRadius = 12
					},

				};
				if (Application.Current != null)
					groupBorder.SetAppTheme(VisualElement.BackgroundColorProperty, Application.Current.Resources["SurfaceContainerLight"],
					Application.Current.Resources["SurfaceContainerDark"]);

				ParseGroupToBorder(groupBorder, group, type);

				(type == TableGroupType.Settings ? RegisteredSettingsGroups : RegisteredShortcutGroups).Add(groupBorder);
				layout.Add(groupBorder);
			}
		}

		private IReadOnlyList<TableItemControl> GetTableControlsFromGroup(TableGroupBorder group)
		{
			List<TableItemControl> result = new List<TableItemControl>();
			if (group.Content is StackBase stack)
			{
				foreach(var control in stack)
				{
					if (control is TableItemControl item)
						result.Add(item);
				}
			}
			return result.AsReadOnly();
		}

		public async Task DisconnectToDeviceForce(WkcDeviceInfo? deviceInfo, bool connectionLost = false, bool requestQueue = true)
		{
			// Work on the instance of that address when it is a known device (a stale copy compares unequal).
			if (deviceInfo != null && TryGetDevice(deviceInfo.Address, out WkcDeviceInfo? known) && known != null)
				deviceInfo = known;
			if (deviceInfo == null) return;

			// Only the session device owns the global connection state. A failed attempt on another device
			// (for example a rejected chat-only application) must not drop the session that is still up.
			bool isSessionDevice = ReferenceEquals(ConnectedDevice, deviceInfo);
			// Whoever takes the queue has to return it: a holder that is left behind blocks the device for
			// every later operation (connecting again, verifying, sending).
			bool tookQueue = false;
			if (requestQueue)
			{
				if (!await deviceInfo.RequestQueue())
					return;
				tookQueue = true;
			}
			try
			{
				if (isSessionDevice && deviceInfo != null)
					await DetachCommandHandlerAsync(deviceInfo);

				if (deviceInfo == null || !AllowDisconnect)
				{
					return;
				}
				var adapter = Plugin.BLE.CrossBluetoothLE.Current.Adapter;
				var physicalDevice = GetPhysicalDevice(deviceInfo);
				if (physicalDevice == null)
				{
					if (isSessionDevice) ConnectedDevice = null;
					return;
				}
				if (physicalDevice.State != Plugin.BLE.Abstractions.DeviceState.Disconnected)
				{
					try
					{
						Debug.WriteLine("Try to disconnect");
						if (ReferenceEquals(ConnectedDevice, deviceInfo))
						{
							try
							{
								var characteristic = await GetCommandCharacteristicAsync(ConnectedDevice);
								if (characteristic != null && characteristic.WriteType == Plugin.BLE.Abstractions.CharacteristicWriteType.WithResponse)
									await characteristic.StopUpdatesAsync();
							}
							catch { Debug.WriteLine("Failed to stop update"); }
							ConnectedDevice = null;
						}
						physicalDevice = GetPhysicalDevice(deviceInfo);
						if (!connectionLost && physicalDevice != null)
						{
							await adapter.DisconnectDeviceAsync(physicalDevice);
							physicalDevice.Dispose();
						}
					}
					catch (Exception ex)
					{
						Debug.WriteLine(ex.Message);
					}
				}
			}
			finally
			{
				if (isSessionDevice && deviceInfo != null)
				{
					deviceInfo.ClearRequest();
					NotifyTimestamp = InitTime();
					ValueTimestamp = InitTime();
				}
				// The holder is dropped after the waiters were cancelled, so the queue is empty afterwards.
				if (tookQueue) deviceInfo.ReleaseQueue();
			}
		}

		/// <summary>Removes the session notifications from the command characteristic of a device.</summary>
		private async Task DetachCommandHandlerAsync(WkcDeviceInfo deviceInfo)
		{
			try
			{
				ICharacteristic? characteristic = await GetCommandCharacteristicAsync(deviceInfo);
				if (characteristic != null)
					characteristic.ValueUpdated -= CommandCharacteristic_ValueUpdated;
			}
			catch (Exception ex)
			{
				// The link may be gone already; the handler dies with the device object in that case.
				Debug.WriteLine($"The session notifications could not be detached: {ex.Message}");
			}
		}

		public byte[]? DecodeResult(WkcDeviceInfo? device, byte[]? source, bool appendNotify, bool appendValue)
		{
			if (device == null) return null;
			if (IsDeviceLegacy(device) || source == null) 
				return source;
			// Data format: 12-byte IV, AES(Data, Timestamp(microseconds from 1970/1/1)), 16-byte tag
			if (source.Length <= 36 || AES == null) return null;
			byte[] iv = source.Take(12).ToArray();
			byte[] tag = source.TakeLast(16).ToArray();
			byte[] ciphertext = source.Skip(12).SkipLast(16).ToArray();
			byte[] result = new byte[ciphertext.Length];
			using var aes = new AesGcm(AES, 16);
			try
			{
				aes.Decrypt(iv, source.Skip(12).SkipLast(16).ToArray(), tag, result);
			}
			catch (Exception ex)
			{
				Debug.WriteLine(ex.Message);
				return null;
			}
			byte[] timestamp = result.TakeLast(8).ToArray();
			byte[] data = result.SkipLast(8).ToArray();
			DateTime timestampValue = GetTimeFromBytes(timestamp);
			bool notifyPass = false, valuePass = false;
			if (appendNotify)
			{
				if (timestampValue > NotifyTimestamp) notifyPass = true;
			}
			else
				notifyPass = true;

			if (appendValue)
			{
				if (timestampValue > ValueTimestamp) valuePass = true;
			}
			else
				valuePass = true;

			if (notifyPass && valuePass)
			{
				if (appendNotify) NotifyTimestamp = timestampValue;
				if (appendValue) ValueTimestamp = timestampValue;
				return data;
			}
			else
			{
				return null;
			}
		}

		public byte[]? EncodeCommand(byte[]? source)
		{
			if (source == null || ConnectedDevice == null) return null;
			bool legacy = IsDeviceLegacy(ConnectedDevice);
			if (legacy) return source;
			if (AES == null) return null;
			using var aes = new AesGcm(AES, 16);
			byte[] iv = new byte[12];
			byte[] tag = new byte[16];
			byte[] plaintext = [.. source, .. GetTimeBytes(DateTime.Now)];
			byte[] result = new byte[plaintext.Length];
			RandomNumberGenerator.Fill(iv);
			aes.Encrypt(iv, plaintext, result, tag);
			return [.. iv, .. result, .. tag];
		}

		// For 0.3+ devices, notification format is AES(0, SHA(SHA(AES), SHA(Trust Key))), full-access and chat verification (trust-key only) share the same notification,
		// while applying for chat-only permission only uses plain-text zero notification
		public bool VerifySecurity(WkcDeviceInfo device, byte[] result, byte[]? aes = null, byte[]? trustKey = null)
		{
			if (device == null) return false;
			byte[]? decoded = DecodeResult(device, result, true, true);
			if (decoded == null) return false;
			if (CompareVersion(device.ProtocolVersion, [0, 3, 0, 0] ) < 0)
			{
				if (decoded.Length < 1) return false;
				return decoded[0] == 0;
			}
			else
			{
				if (aes == null || trustKey == null || decoded.Length < 33 || decoded[0] != 0) return false;
				byte[] hash = SHA256.HashData([.. SHA256.HashData(aes), .. SHA256.HashData(trustKey)]);
				byte[] cropped = decoded.Skip(1).Take(32).ToArray();
				return Enumerable.SequenceEqual(hash, cropped);
			}
		}

		public async Task DeleteDevice(WkcDeviceInfo deviceInfo)
		{
			if (!AllowDisconnect) return;

			// The device of an address is one instance: delete that instance from every list and forget the
			// address, so the next advertisement of the device creates a new instance.
			deviceInfo = ResolveDevice(deviceInfo);
			await DisconnectToDeviceForce(deviceInfo);
			if (ChatDevice == deviceInfo)
				ChatDevice = null;

			SavedDevices?.Remove(deviceInfo);
			ChatOnlyDevices?.Remove(deviceInfo);
			ScannedDevices.Remove(deviceInfo);
			ScanningDevices.Remove(deviceInfo);
			if (ReferenceEquals(ConnectedDevice, deviceInfo))
				ConnectedDevice = null;
			// A deleted device cannot be the chat partner any more: the page would keep showing a session
			// of an instance that no longer exists.
			if (ReferenceEquals(ChatDevice, deviceInfo))
				ChatDevice = null;

			// The key material must not survive in whoever still holds the instance (a label, an open
			// page, a stale menu): only a fresh application, which needs the device passkey, may use it again.
			deviceInfo.Key = null;
			deviceInfo.KeyType = KeyType.None;
			ForgetDevice(deviceInfo);
			SaveDevicePreference();

			Post(() => DeviceDeleted?.Invoke(this, new DeviceInfoEventArgs(deviceInfo)));
		}

		public async Task<(bool Confirmed, int Key)> ShowPairingPopupAsync(Page parent)
		{
			var pairingView = new PairingView(parent);
			await App.ShowCommonPopupAsync(parent, pairingView);
			return (pairingView.Confirmed, pairingView.Key);
		}

		public async Task ShowDeletePopupAsync(Page parent, WkcDeviceInfo deviceInfo)
		{
			var deleteView = new DeleteView(parent);
			await App.ShowCommonPopupAsync(parent, deleteView);
			if (deleteView.Confirmed) await DeleteDevice(deviceInfo);
		}

		public static string VersionToString(byte[]? version)
		{
			if (version == null || version.Length < 4)
				return AppResources.DeviceLabel_Unknown;
			string result = "";
			for (int i = 0; i < 4; i++)
				result += $"{(i == 0 ? "" : ".")}{Convert.ToString(version[i])}";
			return result;
		}

		public static int? CompareVersion(byte[]? v1, byte[]? v2)
		{
			if (v1 is null or { Length: < 4 } || v2 is null or { Length: < 4 })
				return null;
			for (int i = 2; i >= 0; i--)
			{
				if (v1[i] != v2[i])
					return (3 - i) * (v1[i] > v2[i] ? 1 : -1);
			}
			return 0;
		}

		public static Color GetBackgroundColor(WkcDeviceInfo? deviceInfo)
		{
			if (deviceInfo == null) return Colors.Transparent;
			byte[] calculatedColorBytes = Array.Empty<byte>();
			if (deviceInfo.BackgroundColor == null || deviceInfo.BackgroundColor.Length < 3)
			{
				if (deviceInfo.Address != null)
				{
					calculatedColorBytes = SHA256.HashData(deviceInfo.Address).Take(3).ToArray();
				}
			}
			else calculatedColorBytes = deviceInfo.BackgroundColor.Take(3).ToArray();

			if (calculatedColorBytes.Length >= 3)
			{
				return new Color(calculatedColorBytes[0], calculatedColorBytes[1], calculatedColorBytes[2]);
			}
			else return Colors.Transparent;
		}
	}
}
