using Android.App;
using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Views;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Maui.Devices;
using Plugin.BLE.Abstractions;
using Plugin.BLE.Abstractions.Contracts;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using WkcCommunicator.Utils;
using WkcCommunicator.Controls;
using WkcCommunicator.Types;

namespace WkcCommunicator
{
	public partial class MainPage : ContentPage
	{
		// 0x3b1e stands for 'WKC' (22*26^2+10*26+2=15134=0x3b1e)
		readonly byte[] WKC_APPEARANCE = { 0x1e, 0x3b };

		// The page of the activity that is running. Android can destroy and recreate the activity while
		// the process keeps running, which builds a new MainPage; that page takes over the process wide
		// manager (see AdapterManager.Current) and stops the previous page from acting on the UI that
		// no longer exists.
		private static MainPage? s_current;

		public MainPage()
		{
			InitializeComponent();
			var manager = AdapterManager.Current;


			s_current?.DetachHandlers();
			s_current = this;
			manager.ResetUiState();

			WeakReferenceMessenger.Default.Register<object, string>(this, "DeviceInfoUpdateRequest", (_, _) => ListSavedDevices());
			var ble = Plugin.BLE.CrossBluetoothLE.Current;
			var adapter = ble.Adapter;
			adapter.DeviceDiscovered += Adapter_DeviceDiscovered;
			adapter.DeviceAdvertised += Adapter_DeviceAdvertised;
			adapter.DeviceDisconnected += Adapter_DeviceDisconnected;
			adapter.ScanTimeoutElapsed += Adapter_ScanTimeoutElapsed;
			adapter.DeviceConnectionLost += Adapter_DeviceConnectionLost;
			manager.ConnectedDeviceChanged += Manager_ConnectedDeviceChanged;
			manager.DeviceDeleted += Manager_DeviceDeleted;
			NavigatedTo += MainPage_NavigatedTo;
		}

		/// <summary>
		/// Stops this page from listening to the process wide events (Bluetooth adapter and manager).
		/// Used when a recreated activity builds a new MainPage: the old page would otherwise keep
		/// updating the views of a UI that no longer exists, and keep answering requests meant for the
		/// page that is on screen.
		/// </summary>
		private void DetachHandlers()
		{
			var adapter = Plugin.BLE.CrossBluetoothLE.Current.Adapter;
			var manager = AdapterManager.Current;
			adapter.DeviceDiscovered -= Adapter_DeviceDiscovered;
			adapter.DeviceAdvertised -= Adapter_DeviceAdvertised;
			adapter.DeviceDisconnected -= Adapter_DeviceDisconnected;
			adapter.ScanTimeoutElapsed -= Adapter_ScanTimeoutElapsed;
			adapter.DeviceConnectionLost -= Adapter_DeviceConnectionLost;
			manager.ConnectedDeviceChanged -= Manager_ConnectedDeviceChanged;
			manager.DeviceDeleted -= Manager_DeviceDeleted;
			NavigatedTo -= MainPage_NavigatedTo;
			WeakReferenceMessenger.Default.UnregisterAll(this);
		}

