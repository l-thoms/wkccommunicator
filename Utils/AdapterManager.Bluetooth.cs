using Plugin.BLE.Abstractions;
using Plugin.BLE.Abstractions.Contracts;
using Plugin.BLE.Abstractions.EventArgs;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using WkcCommunicator.Types;

namespace WkcCommunicator.Utils
{
	/// <summary>
	/// Raised when the connection flow needs the pairing code from the user. The page that shows the
	/// prompt completes <see cref="Result"/>; the flow waits for it (and gives up after a timeout, so a
	/// page that disappears cannot block the request queue).
	/// </summary>
	public class PairingRequestedEventArgs : EventArgs
	{
		public PairingRequestedEventArgs(WkcDeviceInfo device) => Device = device;

		public WkcDeviceInfo Device { get; }

		public TaskCompletionSource<(bool Confirmed, int Key)> Result { get; } =
			new(TaskCreationOptions.RunContinuationsAsynchronously);
	}

	/// <summary>Raised when the connection flow wants to tell the user something (shown as a toast).</summary>
	public class ManagerMessageEventArgs : EventArgs
	{
		public ManagerMessageEventArgs(string message, bool isError = false)
		{
			Message = message;
			IsError = isError;
		}

		public string Message { get; }

		public bool IsError { get; }
	}

	/// <summary>
	/// Scanning, advertisement parsing and the connection flow.
	///
	/// Everything here is about the protocol and the state of the adapter: no page, label or toast is
	/// touched. The page listens to the events of the manager (<see cref="DeviceDiscovered"/>,
	/// <see cref="DeviceUndiscovered"/>, <see cref="Connected"/>, <see cref="Disconnected"/>,
	/// <see cref="ConnectFailed"/>, <see cref="Message"/>, <see cref="PairingRequested"/>) and only
	/// updates its views, so a protocol change stays inside this file.
	/// </summary>
	public partial class AdapterManager
	{
		// deprecated in 0.3+
		private static readonly byte[] WkcAppearance = { 0x1e, 0x3b };

		/// <summary>How long the platform is given to establish the physical connection.</summary>
		private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);

		/// <summary>How long a chat-only application waits for its plain answer byte.</summary>
		private static readonly TimeSpan ChatAnswerTimeout = TimeSpan.FromSeconds(2);

		/// <summary>True while the platform still reports <paramref name="device"/> as connected.</summary>
		private static bool IsPhysicalDeviceConnected(WkcDeviceInfo? device)
		{
			if (device == null)
				return false;

			string address = AddressToString(device.Address);
			foreach (IDevice physicalDevice in Adapter.ConnectedDevices)
			{
				if (AddressToString(physicalDevice.Id.ToByteArray().TakeLast(6).ToArray()) == address)
					return true;
			}
			return false;
		}

		private bool _adapterAttached;

		/// <summary>True while the adapter is scanning for devices.</summary>
		public bool IsScanning { get; private set; }

		/// <summary>Raised when the connection flow needs the pairing code from the user.</summary>
		public event EventHandler<PairingRequestedEventArgs>? PairingRequested;

		/// <summary>Raised when the connection flow has something to tell the user.</summary>
		public event EventHandler<ManagerMessageEventArgs>? Message;

		/// <summary>
		/// Indicate whether there is any device is connecting
		/// </summary>
		public bool IsConnecting { get; private set; } = false;

		/// <summary>
		/// The device a connection attempt is running for; <c>null</c> when no attempt is running. The
		/// device rows show the ellipsis icon while their device is the one being connected.
		/// </summary>
		public WkcDeviceInfo? ConnectingDevice
		{
			get => _connectingDevice;
			private set
			{
				if (ReferenceEquals(_connectingDevice, value)) return;
				_connectingDevice = value;
				Post(() => ConnectingChanged?.Invoke(this, EventArgs.Empty));
			}
		}

		private WkcDeviceInfo? _connectingDevice;

