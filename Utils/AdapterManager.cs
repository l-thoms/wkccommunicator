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

namespace WkcCommunicator.Utils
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
		private WkcDeviceInfo? _connectedDevice;
		ConcurrentQueue<TaskCompletionSource<bool>> RequestTcs { get; set; } = new ConcurrentQueue<TaskCompletionSource<bool>>();
		public bool AllowDisconnect { get; set; } = true;
		private List<Border> RegisteredGroups { get; set; } = new List<Border>();
		private List<TableItemControl> RegisteredControls { get; set; } = new List<TableItemControl>();
		public byte[]? AES { get; set; }
		public DateTime NotifyTimestamp{ get; set; }
		public DateTime ValueTimestamp{ get; set; }

		public event DeviceInfoEventHandler? Connected;
		public event DeviceInfoEventHandler? Disconnected;
		public event DeviceInfoEventHandler? ConnectFailed;
		public event DeviceInfoEventHandler? DeviceDiscovered;
		public event DeviceInfoEventHandler? DeviceUndiscovered;
		public event DeviceInfoEventHandler? DeviceDeleted;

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
						Disconnected?.Invoke(this, new DeviceInfoEventArgs(previous));
					if (value != null)
						Connected?.Invoke(this, new DeviceInfoEventArgs(value));
				});

				if (value == null)
					return;

				Task.Run(async () =>
				{
					ICharacteristic? characteristic = await GetCommandCharacteristicAsync(value);
					if (characteristic != null)
						characteristic.ValueUpdated += CommandCharacteristic_ValueUpdated;
				});
			}
		}

		private async void CommandCharacteristic_ValueUpdated(object? sender, Plugin.BLE.Abstractions.EventArgs.CharacteristicUpdatedEventArgs e)
		{
			string itemName;
			byte[]? result = DecodeResult(ConnectedDevice, e.Characteristic.Value, true, false);
			if (result == null || result.Length < 1 || result[0] != 0x10) return;
			itemName = Encoding.UTF8.GetString(result.Skip(1).ToArray());
			foreach (var control in RegisteredControls)
				if (control.Name == itemName)
				{
					await control.UpdateAsync();
				}
		}

		private void ClearControl()
		{
			foreach (var control in RegisteredControls)
				control.DisconnectHandlers();
			RegisteredControls.Clear();
			foreach (var group in RegisteredGroups)
				group.DisconnectHandlers();
			RegisteredGroups.Clear();
		}

		/// <summary>
		/// Drops the state that belonged to a UI which no longer exists (see <see cref="Current"/>):
		/// the pending requests, which would otherwise block every later request, and the controls the
		/// old page registered for update notifications.
		/// </summary>
		internal void ResetUiState()
		{
			ClearRequest();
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
			return AddressToString(address1) == AddressToString(address2);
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

		private static async Task<ICharacteristic?> GetKnownCharacteristicAsync(IDevice? physicalDevice, ushort knownServiceId, ushort knownCharacteristicId)
		{
			if (physicalDevice == null)
				return null;
			try
			{
				var services = await physicalDevice.GetServicesAsync();
				foreach (var s in services)
				{
					var serviceId = s.Id.ToByteArray();
					if (serviceId[1] != knownServiceId / 256 || serviceId[0] != knownServiceId % 256) continue;
					var characteristics = await s.GetCharacteristicsAsync();
					foreach (var c in characteristics)
					{
						if (!c.CanRead || !c.CanWrite || !c.CanUpdate) continue;
						if (c.Uuid.Substring(4, 4) != knownCharacteristicId.ToString("x04")) continue;
						return c;
					}
				}
				return null;
			}
			catch { return null; }
		}

		private static async Task<ICharacteristic?> GetKnownCharacteristicAsync(WkcDeviceInfo? device, ushort knownServiceId, ushort knownCharacteristicId)
		{
			if (device == null) return null;
			var adapter = Plugin.BLE.CrossBluetoothLE.Current.Adapter;
			IDevice? physicalDevice = GetPhysicalDevice(device);
			return await GetKnownCharacteristicAsync(physicalDevice, knownServiceId, knownCharacteristicId);
		}

		public static async Task<ICharacteristic?> GetSecurityCharacteristicAsync(WkcDeviceInfo? device) =>
			await GetKnownCharacteristicAsync(device, 0xA000, 0xA001);
		public static async Task<ICharacteristic?> GetSecurityCharacteristicAsync(IDevice? device) =>
			await GetKnownCharacteristicAsync(device, 0xA000, 0xA001);

		public static async Task<ICharacteristic?> GetCommandCharacteristicAsync(WkcDeviceInfo? device)
			=> await GetKnownCharacteristicAsync(device, 0xA000, 0xA002);
		public static async Task<ICharacteristic?> GetCommandCharacteristicAsync(IDevice? device)
			=> await GetKnownCharacteristicAsync(device, 0xA000, 0xA002);

		public static async Task<ICharacteristic?> GetChatCharacteristicAsync(WkcDeviceInfo? device)
			=> await GetKnownCharacteristicAsync(device, 0xA000, 0xA003);
		public static async Task<ICharacteristic?> GetChatCharacteristicAsync(IDevice? device)
			=> await GetKnownCharacteristicAsync(device, 0xA000, 0xA003);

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

		public static bool IsDeviceLegacy(WkcDeviceInfo ?device)
		{
			if (device == null) return false;
			return device.ProtocolVersion == null || device.ProtocolVersion[0] == 0 && device.ProtocolVersion[1] <= 1;
		}

		private AdapterManager()
		{
			string devicesPreference = Preferences.Get("SavedDevices", "[]");
			Debug.WriteLine(devicesPreference);
			SavedDevices = JsonConvert.DeserializeObject<List<WkcDeviceInfo>>(devicesPreference);
			if (SavedDevices == null) SavedDevices = new List<WkcDeviceInfo>();

			// Every address is one instance: an older preference file may still hold the same address twice,
			// and those entries are collapsed here so the rest of the code can rely on that invariant.
			var registeredAddresses = new HashSet<string>(StringComparer.Ordinal);
			for (int i = SavedDevices.Count - 1; i >= 0; i--)
			{
				WkcDeviceInfo saved = SavedDevices[i];
				string key = AddressToString(saved.Address);
				if (!registeredAddresses.Add(key))
				{
					Debug.WriteLine($"Duplicate saved device {key} removed");
					SavedDevices.RemoveAt(i);
					continue;
				}

				DevicesByAddress[key] = saved;
			}

			// Saved devices keep their background images; register them before any card asks for one.
			SyncBackgroundImages();

			// The manager owns the adapter events; pages only listen to the manager.
			AttachAdapter();
		}

		public void SaveDevicePreference()
		{
			string saved = JsonConvert.SerializeObject(SavedDevices);
			Preferences.Set("SavedDevices", saved);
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
					images.Remove(hash);
			}
		}

		public async Task<bool> RequestQueue()
		{
			TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
			RequestTcs.Enqueue(tcs);
			if(RequestTcs.Count > 1)
				return await tcs.Task;
			return true;
		}

		private void ClearRequest()
		{
			while (RequestTcs.Count > 0)
			{
				TaskCompletionSource<bool>? dequeue = null;
				RequestTcs.TryDequeue(out dequeue);
				if (dequeue != null) dequeue.TrySetResult(false);
				Debug.WriteLine($"Remove Tcs: {RequestTcs.Count}");
			}
			ClearControl();
		}

		public void ReleaseQueue()
		{
			if (RequestTcs.Count > 0)
			{
				TaskCompletionSource<bool>? dequeue, peek = null;
				RequestTcs.TryDequeue(out dequeue);
				RequestTcs.TryPeek(out peek);
				if (peek != null) peek.SetResult(true);
			}
		}

		public async Task<byte[]?> SendCustomCommandAsync(byte[]? command)
		{
			if (ConnectedDevice == null) return null;
			var commandCharacteristic = await GetCommandCharacteristicAsync(ConnectedDevice);
			if (commandCharacteristic != null && command != null)
			{
				try
				{
					byte[]? commandEncoded = EncodeCommand(command);
					if (commandEncoded == null) return null;
					await commandCharacteristic.WriteAsync(commandEncoded);
					var result = DecodeResult(ConnectedDevice, commandCharacteristic.Value, false, true);
					return result;
				}
				catch
				{
					return null;
				}
			}
			else return null;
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
				JsonNode? groupNameNode = group["name"];
				JsonNode? groupDisplayNameNode = group["display_name"];
				string groupName, groupDisplayName;
				if (groupNameNode == null || groupNameNode.GetValueKind() != JsonValueKind.String)
				{
					if (IsDeviceLegacy(ConnectedDevice))
					{
						groupName = AppResources.Table_UnnamedGroup;
						groupDisplayName = groupName;
					}
					else continue;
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
				JsonNode? itemsNode = group["items"];
				JsonArray itemsArray;
				if (itemsNode != null && itemsNode.GetValueKind() == JsonValueKind.Array)
					itemsArray = itemsNode.AsArray();
				else
				{
					result.Add(new TableGroup() { Name = groupName, DisplayName = groupDisplayName, Items = null });
					continue;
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

				result.Add(new TableGroup() { Name = groupName, DisplayName = groupDisplayName, Items = items.ToArray() });
			}
			return result.ToArray();
		}

		public void InsetTableToLayout(TableGroup[]? groups, Layout layout, TableGroupType type)
		{
			if (groups == null) return;
			foreach (var group in groups)
			{
				Border groupBorder = new Border()
				{
					Margin = new Thickness(24, 0),
					Padding = new Thickness(12),
					StrokeThickness = 0,
					StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle()
					{
						CornerRadius = 12
					}
				};
				if (Application.Current != null)
					groupBorder.SetAppTheme(VisualElement.BackgroundColorProperty, Application.Current.Resources["SurfaceContainerLight"],
					Application.Current.Resources["SurfaceContainerDark"]);

				VerticalStackLayout groupLayout = new VerticalStackLayout()
				{
					Spacing = 12
				};
				Label groupTitle = new Label()
				{
					FontSize = Convert.ToDouble(new FontSizeConverter().ConvertFromString("Medium")),
					FontAttributes = FontAttributes.Bold,
					Text = group.DisplayName ?? Resources.AppResources.Table_UnnamedGroup
				};
				if (Application.Current != null)
					groupTitle.SetAppTheme(Label.TextColorProperty, Application.Current.Resources["Primary"], Application.Current.Resources["PrimaryDark"]);
				groupLayout.Add(groupTitle);
				if (group.Items != null)
					foreach (var item in group.Items)
					{
						if (item == null) continue;
						TableItemControl control = new TableItemControl(this, item, type);
						if (control.Name != null)
						{
							RegisteredControls.Add(control);
							groupLayout.Add(control);
						}
						else
						{
							control.DisconnectHandlers();
						}
					}
				groupBorder.Content = groupLayout;
				RegisteredGroups.Add(groupBorder);
				layout.Add(groupBorder);
			}
		}

		public async Task DisconnectToDeviceForce(WkcDeviceInfo? deviceInfo, bool connectionLost = false, bool requestQueue = true)
		{
			// Work on the instance of that address when it is a known device (a stale copy compares unequal).
			if (deviceInfo != null && TryGetDevice(deviceInfo.Address, out WkcDeviceInfo? known) && known != null)
				deviceInfo = known;

			if (requestQueue && !await RequestQueue()) return;
			try
			{
				if (deviceInfo == null || !AllowDisconnect)
				{
					return;
				}
				var adapter = Plugin.BLE.CrossBluetoothLE.Current.Adapter;
				var physicalDevice = GetPhysicalDevice(deviceInfo);
				if (physicalDevice == null)
				{
					ConnectedDevice = null;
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
				ClearRequest();
				NotifyTimestamp = InitTime();
				ValueTimestamp = InitTime();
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

		public bool VerifySecurity(WkcDeviceInfo device, byte[] result)
		{
			if (device == null) return false;
			byte[]? decoded = DecodeResult(device, result, true, true);
			if (decoded == null || decoded.Length < 1) return false;
			return decoded[0] == 0;
		}

		public async Task DeleteDevice(WkcDeviceInfo deviceInfo)
		{
			if (!AllowDisconnect) return;

			// The device of an address is one instance: delete that instance from every list and forget the
			// address, so the next advertisement of the device creates a new instance.
			deviceInfo = ResolveDevice(deviceInfo);
			await DisconnectToDeviceForce(deviceInfo);

			SavedDevices?.Remove(deviceInfo);
			ChatOnlyDevices?.Remove(deviceInfo);
			ScannedDevices.Remove(deviceInfo);
			ScanningDevices.Remove(deviceInfo);
			if (ReferenceEquals(ConnectedDevice, deviceInfo))
				ConnectedDevice = null;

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
					return (i + 1) * (v1[i] > v2[i] ? -1 : 0);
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