		private void ListSavedDevices()
		{
			var manager = AdapterManager.Current;
			if (manager.SavedDevices == null) throw new NullReferenceException("SavedDevice is null");
			// Remove label
			for (int i = MyDeviceLayout.Count - 1; i >= 0; i--)
			{
				if (MyDeviceLayout[i].GetType() != typeof(DeviceLabel)) MyDeviceLayout.RemoveAt(i);
				bool isValid = false;
				var deviceLabel = (DeviceLabel)MyDeviceLayout[i];
				foreach(var device in manager.SavedDevices)
				{
					if(AdapterManager.CompareAddress(device, deviceLabel.DeviceInfo))
					{
						isValid = true;
						if (AdapterManager.CompareAddress(manager.ConnectedDevice, deviceLabel.DeviceInfo))
						{
							deviceLabel.DeviceInfo = manager.ConnectedDevice;
							deviceLabel.Update();
						}
						// The connection belongs to the process wide manager and outlives this page (see
						// AdapterManager.Current). When the app re-creates its UI no "connected device
						// changed" event is raised, so the row takes its state from the manager here.
						deviceLabel.IsConnected = AdapterManager.CompareAddress(manager.ConnectedDevice, deviceLabel.DeviceInfo);
						break;
					}
				}
				if (!isValid)
				{
					var child = MyDeviceLayout[i];
					MyDeviceLayout.RemoveAt(i);
					child.DisconnectHandlers();
				}
			}
			// Add label not listed
			foreach(var device in manager.SavedDevices)
			{
				bool isDeviceListed = false;
				foreach(var control in MyDeviceLayout)
				{
					var deviceLabel = control as DeviceLabel;
					if (deviceLabel == null) continue;
					if(AdapterManager.CompareAddress(deviceLabel.DeviceInfo ,device))
					{
						isDeviceListed = true;
						break;
					}
				}
				if(!isDeviceListed)
				{
					var deviceLabel = CreateDeviceLabel(device);
					deviceLabel.IsSaved = true;
					MyDeviceLayout.Add(deviceLabel);
				}
			}
		}

		private void ResetSignal()
		{
			foreach(var control in MyDeviceLayout)
			{
				var deviceLabel = control as DeviceLabel;
				if (deviceLabel == null) continue;
				if (deviceLabel.DeviceInfo != null)
				{
					deviceLabel.DeviceInfo.Signal = -1;
					deviceLabel.Update();
				}
			}
		}
		private void Manager_ConnectedDeviceChanged(object? sender, EventArgs e)
		{
			var manager = AdapterManager.Current;
			foreach (var saved in MyDeviceLayout)
			{
				var deviceLabel = saved as DeviceLabel;
				if (deviceLabel == null) continue;
					deviceLabel.IsConnected = 
						AdapterManager.CompareAddress(deviceLabel.DeviceInfo, manager.ConnectedDevice);
			}
		}

		private async Task ScanAsync()
		{
			var manager = AdapterManager.Current;
			bool isPermissionGranted = await AdapterManager.CheckPermissionAsync();
			using var source = new CancellationTokenSource();
			if (!isPermissionGranted)
			{ 
				await Toast.Make(AppResources.MainPage_PermissionNotEnabled).Show(source.Token);
				return;
			}

			var ble = Plugin.BLE.CrossBluetoothLE.Current;
			var adapter = ble.Adapter;
			if (adapter.IsScanning) await adapter.StopScanningForDevicesAsync();
			foreach (var scanned in manager.ScannedDevices)
				scanned.Appended = false;
			foreach (var saved in manager.SavedOrChatOnlyDevices)
				saved.Appended = false;
			manager.ScanningDevices.Clear();
			manager.NonConnectableDevices.Clear();
			try
			{
				adapter.ScanMode = ScanMode.Balanced;
				await adapter.StartScanningForDevicesAsync();
				Debug.WriteLine("Scanning...");
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Scan failed, reason: {ex.Message}");
			}
		}