		/// <summary>Raised when <see cref="ConnectingDevice"/> started or ended.</summary>
		public event EventHandler? ConnectingChanged;

		private static IAdapter Adapter => Plugin.BLE.CrossBluetoothLE.Current.Adapter;

		/// <summary>
		/// Subscribes the manager to the Bluetooth adapter. The manager owns the process wide connection,
		/// so it also owns these events; pages come and go without rewiring the adapter.
		/// </summary>
		private void AttachAdapter()
		{
			if (_adapterAttached)
				return;

			try
			{
				IAdapter adapter = Adapter;
				adapter.DeviceDiscovered += Adapter_DeviceDiscovered;
				adapter.DeviceAdvertised += Adapter_DeviceAdvertised;
				adapter.DeviceDisconnected += Adapter_DeviceDisconnected;
				adapter.DeviceConnectionLost += Adapter_DeviceConnectionLost;
				adapter.ScanTimeoutElapsed += Adapter_ScanTimeoutElapsed;
				_adapterAttached = true;
			}
			catch (Exception ex)
			{
				// The adapter may not be ready yet; the next scan tries again.
				Debug.WriteLine($"Cannot attach to the adapter: {ex.Message}");
			}
		}

		/// <summary>Runs work on the UI thread; the adapter raises its events from a background thread.</summary>
		private static void Post(Action action)
		{
			if (MainThread.IsMainThread)
				action();
			else
				MainThread.BeginInvokeOnMainThread(action);
		}

		/// <summary>
		/// Starts scanning for devices. Returns <c>false</c> when the Bluetooth permission is missing, so
		/// the page can tell the user; the device lists are cleared and filled again while scanning.
		/// </summary>
		public async Task<bool> ScanAsync()
		{
			AttachAdapter();
			if (!await CheckPermissionAsync())
				return false;

			try
			{
				IAdapter adapter = Adapter;
				if (adapter.IsScanning)
					await adapter.StopScanningForDevicesAsync();

				foreach (WkcDeviceInfo scanned in ScannedDevices)
					scanned.Appended = false;
				foreach (WkcDeviceInfo saved in SavedOrChatOnlyDevices)
					saved.Appended = false;
				ScanningDevices.Clear();
				NonConnectableDevices.Clear();

				adapter.ScanMode = ScanMode.Balanced;
				IsScanning = true;
				await adapter.StartScanningForDevicesAsync();
				Debug.WriteLine("Scanning...");
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Scan failed, reason: {ex.Message}");
			}
			finally
			{
				IsScanning = false;
			}

			return true;
		}

		// Only receive non-connectable data
		private void Adapter_DeviceAdvertised(object? sender, DeviceEventArgs e)
		{
			try
			{
				IDevice device = e.Device;
				if (device.IsConnectable)
					return;

				byte[] address = device.Id.ToByteArray().TakeLast(6).ToArray();
				List<byte[]?> mfgData = new();
				foreach (AdvertisementRecord adv in device.AdvertisementRecords)
				{
					if (adv.Type == AdvertisementRecordType.ManufacturerSpecificData)
						mfgData.Add(adv.Data);
				}
				byte[] mfg = ConcatMfgData(mfgData.ToArray());

				// A known address has exactly one instance: these packets belong to it, even when they arrive
				// before its connectable advertisement.
				if (TryGetDevice(address, out WkcDeviceInfo? known) && known != null)
				{
					if (!known.Appended)
					{
						ParseMfgData(mfg, known, true);
						known.Appended = true;
						if (SavedOrChatOnlyDevices.Contains(known))
							SaveDevicePreference();
						RaiseDeviceDiscovered(known);
					}
					return;
				}

				// The address is still unknown: keep the packets until its connectable advertisement arrives.
				NonConnectableDevices.Add(new NonConnectableDeviceInfo { Address = address, MfgData = mfg });
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Advertisement handling failed: {ex.Message}");
			}
		}

