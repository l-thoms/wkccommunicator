using Android.App;
using Plugin.BLE.Abstractions;
using Plugin.BLE.Abstractions.Contracts;
using Plugin.BLE.Abstractions.EventArgs;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using WkcCommunicator.Types;
using static KotlinX.Serialization.Descriptors.PrimitiveKind;

namespace WkcCommunicator.Utils.Protocol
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

		/// <summary>How many bytes of a chat message the device shows (firmware <c>CHAT_DATA_LIMIT</c>).</summary>
		private const int ChatDataLimit = 200;

		/// <summary>Two hash lengths and two bytes: what RSA-OAEP with SHA-256 loses per frame.</summary>
		private const int RsaOaepSha256Overhead = 66;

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

		/// <summary>
		/// Waits until the platform reports the device of <paramref name="deviceInfo"/> as connected.
		/// Plugin.BLE adds a device to <see cref="IAdapter.ConnectedDevices"/> after the connection
		/// callback, so the characteristic lookups right after connecting would otherwise miss it.
		/// </summary>
		private static async Task<IDevice?> WaitPhysicalDeviceAsync(WkcDeviceInfo deviceInfo, TimeSpan timeout)
		{
			DateTime deadline = DateTime.Now + timeout;
			while (true)
			{
				IDevice? physicalDevice = GetPhysicalDevice(deviceInfo);
				if (physicalDevice != null)
					return physicalDevice;
				if (DateTime.Now >= deadline)
				{
					Debug.WriteLine($"The platform did not report {AddressToString(deviceInfo.Address)} as connected");
					return null;
				}
				await Task.Delay(50);
			}
		}

		private bool _adapterAttached;

		/// <summary>True while the adapter is scanning for devices.</summary>
		public bool IsScanning { get; private set; }

		/// <summary>Raised when the connection flow needs the pairing code from the user.</summary>
		public event EventHandler<PairingRequestedEventArgs>? PairingRequested;

		/// <summary>Raised when the connection flow has something to tell the user.</summary>
		public event EventHandler<ManagerMessageEventArgs>? Message;

		/// <summary>
		/// Number of operations that own a device link (connection, verification, message). A counter
		/// instead of a flag: every operation may finish in any order, and clearing a flag on finish
		/// would report "idle" while another operation is still running.
		/// </summary>
		private int RunningOperations;

		/// <summary>Indicate whether any operation is currently using a device link.</summary>
		public bool IsConnecting => Volatile.Read(ref RunningOperations) > 0;

		private void EnterOperation() => Interlocked.Increment(ref RunningOperations);

		private void LeaveOperation() => Interlocked.Decrement(ref RunningOperations);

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
				bool isDeviceSkipped = true;
				List<byte[]?> mfgData = new();
				foreach (AdvertisementRecord adv in device.AdvertisementRecords)
				{
					if (adv.Type == AdvertisementRecordType.Appearance && adv.Data.SequenceEqual(WkcAppearance))
						isDeviceSkipped = false;
					if (adv.Type is AdvertisementRecordType.ServiceData128Bit or AdvertisementRecordType.UuidsComplete128Bit or AdvertisementRecordType.UuidsIncomplete128Bit
						&& ProtocolUuids.ContainsUuid(adv.Data, ProtocolUuids.Service))
					{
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
				// Build the version first: advertisements arrive while an operation may read it, and a
				// half filled array would be compared as version 0.0.0.0.
				byte[] protocolVersion = new byte[4];
				for (int v = 0; v < 4; v++)
					protocolVersion[v] = data[v + 2];
				deviceInfo.ProtocolVersion = protocolVersion;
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
			if (IsConnecting || deviceInfo == null) return false;

			// Tracked outside the try block: the finally must only release a queue this attempt took.
			bool tookQueue = false;
			try
			{
				EnterOperation();
				if (deviceInfo == null)
					return false;

				// Everything below works on the single instance of that address.
				deviceInfo = ResolveDevice(deviceInfo);

				// The row of this device shows the ellipsis until the attempt finished.
				deviceInfo.IsBusy = true;
				ConnectingDevice = deviceInfo;
				if (!await deviceInfo.RequestQueue())
					return false;
				tookQueue = true;

				if (GetPhysicalDevice(deviceInfo) != null || ReferenceEquals(ConnectedDevice, deviceInfo))
					return false;

				using RSA rsaService = RSA.Create();

				// One connection at a time: leave the previous device first.
				WkcDeviceInfo? previous = ConnectedDevice;
				if (previous != null)
				{
					await DisconnectToDeviceForce(previous, requestQueue: false);
					if (!await deviceInfo.RequestQueue())
						return false;
					tookQueue = true;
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
					// Plugin.BLE reports the connection asynchronously: the characteristic lookups below
					// need the device in Adapter.ConnectedDevices.
					if (await WaitPhysicalDeviceAsync(deviceInfo, TimeSpan.FromSeconds(2)) == null)
					{
						await FailAsync(deviceInfo, AppResources.MainPage_FailedToConnectDevice);
						return false;
					}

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
				// The manager owns the session notifications: they are wired here, before the device is
				// published as connected, and removed again when the device goes away.
				commandCharacteristic.ValueUpdated += CommandCharacteristic_ValueUpdated;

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
				if (tookQueue) deviceInfo.ReleaseQueue();
				ConnectingDevice = null;
				if (deviceInfo != null) deviceInfo.IsBusy = false;
				LeaveOperation();
			}
		}

		/// <summary>Drops a half finished connection and reports why.</summary>
		private async Task FailAsync(WkcDeviceInfo? deviceInfo, string? notification, bool disconnect = true)
		{
			try
			{
				if (disconnect)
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
			// The client version is only sent with the 128-bit set: the device decides the set from the
			// characteristic the authentication is written to, and the message must match that set.
			if (PrefersUuid128(deviceInfo))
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

		private async Task<(IDevice? Device, ICharacteristic? Characteristic, byte[]? PublicKey, string? Message)> 
		GetChatConnectResultAsync(WkcDeviceInfo deviceInfo, bool isConnected = false)
		{
			IDevice? currentDevice;
			try
			{
				// Connected devices are reused; a chat-only application connects for itself.
				currentDevice = isConnected ? GetPhysicalDevice(deviceInfo) :
								await Adapter.ConnectToKnownDeviceAsync(AddressToGuid(deviceInfo.Address)).WaitAsync(ConnectTimeout);
				// The platform reports the connection asynchronously, so the characteristic lookups wait
				// for the device to appear in Adapter.ConnectedDevices.
				currentDevice ??= await WaitPhysicalDeviceAsync(deviceInfo, TimeSpan.FromSeconds(2));
				if (currentDevice == null)
				{
					return (null, null, null, AppResources.MainPage_FailedToConnectDevice);
				}
				await currentDevice.RequestMtuAsync(240);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Chat connect failed: {ex.Message}");
				return (null, null, null, AppResources.MainPage_FailedToConnectDevice);
			}

			// Read public key via chat characteristic. It is needed for every chat frame, also when this
			// device is connected with full access, because the frames are RSA encrypted with it.
			var chatCharacteristic = await GetChatCharacteristicAsync(deviceInfo);
			if (chatCharacteristic == null)
			{
				return (currentDevice, null, null, AppResources.MainPage_FailedToReadCharacteristicsForChat);
			}
			(var data, _) = await chatCharacteristic.ReadAsync();
			byte[]? publicKey = data;
			if (publicKey == null)
			{
				return (currentDevice, chatCharacteristic, null, AppResources.MainPage_FailedToReadVerificationData);
			}
			return (currentDevice, chatCharacteristic, publicKey, null);
		}

		private async Task <(bool Result, string? Message)> ChatCheckCanUpdateAsync(WkcDeviceInfo deviceInfo, ICharacteristic characteristic)
		{
			if (characteristic.CanUpdate)
			{
				try { await characteristic.StartUpdatesAsync(); }
				catch (Exception ex)
				{
					Debug.WriteLine($"Chat updates could not be enabled: {ex.Message}");
					return (false, AppResources.MainPage_DeviceChatUpdateNotSupported);
				}
			}
			else
			{
				return (false, AppResources.MainPage_DeviceChatUpdateNotSupported);
			}
			return (true, null);
		}

		/// <summary>The client version a chat frame carries: the older of the app and the device.</summary>
		private static byte[]? NegotiatedChatVersion(WkcDeviceInfo deviceInfo) =>
			CompareVersion(deviceInfo.ProtocolVersion, App.ProtocolVersion) < 0 ? deviceInfo.ProtocolVersion : App.ProtocolVersion;

		/// <summary>
		/// Builds one chat frame: <c>[type, body, client version (4), timestamp (8)]</c>, the layout every
		/// chat message of protocol 0.3 shares (firmware <c>protocol_chat_verify</c>).
		/// </summary>
		private static byte[] PackChatFrame(byte type, ReadOnlySpan<byte> body, byte[]? version, long timestamp) =>
			[type, .. body, .. version ?? Array.Empty<byte>(), .. BitConverter.GetBytes(timestamp)];

		/// <summary>
		/// The timestamp of the next chat frame: strictly larger than the one before, because the device
		/// rejects a frame that is older than the last accepted one (firmware <c>chat_timestamp</c>).
		/// The clock stepping backwards therefore cannot lock the chat.
		/// </summary>
		private static long NextChatTimestamp(WkcDeviceInfo deviceInfo)
		{
			long now = (long)(DateTime.Now - InitTime()).TotalMicroseconds;
			deviceInfo.LastChatTimestamp = Math.Max(now, deviceInfo.LastChatTimestamp + 1);
			return deviceInfo.LastChatTimestamp;
		}

		/// <summary><c>SHA256(SHA256(public key), SHA256(secret))</c>: the proof a chat frame carries.</summary>
		private static byte[] ComputeChatTrustHash(byte[] publicKey, ReadOnlySpan<byte> secret) =>
			SHA256.HashData([.. SHA256.HashData(publicKey), .. SHA256.HashData(secret)]);

		/// <summary>
		/// Verdict about a chat answer: a status byte answers the request, and a lost answer still counts as
		/// accepted when the device closed the link, because it only closes after it has decided.
		/// </summary>
		private static bool IsChatAnswerAccepted(byte[]? answer, WkcDeviceInfo deviceInfo) =>
			answer is { Length: > 0 } ? answer[0] == 0 : !IsPhysicalDeviceConnected(deviceInfo);

		/// <summary>Writes one chat frame; the device may close the link before the write returns.</summary>
		private static async Task<bool> WriteChatFrameAsync(ICharacteristic characteristic, RSA rsaService, byte[] frame)
		{
			byte[] ciphertext;
			try
			{
				ciphertext = rsaService.Encrypt(frame, RSAEncryptionPadding.OaepSHA256);
			}
			catch (Exception ex)
			{
				// The frame does not fit the key. Nothing was sent, so the caller reports it as a failure.
				Debug.WriteLine($"Chat frame not encrypted, reason: {ex.Message}");
				return false;
			}

			try
			{
				await characteristic.WriteAsync(ciphertext);
			}
			catch (Exception ex)
			{
				// The device closes the link right after its answer, which can cancel the write itself.
				// That close is the designed end of the message, not a rejection.
				Debug.WriteLine($"Chat write was cut off by the designed close: {ex.Message}");
			}
			return true;
		}

		/// <summary>
		/// Verifies the answer of limited chat step 1: the device encrypts <c>0x00</c> followed by
		/// <c>SHA256(SHA256(AES) 鈥?SHA256(trust key))</c> with the session AES and GCM.
		/// </summary>
		/// <param name="answer">Notification: IV (12), ciphertext (33), tag (16). A device that sends only
		/// IV and ciphertext is verified by recomputing the ciphertext, because GCM is deterministic.</param>
		private static bool VerifyChatSessionAnswer(byte[] answer, byte[] sessionKey, byte[] trustKey)
		{
			byte[] expected = [0x00, .. ComputeChatTrustHash(sessionKey, trustKey)];
			if (answer.Length < 12 + expected.Length)
				return false;

			byte[] iv = answer[..12];
			byte[] ciphertext = answer[12..(12 + expected.Length)];
			if (answer.Length >= 12 + expected.Length + 16)
			{
				byte[] tag = answer[(12 + expected.Length)..(12 + expected.Length + 16)];
				byte[] plaintext = new byte[expected.Length];
				try
				{
					using var aes = new AesGcm(sessionKey, 16);
					aes.Decrypt(iv, ciphertext, tag, plaintext);
				}
				catch (CryptographicException ex)
				{
					Debug.WriteLine($"Chat session answer did not authenticate: {ex.Message}");
					return false;
				}
				return plaintext.AsSpan().SequenceEqual(expected);
			}

			// Without the tag: recompute the ciphertext of the expected plaintext with the same IV, which
			// proves that the device knows the same session key and trust key.
			byte[] localCiphertext = new byte[expected.Length];
			byte[] localTag = new byte[16];
			using (var aes = new AesGcm(sessionKey, 16))
				aes.Encrypt(iv, expected, localCiphertext, localTag);
			return ciphertext.AsSpan().SequenceEqual(localCiphertext);
		}

		/// <summary>
		/// Waits for the next notification of a chat characteristic without subscribing to it: the platform
		/// stores every notification in <see cref="ICharacteristic.Value"/> as a new array, so comparing that
		/// instance before and after the write tells an answer apart from the value that was there before.
		/// </summary>
		private static async Task<byte[]?> WaitChatAnswerAsync(ICharacteristic characteristic, byte[]? previous, TimeSpan timeout)
		{
			DateTime deadline = DateTime.Now + timeout;
			while (DateTime.Now < deadline)
			{
				byte[]? current = characteristic.Value;
				if (current != null && !ReferenceEquals(current, previous))
					return current;
				await Task.Delay(25);
			}
			return null;
		}

		/// <summary>Stops the notifications of a chat characteristic; the device may already be gone.</summary>
		private static async Task DetachChatAsync(ICharacteristic? characteristic)
		{
			if (characteristic == null)
				return;
			try
			{
				// Never hold the device queue while the platform waits for a link that is already closed.
				await characteristic.StopUpdatesAsync().WaitAsync(TimeSpan.FromSeconds(1));
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Chat updates could not be stopped: {ex.Message}");
			}
		}

		/// <summary>
		/// Makes sure the chat session of <paramref name="deviceInfo"/> may talk to the device.
		/// </summary>
		/// <returns>True when the device already accepts chat messages: open access, or a trust key that
		/// was verified before. A chat-only key is applied for when the device requires one.</returns>
		private async Task<bool> VerifyChatAsync(WkcDeviceInfo? deviceInfo, bool reverify = false)
		{
			if (deviceInfo == null || CompareVersion(deviceInfo.ProtocolVersion, [0, 3, 0, 0]) < 0) return false;
			ChatStatus status = deviceInfo.ChatStatus ?? ChatStatus.Disabled;
			// Both the full-access trust key and a verified chat-only trust key allow the limited chat.
			bool hasTrustKey = (deviceInfo.KeyType == KeyType.ChatOnly && !reverify || deviceInfo.KeyType == KeyType.FullAccess) && deviceInfo.Key != null;
			if (status == ChatStatus.Disabled) return false;
			else if (status == ChatStatus.Open) return true;
			else if (hasTrustKey) return true;

			// Applying for the chat-only permission is independent from the connection flow: the code is
			// typed before anything is connected, because the device only tolerates a short unverified
			// connection and its passkey is not time critical (unlike the full-access one).
			(bool Confirmed, int Key)? pairingResult = await RequestPairingAsync(deviceInfo, false);
			if (pairingResult is null or not { Confirmed: true }) return false;
			if (deviceInfo.IsBusy || ChatOnlyDevices == null) return false;

			ICharacteristic? chatCharacteristic = null;
			bool tookQueue = false;
			deviceInfo.IsBusy = true;
			EnterOperation();
			// The row of this device is frozen while the application runs (see MainPage).
			ConnectingDevice = deviceInfo;
			try
			{
				if (!await deviceInfo.RequestQueue()) return false;
				tookQueue = true;

				var connectResult = await GetChatConnectResultAsync(deviceInfo);
				chatCharacteristic = connectResult.Characteristic;
				if (connectResult.PublicKey == null || chatCharacteristic == null)
				{
					await FailAsync(deviceInfo, connectResult.Message);
					return false;
				}

				using RSA rsaService = RSA.Create();
				rsaService.ImportRSAPublicKey(connectResult.PublicKey, out _);

				// The answer is one plain byte (the application carries no AES), so it is taken from the
				// characteristic raw and never decoded.
				var canUpdate = await ChatCheckCanUpdateAsync(deviceInfo, chatCharacteristic);
				if (!canUpdate.Result)
				{
					await FailAsync(deviceInfo, canUpdate.Message);
					return false;
				}
				if (NegotiatedChatVersion(deviceInfo) is not { } version)
				{
					await FailAsync(deviceInfo, null);
					return false;
				}

				// 0x01, SHA(SHA(Public key), SHA(Passkey)), Chat-only trust key, Client version, Timestamp
				byte[] randomSequence = new byte[16];
				RandomNumberGenerator.Fill(randomSequence);
				byte[] verifyMessage = PackChatFrame(0x01, [
					.. ComputeChatTrustHash(connectResult.PublicKey, BitConverter.GetBytes(pairingResult.Value.Key)),
					.. randomSequence
				], version, NextChatTimestamp(deviceInfo));

				// The value of the characteristic changes with every notification: the instance before the
				// write is what tells the answer apart from what was there before.
				byte[]? previous = chatCharacteristic.Value;
				await WriteChatFrameAsync(chatCharacteristic, rsaService, verifyMessage);
				byte[]? answerBytes = await WaitChatAnswerAsync(chatCharacteristic, previous, ChatAnswerTimeout);
				if (!IsChatAnswerAccepted(answerBytes, deviceInfo))
				{
					await FailAsync(deviceInfo, AppResources.MainPage_FailedToVerify);
					return false;
				}

				// The device accepted the key: it is the chat-only key of this device from now on.
				deviceInfo.Key = randomSequence;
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
				await DetachChatAsync(chatCharacteristic);
				ConnectingDevice = null;
				deviceInfo.IsBusy = false;
				LeaveOperation();
				if (tookQueue) deviceInfo.ReleaseQueue();
			}
		}


		public async Task StartChatAsync(WkcDeviceInfo? deviceInfo, bool reverify = false)
		{
			if (await VerifyChatAsync(deviceInfo, reverify))
				ChatDevice = deviceInfo;
		}

		/// <summary>
		/// Sends one chat message. The device shows it and closes the link right after its answer, so the
		/// session is one shot per message.
		/// </summary>
		public async Task SendChatMessageAsync(string message)
		{
			if (ChatDevice is not { } chat) return;
			ChatStatus status = chat.ChatStatus ?? ChatStatus.Disabled;
			if (status == ChatStatus.Disabled) return;
			// A full-access client uses the limited chat even when the device broadcasts open access,
			// because an open message is not authenticated against a known trust key.
			if (chat.KeyType == KeyType.FullAccess)
				status = ChatStatus.Limited;
			if (chat.IsBusy) return;

			// Cropped below, when the budget of the RSA frame is known (the device crops to 200 bytes itself).
			byte[] text = Encoding.UTF8.GetBytes(message ?? string.Empty);
			if (text.Length == 0) return;

			bool isConnected = ConnectedDevice == chat;
			ICharacteristic? chatCharacteristic = null;
			bool tookQueue = false;
			chat.IsBusy = true;
			EnterOperation();
			try
			{
				if (!await chat.RequestQueue()) return;
				tookQueue = true;

				var connectResult = await GetChatConnectResultAsync(chat, isConnected);
				chatCharacteristic = connectResult.Characteristic;
				if (connectResult.PublicKey == null && !isConnected || chatCharacteristic == null)
				{
					await FailAsync(chat, connectResult.Message, !isConnected);
					return;
				}

				using RSA rsaService = RSA.Create();
				if (connectResult.PublicKey != null)
					rsaService.ImportRSAPublicKey(connectResult.PublicKey, out _);
				// One chat frame is RSA encrypted as a whole: only keySize - 66 bytes fit into it.
				int maxFrame = rsaService.KeySize / 8 - RsaOaepSha256Overhead;
				if (maxFrame <= 0)
				{
					await FailAsync(chat, AppResources.ChatPage_FailedToSendMessage, !isConnected);
					return;
				}
				var canUpdate = await ChatCheckCanUpdateAsync(chat, chatCharacteristic);
				if (!canUpdate.Result)
				{
					await FailAsync(chat, canUpdate.Message, !isConnected);
					return;
				}
				if (NegotiatedChatVersion(chat) is not { } version)
				{
					await FailAsync(chat, null, !isConnected);
					return;
				}

				// 0x00, Message, Client version, Timestamp
				if (status == ChatStatus.Open)
				{
					byte[] openText = TrimToChatLimit(text, maxFrame - 13);
					if (openText.Length == 0)
					{
						await FailAsync(chat, AppResources.ChatPage_FailedToSendMessage, !isConnected);
						return;
					}
					// 0x00, Message, Client version, Timestamp (13 bytes of frame besides the text)
					byte[]? previous = chatCharacteristic.Value;
					byte[] frame = PackChatFrame(0x00, openText, version, NextChatTimestamp(chat));
					if (!await WriteChatFrameAsync(chatCharacteristic, rsaService, frame))
					{
						await FailAsync(chat, AppResources.ChatPage_FailedToSendMessage, !isConnected);
						return;
					}
					byte[]? answerBytes = await WaitChatAnswerAsync(chatCharacteristic, previous, ChatAnswerTimeout);
					if (!IsChatAnswerAccepted(answerBytes, chat))
					{
						// The link of a connected device is left alone: the device closes it itself when it
						// rejected the message.
						await FailAsync(chat, AppResources.ChatPage_FailedToSendMessage, !isConnected);
						return;
					}
				}
				else
				{
					byte[]? answerBytes;
					// The session key the frames are encrypted with: an already connected device keeps the
					// key of its full-access session, a chat-only application negotiates a fresh one.
					byte[] sessionKey;
					if (isConnected)
					{
						// The device rejects step 1 for the connection it has already registered, and the
						// full-access session key is the one it knows.
						if (AES == null || chat.Key == null)
						{
							await FailAsync(chat, AppResources.ChatPage_FailedToSendMessage, false);
							return;
						}
						sessionKey = AES;
					}
					else
					{
						if (connectResult.PublicKey == null || chat.Key == null)
						{
							await FailAsync(chat, AppResources.ChatPage_FailedToSendMessage, true);
							return;
						}

						// Step 1: 0x02, SHA(SHA(Public key), SHA(Trust Key)), AES, Client version, Timestamp
						sessionKey = new byte[32];
						byte[]? previous = chatCharacteristic.Value;
						RandomNumberGenerator.Fill(sessionKey);
						byte[] frameStep1 = PackChatFrame(0x02, [
							.. ComputeChatTrustHash(connectResult.PublicKey, chat.Key),
							.. sessionKey
						], version, NextChatTimestamp(chat));
						if (!await WriteChatFrameAsync(chatCharacteristic, rsaService, frameStep1))
						{
							await FailAsync(chat, AppResources.ChatPage_FailedToSendMessage, true);
							return;
						}
						answerBytes = await WaitChatAnswerAsync(chatCharacteristic, previous, ChatAnswerTimeout);
						if (answerBytes == null || !VerifyChatSessionAnswer(answerBytes, sessionKey, chat.Key))
						{
							await FailAsync(chat, AppResources.ChatPage_FailedToSendMessage, true);
							return;
						}

						// The next frame of the same connection is answered by the next notification.
					}

					// Step 2: 0x03, AES(Message), Client version, Timestamp
					using var aes = new AesGcm(sessionKey, 16);
					byte[] nonce = new byte[12];
					RandomNumberGenerator.Fill(nonce);
					byte[] plaintext = TrimToChatLimit(text, maxFrame - 41);
					if (plaintext.Length == 0)
					{
						await FailAsync(chat, AppResources.ChatPage_FailedToSendMessage, !isConnected);
						return;
					}
					byte[] ciphertext = new byte[plaintext.Length];
					byte[] tag = new byte[16];
					aes.Encrypt(nonce, plaintext, ciphertext, tag);
					byte[]? previousStep = chatCharacteristic.Value;
					byte[] frameStep2 = PackChatFrame(0x03, [.. nonce, .. ciphertext, .. tag], version, NextChatTimestamp(chat));
					if (!await WriteChatFrameAsync(chatCharacteristic, rsaService, frameStep2))
					{
						await FailAsync(chat, AppResources.ChatPage_FailedToSendMessage, !isConnected);
						return;
					}
					answerBytes = await WaitChatAnswerAsync(chatCharacteristic, previousStep, ChatAnswerTimeout);
					Debug.WriteLine($"[chat] step2 frameLen={frameStep2.Length} answer={Convert.ToHexString(answerBytes ?? Array.Empty<byte>())} len={answerBytes?.Length ?? 0} linkClosed={!IsPhysicalDeviceConnected(chat)}");
					if (answerBytes == null || !IsChatAnswerAccepted(answerBytes, chat))
					{
						await FailAsync(chat, AppResources.ChatPage_FailedToSendMessage, !isConnected);
						return;
					}
				}
				Post(() => Message?.Invoke(this, new ManagerMessageEventArgs(AppResources.ChatPage_MessageSentSuccessfully)));
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Chat message failed, reason: {ex.Message}");
				await FailAsync(chat, AppResources.ChatPage_FailedToSendMessage, !isConnected);
			}
			finally
			{
				await DetachChatAsync(chatCharacteristic);
				chat.IsBusy = false;
				LeaveOperation();
				if (tookQueue) chat.ReleaseQueue();
			}
		}

		/// <summary>
		/// Crops a message to the length the device shows (<c>CHAT_DATA_LIMIT</c>), without splitting a
		/// UTF-8 sequence.
		/// </summary>
		/// <summary>
		/// Crops a message to what fits into one frame, without splitting a UTF-8 sequence. The limit is
		/// the smaller of the RSA plaintext budget and the device side display limit (<c>CHAT_DATA_LIMIT</c>).
		/// </summary>
		private static byte[] TrimToChatLimit(byte[] text, int rsaBudget)
		{
			int limit = Math.Min(rsaBudget, ChatDataLimit);
			if (limit <= 0 || text.Length <= limit)
				return text;

			int length = limit;
			while (length > 0 && (text[length] & 0xC0) == 0x80)
				length--;
			return text.Take(length).ToArray();
		}
	}
}