		// Main and Additional(headless) MFG data should be parsed twice
		private void ParseMfgData(byte[]? data, WkcDeviceInfo deviceInfo, bool headless = false)
		{
			int startPos = headless ? 2 : 6;
			if (data == null || data.Length < startPos)
				return;
			if (!headless)
			{
				deviceInfo.ProtocolVersion = new byte[4];
				for (int v = 0; v < 4; v++)
					deviceInfo.ProtocolVersion[v] = data[v + 2];
			}

			// Parse remaining data
			if (data.Length > startPos)
			{
				WkcDeviceInfo parsed = new WkcDeviceInfo();

				List<byte>? readMinimalSupportedVersion = null;
				List<byte>? readBackgroundColor = null;

				int readPos = startPos;
				while (readPos < data.Length && data[readPos] != 0 && readPos + data[readPos] + 1 <= data.Length)
				{
					if (data[readPos] == 1)
					{
						// A block with the length byte 1 carries the field id without any data, for example
						// "the device has no custom background colour".
						byte emptyFieldId = data[readPos + 1];
						if (emptyFieldId == 6)
							readBackgroundColor ??= new List<byte>();
						readPos += 2;
						continue;
					}
					byte[] readDataRaw = data.Skip(readPos + 2).Take(data[readPos] - 1).ToArray();
					string readData = Encoding.UTF8.GetString(readDataRaw);
					switch (data[readPos + 1])
					{
						case 0: parsed.Owner = (parsed.Owner ?? "") + readData; break;
						case 1: parsed.Character = (parsed.Character ?? "") + readData; break;
						case 2: parsed.Manufacturer = (parsed.Manufacturer ?? "") + readData; break;
						case 3: parsed.Model = (parsed.Model ?? "") + readData; break;
						case 4: parsed.PersonalSignature = (parsed.PersonalSignature ?? "") + readData; break;
						case 5:
							readMinimalSupportedVersion ??= new List<byte>();
							readMinimalSupportedVersion.AddRange(readDataRaw);
							break;
						case 6:
							readBackgroundColor ??= new List<byte>();
							readBackgroundColor.AddRange(readDataRaw);
							break;
						case 7: parsed.BackgroundImageUrl = (parsed.BackgroundImageUrl ?? "") + readData; break;
						case 8: parsed.ChatStatus ??= (ChatStatus)(readData.Length == 0 ? 0 : readData[0]); break;
					}
					readPos += data[readPos] + 1;
				}

				if (readMinimalSupportedVersion is { Count: < 4 }) readMinimalSupportedVersion.Clear();

				deviceInfo.Owner = parsed.Owner ?? deviceInfo.Owner;
				deviceInfo.Character = parsed.Character ?? deviceInfo.Character;
				deviceInfo.Manufacturer = parsed.Manufacturer ?? deviceInfo.Manufacturer;
				deviceInfo.Model = parsed.Model ?? deviceInfo.Model;
				deviceInfo.PersonalSignature = parsed.PersonalSignature ?? deviceInfo.PersonalSignature;
				// A packet that does not carry these blocks must not erase what an earlier packet
				// (or the saved device) already provided: only a complete block replaces the value.
				if (readMinimalSupportedVersion is { Count: >= 4 })
					deviceInfo.MinimalSupportedVersion = readMinimalSupportedVersion.ToArray();
				// The background colour block is tri state: three or more bytes define a colour, a present
				// but shorter block means the device removed its custom colour (so the stored one is reset),
				// and an absent block keeps whatever was saved before.
				if (readBackgroundColor != null)
					deviceInfo.BackgroundColor = readBackgroundColor.Count >= 3 ? readBackgroundColor.ToArray() : Array.Empty<byte>();
				deviceInfo.BackgroundImageUrl = parsed.BackgroundImageUrl ?? deviceInfo.BackgroundImageUrl;
			}
		}

		// Main and Additional MFG data should be concated separatedly
		private byte[] ConcatMfgData(byte[]?[] dataArray)
		{
			bool firstReached = false;
			List<byte> mfgDataConcat = new List<byte>();
			foreach (var data in dataArray)
			{
				if (data == null) continue;
				else
				{
					if (!firstReached)
					{
						firstReached = true;
						mfgDataConcat.AddRange(data);
					}
					else if (data.Length >= 2)
					{
						mfgDataConcat.AddRange(data.Skip(2));
					}
				}
			}
			return mfgDataConcat.ToArray();
		}