		// One address, one instance: the advertisement of a device updates the instance of that address.
		private void Adapter_DeviceDiscovered(object? sender, DeviceEventArgs e)
		{
			try
			{
				IDevice device = e.Device;
				// Two identification markers are accepted at the same time: the 0x3b1e appearance that
				// 0.2 clients look for, and the service UUID that 0.3 devices advertise in their service data
				// (or in the 128-bit service UUID list). The appearance is deprecated from 0.3 on.
				bool usesUuid128 = false;
				bool isDeviceSkipped = true;
				List<byte[]?> mfgData = new();
				foreach (AdvertisementRecord adv in device.AdvertisementRecords)
				{
					if (adv.Type == AdvertisementRecordType.Appearance && adv.Data.SequenceEqual(WkcAppearance))
						isDeviceSkipped = false;
					if (adv.Type is AdvertisementRecordType.ServiceData128Bit or AdvertisementRecordType.UuidsComplete128Bit or AdvertisementRecordType.UuidsIncomplete128Bit
						&& ProtocolUuids.ContainsUuid(adv.Data, ProtocolUuids.Service))
					{
						usesUuid128 = true;
						isDeviceSkipped = false;
					}
					if (adv.Type == AdvertisementRecordType.ManufacturerSpecificData)
						mfgData.Add(adv.Data);
				}
				if (isDeviceSkipped)
					return;

				byte[] address = device.Id.ToByteArray().TakeLast(6).ToArray();
				WkcDeviceInfo deviceInfo = GetOrCreateDevice(address);

				// The marker decides the attribute set and the client version this device is talked to with.
				deviceInfo.UsesUuid128 = usesUuid128;
				ParseMfgData(ConcatMfgData(mfgData.ToArray()), deviceInfo);

				// A connectable advertisement carries the main block; the additional blocks may have arrived
				// earlier through a non-connectable advertisement of the same address.
				for (int i = 0; i < NonConnectableDevices.Count; i++)
				{
					if (!CompareAddress(NonConnectableDevices[i].Address, address))
						continue;

					if (!deviceInfo.Appended)
					{
						ParseMfgData(NonConnectableDevices[i].MfgData, deviceInfo, true);
						deviceInfo.Appended = true;
					}
					NonConnectableDevices.RemoveAt(i--);
				}

				deviceInfo.Name = device.Name;
				int signal = device.Rssi + 120;
				if (signal > 100)
					signal = 100;
				deviceInfo.Signal = signal;

				if (!ScanningDevices.Contains(deviceInfo))
					ScanningDevices.Add(deviceInfo);
				if (!ScannedDevices.Contains(deviceInfo))
					ScannedDevices.Add(deviceInfo);
				if (SavedOrChatOnlyDevices.Contains(deviceInfo))
					SaveDevicePreference();

				RaiseDeviceDiscovered(deviceInfo);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Device discovery handling failed: {ex.Message}");
			}
		}


		private async void Adapter_DeviceDisconnected(object? sender, DeviceEventArgs e)
		{
			Debug.WriteLine("Device disconnected");
			WkcDeviceInfo? connected = ConnectedDevice;
			if (connected != null && GetPhysicalDevice(connected) == null)
			{
				connected.Signal = -1;
				// Clearing the device is what reports the disconnection to the page.
				ConnectedDevice = null;
			}
			await ScanAsync();
		}

		private void Adapter_DeviceConnectionLost(object? sender, DeviceErrorEventArgs e)
		{
			Debug.WriteLine("Connection lost");
			WkcDeviceInfo? connected = ConnectedDevice;
			if (connected == null)
				return;

			_ = Task.Run(async () =>
			{
				try
				{
					await DisconnectToDeviceForce(connected, true);
				}
				catch (Exception ex)
				{
					Debug.WriteLine($"Forced disconnect failed: {ex.Message}");
				}
			});
		}

		private void Adapter_ScanTimeoutElapsed(object? sender, EventArgs e)
		{
			foreach (WkcDeviceInfo scanned in ScannedDevices)
			{
				bool isDeviceExists = ScanningDevices.Contains(scanned);
				if (isDeviceExists)
					continue;

				scanned.Signal = -1;
				RaiseDeviceUndiscovered(scanned);
			}
		}