		// Only receive non-connectable data
		private void Adapter_DeviceAdvertised(object? sender, Plugin.BLE.Abstractions.EventArgs.DeviceEventArgs e)
		{
			var manager = AdapterManager.Current;
			var ble = Plugin.BLE.CrossBluetoothLE.Current;
			var adapter = ble.Adapter;
			var device = e.Device;

			if (device.IsConnectable) return;
			NonConnectableDeviceInfo nonConnectableDevice = new NonConnectableDeviceInfo();
			nonConnectableDevice.Address = device.Id.ToByteArray().TakeLast(6).ToArray();
			List<byte[]?> mfgData = new List<byte[]?>();

			foreach (var adv in device.AdvertisementRecords)
			{
				if (adv.Type == AdvertisementRecordType.ManufacturerSpecificData)
				{
					mfgData.Add(adv.Data);
				}
			}
			nonConnectableDevice.MfgData = ConcatMfgData(mfgData.ToArray());

			// Check scanned devices
			bool isScanned = false;
			foreach (var saved in manager.SavedOrChatOnlyDevices)
			{
				if (AdapterManager.CompareAddress(saved.Address, nonConnectableDevice.Address))
				{
					if (!saved.Appended)
					{
						ParseMfgData(nonConnectableDevice.MfgData, saved, true);
						saved.Appended = true;
						manager.SaveDevicePreference();
					}
					isScanned = true;
					break;
				}
			}
			if (!isScanned)
			{
				foreach (var scanned in manager.ScannedDevices)
				{
					if (AdapterManager.CompareAddress(nonConnectableDevice.Address, scanned.Address))
					{
						if (!scanned.Appended)
						{
							ParseMfgData(nonConnectableDevice.MfgData, scanned, true);
							scanned.Appended = true;
						}
						isScanned = true;
						break;
					}
				}
			}
			if (!isScanned)
				manager.NonConnectableDevices.Add(nonConnectableDevice);
		}

		// Ensure each device only has one info
		private void UpdateUiFromDevice(WkcDeviceInfo deviceInfo)
		{
			var manager = AdapterManager.Current;
			// Update UI
			bool isDeviceSaved = false;
			DeviceLabel? deviceLabel = null;
			foreach (var saved in manager.SavedOrChatOnlyDevices)
				if (AdapterManager.CompareAddress(saved, deviceInfo))
				{
					isDeviceSaved = true;
					break;
				}
			if (isDeviceSaved)
			{
				foreach (var saved in MyDeviceLayout)
				{
					var savedLabel = saved as DeviceLabel;
					if (savedLabel == null) continue;
					if (AdapterManager.CompareAddress(savedLabel.DeviceInfo, deviceInfo))
					{
						deviceLabel = savedLabel;
						break;
					}
				}
			}
			else
			{
				bool isDeviceListed = false;
				foreach (var nearby in NearbyDeviceLayout)
				{
					var nearbyLabel = nearby as DeviceLabel;
					if (nearbyLabel == null) continue;
					if (AdapterManager.CompareAddress(nearbyLabel.DeviceInfo, deviceInfo))
					{
						deviceLabel = nearbyLabel;
						isDeviceListed = true;
						break;
					}
				}
				if (!isDeviceListed)
				{
					deviceLabel = CreateDeviceLabel(deviceInfo);
					NearbyDeviceLayout.Add(deviceLabel);
				}
			}
			deviceLabel?.Update();
		}