		private void RaiseDeviceDiscovered(WkcDeviceInfo deviceInfo) =>
			Post(() => DeviceDiscovered?.Invoke(this, new DeviceInfoEventArgs(deviceInfo)));

		private void RaiseDeviceUndiscovered(WkcDeviceInfo deviceInfo) =>
			Post(() => DeviceUndiscovered?.Invoke(this, new DeviceInfoEventArgs(deviceInfo)));

		// Main and Additional(headless) MFG data should be parsed twice
		private static void ParseMfgData(byte[]? data, WkcDeviceInfo deviceInfo, bool headless = false)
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
				deviceInfo.ChatStatus = parsed.ChatStatus ?? deviceInfo.ChatStatus;
			}
		}

		// Main and Additional MFG data should be concated separatedly
		private static byte[] ConcatMfgData(byte[]?[] dataArray)
		{
			bool firstReached = false;
			List<byte> mfgDataConcat = new();
			foreach (byte[]? data in dataArray)
			{
				if (data == null)
					continue;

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
			return mfgDataConcat.ToArray();
		}

		private static Guid AddressToGuid(byte[]? address)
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

		/// <summary>
		/// Connects to <paramref name="deviceInfo"/>, verifies the session and makes it the connected device.
		/// Everything that the user has to see is reported through the events of the manager.
		/// </summary>
		/// <returns>True when the device is connected and verified.</returns>
		public async Task<bool> ConnectDeviceAsync(WkcDeviceInfo? deviceInfo, bool reverify = false)
		{
			if (IsConnecting) return false;
			try
			{
				IsConnecting = true;
				if (deviceInfo == null)
					return false;

				// Everything below works on the single instance of that address.
				deviceInfo = ResolveDevice(deviceInfo);

				// The row of this device shows the ellipsis until the attempt finished.
				ConnectingDevice = deviceInfo;
				Debug.WriteLine($"Connecting {AddressToString(deviceInfo.Address)} with the {(ProtocolUuids.UsesUuid128(deviceInfo) ? "128-bit (0.3)" : "16-bit (0.2)")} attribute set");
				if (!await RequestQueue())
					return false;

				if (GetPhysicalDevice(deviceInfo) != null || ReferenceEquals(ConnectedDevice, deviceInfo))
					return false;

				using RSA rsaService = RSA.Create();

				// One connection at a time: leave the previous device first.
				WkcDeviceInfo? previous = ConnectedDevice;
				if (previous != null)
				{
					await DisconnectToDeviceForce(previous, requestQueue: false);
					if (!await RequestQueue())
						return false;
					ConnectedDevice = null;
				}

				bool saved = SavedOrChatOnlyDevices.Contains(deviceInfo);

				IDevice currentDevice;
				ICharacteristic? securityCharacteristic;
				byte[]? publicKey;
				try
				{
					// The platform call can wait forever when the adapter cannot reach the device (for example
					// while Bluetooth is off), which would leave the row connecting indefinitely.
					currentDevice = await Adapter.ConnectToKnownDeviceAsync(AddressToGuid(deviceInfo.Address)).WaitAsync(ConnectTimeout);
					// The platform reports the connection asynchronously, so the lookups below use this
					// device instead of waiting for it to appear in Adapter.ConnectedDevices.
					PendingPhysicalDevice = (AddressToString(deviceInfo.Address), currentDevice);

					// Not every platform reports the 128-bit marker from the advertisement, so the attribute set
					// the device serves is authoritative. Reading it does not need an authenticated client.
					if (!deviceInfo.UsesUuid128)
						deviceInfo.UsesUuid128 = await GetKnownCharacteristicAsync(currentDevice, ProtocolUuids.Service, ProtocolUuids.Command) != null;
					await currentDevice.RequestMtuAsync(240);
					securityCharacteristic = await GetSecurityCharacteristicAsync(deviceInfo);
					if (securityCharacteristic == null)
					{
						await FailAsync(deviceInfo, AppResources.MainPage_FailedToReadCharacteristicsForVerification);
						return false;
					}
					(var data, _) = await securityCharacteristic.ReadAsync();
					publicKey = data;
					if (publicKey == null)
					{
						await FailAsync(deviceInfo, AppResources.MainPage_FailedToReadVerificationData);
						return false;
					}
				}
				catch (Exception ex)
				{
					Debug.WriteLine($"Connection failed: {ex.Message}");
					await FailAsync(deviceInfo, AppResources.MainPage_FailedToConnectDevice);
					return false;
				}

				rsaService.ImportRSAPublicKey(publicKey, out _);

				if (securityCharacteristic.CanUpdate)
					await securityCharacteristic.StartUpdatesAsync();
				else
				{
					await FailAsync(deviceInfo, AppResources.MainPage_DeviceSecurityUpdateNotSupported);
					return false;
				}

				(byte[]? Result, byte[]? AES, byte[]? TrustKey, DateTime Timestamp) verifyMessage =
					await GenerateVerifyMessageAsync(deviceInfo, reverify, publicKey);
				if (verifyMessage.Result == null)
				{
					await FailAsync(deviceInfo, null);
					return false;
				}

				AES = verifyMessage.AES;
				NotifyTimestamp = InitTime();
				ValueTimestamp = InitTime();

				await securityCharacteristic.WriteAsync(rsaService.Encrypt(verifyMessage.Result, RSAEncryptionPadding.OaepSHA256));
				if (!VerifySecurity(deviceInfo, securityCharacteristic.Value, verifyMessage.AES, verifyMessage.TrustKey))
				{
					await FailAsync(deviceInfo, AppResources.MainPage_FailedToVerify);
					return false;
				}
				try { await securityCharacteristic.StopUpdatesAsync(); }
				catch (Exception ex) { Debug.WriteLine($"Stopping the security updates failed: {ex.Message}"); }

				deviceInfo.Key = verifyMessage.TrustKey;

				if (saved && reverify)
				{
					SaveDevicePreference();
				}
				if (!saved || deviceInfo.KeyType == KeyType.ChatOnly)
				{
					ChatOnlyDevices!.Remove(deviceInfo);
					SavedDevices!.Insert(0, deviceInfo);
					deviceInfo.KeyType = KeyType.FullAccess;
					SaveDevicePreference();
				}
				else if (SavedDevices!.Remove(deviceInfo))
				{
					SavedDevices.Insert(0, deviceInfo);
				}

				ICharacteristic? commandCharacteristic = await GetCommandCharacteristicAsync(deviceInfo);
				if (commandCharacteristic == null || !commandCharacteristic.CanUpdate)
				{
					await FailAsync(deviceInfo, AppResources.MainPage_DeviceCommandUpdateNotSupported);
					return false;
				}
				await commandCharacteristic.StartUpdatesAsync();

				// Time sync via command characteristic is deprecated above v0.2+
				if (IsDeviceLegacy(deviceInfo))
					await SyncTime(deviceInfo);

				ConnectedDevice = deviceInfo;
				Post(() => Message?.Invoke(this, new ManagerMessageEventArgs(AppResources.MainPage_DeviceConnected)));
				return true;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"ConnectDeviceAsync failed: {ex.Message}");
				await FailAsync(deviceInfo, AppResources.MainPage_FailedToConnectDevice);
				return false;
			}
			finally
			{
				ReleaseQueue();
				PendingPhysicalDevice = null;
				ConnectingDevice = null;
				IsConnecting = false;
			}
		}

		/// <summary>Drops a half finished connection and reports why.</summary>
		private async Task FailAsync(WkcDeviceInfo? deviceInfo, string? notification)
		{
			try
			{
				await DisconnectToDeviceForce(deviceInfo, requestQueue: false);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Cleanup after a failed connection failed: {ex.Message}");
			}

			Post(() => ConnectFailed?.Invoke(this, new DeviceInfoEventArgs(deviceInfo)));

			if (notification != null)
				Post(() => Message?.Invoke(this, new ManagerMessageEventArgs(notification, isError: true)));
		}

		private async Task SyncTime(WkcDeviceInfo device)
		{
			ICharacteristic? characteristic = await GetCommandCharacteristicAsync(device);
			if (characteristic == null) return;
			try
			{
				DateTime dateTime = DateTime.Now;
				await characteristic.WriteAsync(new byte[] { (byte)CommandType.TimeSync,
					(byte)(dateTime.Year - 2000), (byte)dateTime.Month, (byte)dateTime.Day,
					(byte)dateTime.Hour, (byte)dateTime.Minute, (byte)dateTime.Second
					});
			}
			catch { Debug.WriteLine("Time sync failed"); }
		}

		private async Task<(byte[]? Result, byte[]? AES, byte[]? trustKey, DateTime Timestamp)> GenerateVerifyMessageAsync(
			WkcDeviceInfo deviceInfo, bool reverify, byte[] publicKey)
		{
			List<byte> verifyMessage = new();
			DateTime timestamp;
			byte[] aes = new byte[32];
			RandomNumberGenerator.Fill(aes);
			bool legacy = IsDeviceLegacy(deviceInfo);
			byte[] protocolVersionRequest = Array.Empty<byte>();
			byte[]? trustKey = null;
			// The client version is only sent with the 128-bit set, because the device decides the set from
			// the characteristic the authentication was written to: the 16-bit one keeps the device at 0.2.
			if (deviceInfo.UsesUuid128 && deviceInfo.ProtocolVersion?[1] >= 3)
			{
				protocolVersionRequest = App.ProtocolVersion;
			}

			if (deviceInfo.KeyType != KeyType.FullAccess || reverify)
			{
				(bool Confirmed, int Key)? pairingResult = await RequestPairingAsync(deviceInfo);
				if (pairingResult is not { Confirmed: true } pairing)
					return (null, null, trustKey, DateTime.Now);

				timestamp = DateTime.Now;
				verifyMessage.Add(0);
				byte[] randomSequence = new byte[16];
				RandomNumberGenerator.Fill(randomSequence);
				// Do not cover device's key directly
				trustKey = randomSequence;
				if (legacy)
				{
					verifyMessage.AddRange(BitConverter.GetBytes(pairing.Key));
					verifyMessage.AddRange(randomSequence);
				}
				else // RSA(0x00, SHA(SHA(Public Key), SHA(Pairing Code)), Trust Key, Temporary AES, Timestamp)
				{
					byte[] hash = SHA256.HashData([
						.. SHA256.HashData(publicKey),
						.. SHA256.HashData(BitConverter.GetBytes(pairing.Key))]);
					verifyMessage.AddRange(hash);
					verifyMessage.AddRange(randomSequence);
					verifyMessage.AddRange(aes);
					verifyMessage.AddRange(protocolVersionRequest);
					verifyMessage.AddRange(GetTimeBytes(timestamp));
				}
			}
			else
			{
				trustKey = deviceInfo.Key;
				if (deviceInfo.Key == null)
					return (null, null, trustKey, DateTime.Now);
				verifyMessage.Add(1);
				timestamp = DateTime.Now;
				if (legacy)
				{
					verifyMessage.AddRange(deviceInfo.Key);
				}
				else // RSA(0x01, SHA(SHA(Public Key), SHA(Trust Key)), Temporary AES, protocol version (0.3+), Timestamp)
				{
					byte[] hash = SHA256.HashData([
						.. SHA256.HashData(publicKey),
						.. SHA256.HashData(deviceInfo.Key)]);
					verifyMessage.AddRange(hash);
					verifyMessage.AddRange(aes);
					verifyMessage.AddRange(protocolVersionRequest);
					verifyMessage.AddRange(GetTimeBytes(timestamp));
				}
			}
			return (verifyMessage.ToArray(), aes, trustKey, timestamp);
		}

		/// <summary>Asks the UI for the pairing code; <c>null</c> when nobody answers or the prompt times out.</summary>
		private async Task<(bool Confirmed, int Key)?> RequestPairingAsync(WkcDeviceInfo deviceInfo, bool expire = true)
		{
			if (PairingRequested == null)
				return null;

			PairingRequestedEventArgs request = new(deviceInfo);
			Post(() => PairingRequested?.Invoke(this, request));

			Task finished =  expire ? await Task.WhenAny(request.Result.Task, Task.Delay(TimeSpan.FromSeconds(30))) : await Task.WhenAny(request.Result.Task);
			if (finished != request.Result.Task)
			{
				Debug.WriteLine("Pairing prompt was not answered");
				return null;
			}
			return await request.Result.Task;
		}

		/// <summary>
		/// Starts a chat session.
		/// </summary>
		/// <returns>Always return true on open-access devices, and false on disabled devices. Limited devices should be verified, returns verification result.</returns>
		private async Task<bool> VerifyChatAsync(WkcDeviceInfo? deviceInfo, bool reverify = false)
		{
			if (deviceInfo == null || CompareVersion(deviceInfo.ProtocolVersion, [0, 3, 0, 0]) < 0) return false;
			ChatStatus status = deviceInfo.ChatStatus ?? ChatStatus.Disabled;
			if (status == ChatStatus.Disabled) return false;
			else if (status == ChatStatus.Open) return true;
			else if ((deviceInfo.KeyType == KeyType.ChatOnly && !reverify || deviceInfo.KeyType == KeyType.FullAccess) && deviceInfo.Key != null) return true;
			// Both full-access trust key and chat-only trust key are allowed in limited chat status

			// Applying for chat-only permission has a different step from full-access verification.
			// Show pairing popup without connection
			(bool Confirmed, int Key)? pairingResult = await RequestPairingAsync(deviceInfo, false);
			if (pairingResult is null or not { Confirmed: true }) return false;

			if (IsConnecting || ChatOnlyDevices == null) return false;

			// The device answers the application with one plain status byte and closes the connection right
			// after it: a chat client must not keep the link (protocol 0.3). The answer is therefore awaited
			// explicitly instead of reading the last cached value, and the designed close is not a failure.
			TaskCompletionSource<byte[]> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
			EventHandler<Plugin.BLE.Abstractions.EventArgs.CharacteristicUpdatedEventArgs> onValueUpdated =
				(sender, e) =>
				{
					if (e.Characteristic.Value is { Length: > 0 } value)
						answer.TrySetResult(value);
				};
			ICharacteristic? chatCharacteristic = null;
			bool tookQueue = false;
			try
			{
				if (!await RequestQueue()) return false;
				tookQueue = true;
				IsConnecting = true;
				// The row of this device is frozen while the application runs (see MainPage).
				ConnectingDevice = deviceInfo;

				// Connect to device first
				var currentDevice = await Adapter.ConnectToKnownDeviceAsync(AddressToGuid(deviceInfo.Address)).WaitAsync(ConnectTimeout);
				// The platform reports the connection asynchronously, so the lookups below use this device
				// instead of waiting for it to appear in Adapter.ConnectedDevices.
				PendingPhysicalDevice = (AddressToString(deviceInfo.Address), currentDevice);
				await currentDevice.RequestMtuAsync(240);

				// Read public key via chat characteristic
				chatCharacteristic = await GetChatCharacteristicAsync(deviceInfo);
				if (chatCharacteristic == null)
				{
					await FailAsync(deviceInfo, AppResources.MainPage_FailedToReadCharacteristicsForChat);
					return false;
				}
				(var data, _) = await chatCharacteristic.ReadAsync();
				byte[]? publicKey = data;
				if (publicKey == null)
				{
					await FailAsync(deviceInfo, AppResources.MainPage_FailedToReadVerificationData);
					return false;
				}

				using RSA rsaService = RSA.Create();
				rsaService.ImportRSAPublicKey(publicKey, out _);

				// The answer is a plain byte (the application carries no AES), so it is taken from the
				// characteristic raw and never decoded.
				chatCharacteristic.ValueUpdated += onValueUpdated;
				if (chatCharacteristic.CanUpdate)
				{
					try { await chatCharacteristic.StartUpdatesAsync(); }
					catch (Exception ex) { Debug.WriteLine($"Chat updates could not be enabled: {ex.Message}"); }
				}
				else
				{
					await FailAsync(deviceInfo, AppResources.MainPage_DeviceChatUpdateNotSupported);
					return false;
				}

				// Generate verify message and transmit immediately
				byte[] randomSequence = new byte[16];
				RandomNumberGenerator.Fill(randomSequence);
				byte[]? protocolVersionRequest = CompareVersion(deviceInfo.ProtocolVersion, App.ProtocolVersion) < 0 ? deviceInfo.ProtocolVersion :
												App.ProtocolVersion;
				if (protocolVersionRequest == null)
				{
					await FailAsync(deviceInfo, null);
					return false;
				}

				byte[] verifyMessage = [
					0x01,
					.. SHA256.HashData([
						.. SHA256.HashData(publicKey),
						.. SHA256.HashData(BitConverter.GetBytes(pairingResult.Value.Key))
					]),
					.. randomSequence,
					.. protocolVersionRequest,
					.. GetTimeBytes(DateTime.Now)
				];

				// The key is kept on the device as soon as the write was handed over, so it is stored here
				// and only the outcome still decides whether the device is kept as a chat-only device.
				deviceInfo.Key = randomSequence;
				try
				{
					await chatCharacteristic.WriteAsync(rsaService.Encrypt(verifyMessage, RSAEncryptionPadding.OaepSHA256));
				}
				catch (Exception ex)
				{
					// The device closes the link right after its answer, which can cancel the write itself.
					// That close is the designed end of the application, not a rejection.
					Debug.WriteLine($"Chat application write was cut off by the designed close: {ex.Message}");
				}

				// Wait for the plain answer; when it is lost, a connection that ended right after the write
				// counts as accepted, because the device only closes after it has decided about the request.
				byte[]? answerBytes = null;
				try { answerBytes = await answer.Task.WaitAsync(ChatAnswerTimeout); }
				catch (TimeoutException) { }

				if (answerBytes is { Length: > 0 })
				{
					if (answerBytes[0] != 0)
					{
						await FailAsync(deviceInfo, AppResources.MainPage_FailedToVerify);
						return false;
					}
				}
				else if (IsPhysicalDeviceConnected(deviceInfo))
				{
					// The link is still up and nothing was answered: the application did not get through.
					await FailAsync(deviceInfo, AppResources.MainPage_FailedToVerify);
					return false;
				}
				else
				{
					Debug.WriteLine("The chat answer did not arrive; the closed connection counts as accepted");
				}

				// When verification successed, save into ChatOnlyDevices.
				deviceInfo.KeyType = KeyType.ChatOnly;
				if (!ChatOnlyDevices.Contains(deviceInfo))
					ChatOnlyDevices.Add(deviceInfo);
				SaveDevicePreference();
				return true;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Chat verification failed, reason: {ex.Message}");
				await FailAsync(deviceInfo, AppResources.MainPage_FailedToVerify);
				return false;
			}
			finally
			{
				if (chatCharacteristic != null)
				{
					chatCharacteristic.ValueUpdated -= onValueUpdated;
					try { await chatCharacteristic.StopUpdatesAsync(); } catch { }
				}
				ConnectingDevice = null;
				IsConnecting = false;
				PendingPhysicalDevice = null;
				if (tookQueue) ReleaseQueue();
			}
		}

		public async Task StartChatAsync(WkcDeviceInfo? deviceInfo, bool reverify = false)
		{
			if (await VerifyChatAsync(deviceInfo, reverify))
				ChatDevice = deviceInfo;
		}
	}
}