		private async void Adapter_DeviceDiscovered(object? sender, Plugin.BLE.Abstractions.EventArgs.DeviceEventArgs e)
		{
			var manager = AdapterManager.Current;
			var ble = Plugin.BLE.CrossBluetoothLE.Current;
			var adapter = ble.Adapter;
			bool isDeviceSkipped = true;

			var device = e.Device;
			byte[] deviceAddress = device.Id.ToByteArray().TakeLast(6).ToArray();
			WkcDeviceInfo deviceInfo = new WkcDeviceInfo();
			bool isDeviceScanned = false;
			bool isDeviceSaved = false;
			List<byte[]?> mfgData = new List<byte[]?>();
			foreach (var saved in manager.SavedOrChatOnlyDevices)
			{
				if (AdapterManager.CompareAddress(saved.Address, deviceAddress))
				{
					deviceInfo = saved;
					isDeviceScanned = true;
					isDeviceSaved = true;
					break;
				}
			}
			if (!isDeviceScanned)
			{
				foreach (var scanned in manager.ScannedDevices)
				{
					if (AdapterManager.CompareAddress(scanned.Address, deviceAddress))
					{
						deviceInfo = scanned;
						isDeviceScanned = true;
						break;
					}
				}
			}
			foreach (var adv in device.AdvertisementRecords)
			{
				// Filter devices by appearance
				if (adv.Type == AdvertisementRecordType.Appearance)
				{
					if (adv.Data.SequenceEqual(WKC_APPEARANCE))
						isDeviceSkipped = false;
				}
				if (adv.Type == AdvertisementRecordType.ManufacturerSpecificData)
					mfgData.Add(adv.Data);
			}

			if (isDeviceSkipped)
				return;

			ParseMfgData(ConcatMfgData(mfgData.ToArray()), deviceInfo);
			for (int i = 0; i < manager.NonConnectableDevices.Count; i++)
			{
				if (AdapterManager.CompareAddress(manager.NonConnectableDevices[i].Address, deviceInfo.Address))
				{
					if (!deviceInfo.Appended)
					{
						ParseMfgData(manager.NonConnectableDevices[i].MfgData, deviceInfo, true);
						deviceInfo.Appended = true;
					}
					Debug.WriteLine($"Scanned {deviceInfo.Name} with additional blocks");
					manager.NonConnectableDevices.RemoveAt(i--);
				}
			}

			deviceInfo.Name = device.Name;
			int signal = device.Rssi + 120;
			if (signal > 100) signal = 100;
			deviceInfo.Signal = signal;
			manager.ScanningDevices.Add(deviceInfo);
			if (!isDeviceScanned)
			{
				deviceInfo.Address = deviceAddress;
				manager.ScannedDevices.Add(deviceInfo);
			}
			if (isDeviceSaved) manager.SaveDevicePreference();
			UpdateUiFromDevice(deviceInfo);
		}

		private async void Adapter_DeviceDisconnected(object? sender, Plugin.BLE.Abstractions.EventArgs.DeviceEventArgs e)
		{
			var manager = AdapterManager.Current;
			Debug.WriteLine("Device disconnected");
			if (AdapterManager.GetPhysicalDevice(manager.ConnectedDevice) == null && manager.ConnectedDevice != null)
			{
				foreach (var control in MyDeviceLayout)
				{
					var deviceLabel = control as DeviceLabel;
					if (deviceLabel == null) continue;
					if (AdapterManager.CompareAddress(deviceLabel.DeviceInfo, manager.ConnectedDevice))
					{
						if(deviceLabel.DeviceInfo != null)
							deviceLabel.DeviceInfo.Signal = -1;
						deviceLabel.IsConnected = false;
						break;
					}
				}
				manager.ConnectedDevice = null;
			}
			await ScanAsync();
		}

		private void Adapter_DeviceConnectionLost(object? sender, Plugin.BLE.Abstractions.EventArgs.DeviceErrorEventArgs e)
		{
			var manager = AdapterManager.Current;
			Debug.WriteLine("Connection lost");
			if (manager.ConnectedDevice != null)
			{
				Dispatcher.Dispatch(async () =>
				{
					await manager.DisconnectToDeviceForce(manager.ConnectedDevice, true);
				});
			}
		}

		private async void Manager_DeviceDeleted(object? sender, EventArgs e)
		{
			ListSavedDevices();
			await ScanAsync();
		}

		private DeviceLabel CreateDeviceLabel(WkcDeviceInfo deviceInfo)
		{
			var manager = AdapterManager.Current;
			DeviceLabel deviceLabel = new DeviceLabel(deviceInfo);
			// Rows built for an already connected device (for example after the app re-created its UI)
			// have to show that connection instead of waiting for a "connected device changed" event.
			deviceLabel.IsConnected = AdapterManager.CompareAddress(manager.ConnectedDevice, deviceInfo);
			deviceLabel.Selected += async (s, e) =>
			{
				MyDeviceLayout.InputTransparent = NearbyDeviceLayout.InputTransparent = true;
				await ConnectDeviceByLabel(deviceLabel);
				MyDeviceLayout.InputTransparent = NearbyDeviceLayout.InputTransparent = false;
			};
			deviceLabel.DeviceDelete += async (s, e) =>
				await manager.ShowDeletePopupAsync(this, deviceInfo);
			deviceLabel.Disconnect += async (s, e) =>
				await manager.DisconnectToDeviceForce(deviceInfo);
			deviceLabel.Reauthorize += async (s, e) =>
			{
				MyDeviceLayout.InputTransparent = NearbyDeviceLayout.InputTransparent = true;
				await ConnectDeviceByLabel(deviceLabel, true);
				MyDeviceLayout.InputTransparent = NearbyDeviceLayout.InputTransparent = false;
			};
			return deviceLabel;
		}

		private Guid AddressToGuid(byte[]? address)
		{
			byte[] addressFilled = Enumerable.Repeat<byte>(0, 16).ToArray();
			if (address != null)
			{
				int startIndex = 16 - address.Length;
				for (int i = 0; i < address.Length; i++)
					addressFilled[i + startIndex] = address[i];
			}
			return new Guid(addressFilled);
		}

		private async Task SyncTime(WkcDeviceInfo device)
		{
			var characteristic = await AdapterManager.GetCommandCharacteristicAsync(device);
			if (characteristic == null) return;
			try
			{
				DateTime dateTime = DateTime.Now;
				await characteristic.WriteAsync(new byte[] { (byte)CommandType.TimeSync,
					(byte)(dateTime.Year - 2000), (byte)dateTime.Month, (byte)dateTime.Day,
					(byte)dateTime.Hour, (byte)dateTime.Minute, (byte)dateTime.Second
					});
			}
			catch{; }
		}

		private async Task<(byte[]? Result, byte[]? AES, DateTime Timestamp)> GenerateVerifyMessageAsync(DeviceLabel deviceLabel, WkcDeviceInfo? savedDevice, bool reauthorize, byte[] publicKey)
		{
			var manager = AdapterManager.Current;
			var deviceInfo = deviceLabel.DeviceInfo;
			if (deviceInfo == null)
				return (null, null, DateTime.Now);
			List<byte> verifyMessage = new List<byte>();
			DateTime timestamp;
			byte[] aes = new byte[32];
			RandomNumberGenerator.Fill(aes);
			bool legacy = AdapterManager.IsDeviceLegacy(deviceInfo);
			if (savedDevice == null || reauthorize)
			{
				var pairingResult = await manager.ShowPairingPopupAsync(this);
				if (!pairingResult.Confirmed)
					return (null, null, DateTime.Now);
				timestamp = DateTime.Now;
				verifyMessage.Add(0);
				byte[] randomSequence = new byte[16];
				RandomNumberGenerator.Fill(randomSequence);
				deviceInfo.Key = randomSequence;
				if (legacy)
				{
					verifyMessage.AddRange(BitConverter.GetBytes(pairingResult.Key));
					verifyMessage.AddRange(randomSequence);
				}
				else // RSA(0x00, SHA(SHA(Public Key), SHA(Pairing Code)), Trust Key, Temporary AES, Timestamp)
				{
					byte[] hash = SHA256.HashData([
						.. SHA256.HashData(publicKey), 
						.. SHA256.HashData(BitConverter.GetBytes(pairingResult.Key))]);
					verifyMessage.AddRange(hash);
					verifyMessage.AddRange(randomSequence);
					verifyMessage.AddRange(aes);
					verifyMessage.AddRange(AdapterManager.GetTimeBytes(timestamp));
				}
			}
			else
			{
				if (savedDevice == null || savedDevice.Key == null)
					return (null, null, DateTime.Now);
				verifyMessage.Add(1);
				timestamp = DateTime.Now;
				if (legacy)
				{
					verifyMessage.AddRange(savedDevice.Key);
				}
				else // RSA(0x01, SHA(SHA(Public Key), SHA(Trust Key)), Temporary AES, Timestamp)
				{
					byte[] hash = SHA256.HashData([
						.. SHA256.HashData(publicKey), 
						.. SHA256.HashData(savedDevice.Key)]);
					verifyMessage.AddRange(hash);
					verifyMessage.AddRange(aes);
					verifyMessage.AddRange(AdapterManager.GetTimeBytes(timestamp));
				}
			}

			return (verifyMessage.ToArray(), aes, timestamp);
		}

		private async Task ConnectDeviceByLabel(DeviceLabel deviceLabel, bool reauthorize = false)
		{
			var manager = AdapterManager.Current;
			if (!await manager.RequestQueue()) return;
			try
			{
				using var rsaService = RSA.Create();
				using var source = new CancellationTokenSource();
				if (deviceLabel == null) return;
				if (deviceLabel.DeviceInfo == null) return;
				if (AdapterManager.GetPhysicalDevice(deviceLabel.DeviceInfo) != null) return;
				var adapter = Plugin.BLE.CrossBluetoothLE.Current.Adapter;
				async Task DisconnectNotify(string? notification)
				{
					await manager.DisconnectToDeviceForce(deviceLabel.DeviceInfo, requestQueue: false);
					if (notification != null)
					{
						using var source = new CancellationTokenSource();
						await Toast.Make(notification).Show(source.Token);
					}
				}
				// Disconnect pervious device
				if (manager.ConnectedDevice != null)
				{
					await manager.DisconnectToDeviceForce(manager.ConnectedDevice, requestQueue: false);
					if (!await manager.RequestQueue()) return;
					manager.ConnectedDevice = null;
				}

				// Check if the device is saved
				WkcDeviceInfo? savedDevice = null;
				if (manager.SavedDevices == null)
				{
					await DisconnectNotify(AppResources.MainPage_FailedToReadVerificationData);
					return;
				}
				else
				{
					foreach (var d in manager.SavedDevices)
					{
						if (AdapterManager.CompareAddress(d, deviceLabel.DeviceInfo))
						{
							savedDevice = d;
							break;
						}
					}
				}

				// Connect to the device first
				IDevice currentDevice;
				byte[]? publicKey = null;
				ICharacteristic? securityCharacteristic;
				try
				{
					currentDevice = await adapter.ConnectToKnownDeviceAsync(AddressToGuid(deviceLabel.DeviceInfo.Address));
					await currentDevice.RequestMtuAsync(240);
					// Grab public key
					securityCharacteristic = await AdapterManager.GetSecurityCharacteristicAsync(currentDevice);
					if (securityCharacteristic == null)
					{
						await DisconnectNotify(AppResources.MainPage_FailedToReadCharacteristicsForVerification);
						return;
					}
					var readResult = await securityCharacteristic.ReadAsync();
					publicKey = readResult.data;
					if (publicKey == null)
					{
						await DisconnectNotify(AppResources.MainPage_FailedToReadVerificationData);
						return;
					}
				}
				catch
				{
					await DisconnectNotify(AppResources.MainPage_FailedToConnectDevice);
					return;
				}

				rsaService.ImportRSAPublicKey(publicKey, out _);

				if (securityCharacteristic.CanUpdate)
					await securityCharacteristic.StartUpdatesAsync();
				else
				{
					await DisconnectNotify(AppResources.MainPage_DeviceSecurityUpdateNotSupported);
					return;
				}

				var generatedMessage = await GenerateVerifyMessageAsync(deviceLabel, savedDevice, reauthorize, publicKey);
				if (generatedMessage.Result == null)
				{
					await DisconnectNotify(null);
					return;
				}
				manager.AES = generatedMessage.AES;
				manager.NotifyTimestamp = AdapterManager.InitTime();
				manager.ValueTimestamp = AdapterManager.InitTime();

				await securityCharacteristic.WriteAsync(rsaService.Encrypt(generatedMessage.Result, RSAEncryptionPadding.OaepSHA256));
				if (!manager.VerifySecurity(deviceLabel.DeviceInfo, securityCharacteristic.Value))
				{
					await DisconnectNotify(AppResources.MainPage_FailedToVerify);
					return;
				}
				await securityCharacteristic.StopUpdatesAsync();
				if (savedDevice != null && reauthorize)
				{
					savedDevice.Key = deviceLabel.DeviceInfo.Key;
					manager.SaveDevicePreference();
				}
				if (savedDevice == null)
				{
					manager.SavedDevices.Insert(0, deviceLabel.DeviceInfo);
					savedDevice = deviceLabel.DeviceInfo;
					deviceLabel.IsSaved = true;
					manager.SaveDevicePreference();
					NearbyDeviceLayout.Remove(deviceLabel);
					MyDeviceLayout.Add(deviceLabel);
				}
				else
				{
					if (manager.SavedDevices.Remove(savedDevice))
						manager.SavedDevices.Insert(0, savedDevice);
				}
				var commandCharacteristics = await AdapterManager.GetCommandCharacteristicAsync(savedDevice);
				if (commandCharacteristics != null && commandCharacteristics.CanUpdate)
					await commandCharacteristics.StartUpdatesAsync();
				else
				{
					await DisconnectNotify(AppResources.MainPage_DeviceCommandUpdateNotSupported);
					return;
				}
				// Time sync via command characteristic is deprecated above v0.2+
				if (AdapterManager.IsDeviceLegacy(savedDevice))
					await SyncTime(savedDevice);
				await Toast.Make(AppResources.MainPage_DeviceConnected).Show(source.Token);
				manager.ConnectedDevice = savedDevice;
				MyDeviceLayout.Remove(deviceLabel);
				MyDeviceLayout.Insert(0, deviceLabel);
			}
			finally
			{
				manager.ReleaseQueue();
			}
		}

		private void Adapter_ScanTimeoutElapsed(object? sender, EventArgs e)
		{
			var manager = AdapterManager.Current;
			foreach (var scanned in manager.ScannedDevices)
			{
				bool isDeviceExists = false;
				foreach (var scanning in manager.ScanningDevices)
				{
					if (AdapterManager.CompareAddress(scanning, scanned))
					{
						isDeviceExists = true;
						break;
					}
				}
				if (!isDeviceExists)
				{
					scanned.Signal = -1;
					for(int i = NearbyDeviceLayout.Count - 1; i >= 0; i--)
					{
						var deviceLabel = NearbyDeviceLayout[i] as DeviceLabel;
						if (deviceLabel == null) continue;
						if(AdapterManager.CompareAddress(deviceLabel.DeviceInfo, scanned))
							NearbyDeviceLayout.RemoveAt(i);
					}
					foreach (var control in MyDeviceLayout)
					{
						var deviceLabel = control as DeviceLabel;
						if (deviceLabel == null) continue;
						if (AdapterManager.CompareAddress(deviceLabel.DeviceInfo, scanned) &&
							deviceLabel.DeviceInfo != null)
						{
							deviceLabel.DeviceInfo.Signal = -1;
							deviceLabel.Update();
						}
					}
				}
			}
		}

		private void UpdateLayout()
		{
			List<IView> allViews = [.. MyDeviceLayout, .. ChatOnlyDeviceLayout, .. NearbyDeviceLayout];
			foreach(var view in allViews)
			{
				var deviceLabel = view as DeviceLabel;
				if (deviceLabel != null) deviceLabel.Update();
			}
		}

		private async void ContentPage_Loaded(object sender, EventArgs e)
		{
			ListSavedDevices();
			ResetSignal();
			UpdateLayout();
			var appShell = Shell.Current as AppShell;
			if (appShell != null)
			{
				appShell.PreferencePage.ClearEvents();
				// The shadow loading process will be appearantly observed after setting card style between half/full and image only if comment out this line
				// appShell.PreferencePage.PreferenceChanged += (_, _) => UpdateLayout();
			}
			await ScanAsync();
		}

		private async void RefreshView_Refreshing(object sender, EventArgs e)
		{
			MainRefreshView.IsRefreshing = false;
			await ScanAsync();
		}

		private async void MainPage_NavigatedTo(object? sender, NavigatedToEventArgs e)
		{
			ListSavedDevices();
			UpdateLayout();
			await ScanAsync();
		}
	}
}
