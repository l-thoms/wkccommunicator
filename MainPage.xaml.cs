using CommunityToolkit.Maui.Alerts;
using WkcCommunicator.Utils.Ui;
using CommunityToolkit.Mvvm.Messaging;
using WkcCommunicator.Controls;
using WkcCommunicator.Types;
using WkcCommunicator.Utils.Protocol;

namespace WkcCommunicator
{
	/// <summary>
	/// The device page. Scanning, the advertisement protocol and the connection flow live in
	/// <see cref="AdapterManager"/>; this page only builds the device rows and follows the events of the
	/// manager, so protocol changes do not have to be made here.
	/// </summary>
	public partial class MainPage : ContentView
	{
		// The page of the activity that is running. Android can destroy and recreate the activity while
		// the process keeps running, which builds a new MainPage; that page takes over the process wide
		// manager (see AdapterManager.Current) and stops the previous page from acting on the UI that
		// no longer exists.
		private static MainPage? s_current;

		private readonly AdapterManager manager = AdapterManager.Current;

	// Guards the device menu: one popup at a time, and a tap that arrives while the previous one is
	// closing is ignored instead of being shown on top of it.
	private DateTime _deviceMenuShownAt = DateTime.MinValue;

	// How long a tap on a card is ignored after the menu was opened.
	private static readonly TimeSpan DeviceMenuGuard = TimeSpan.FromSeconds(1);

		private IReadOnlyList<IView> AllViews
		{
			get =>  [.. MyDeviceLayout, .. ChatOnlyDeviceLayout, .. NearbyDeviceLayout];
		}

		public MainPage()
		{
			InitializeComponent();

			s_current?.DetachHandlers();
			s_current = this;
			manager.ResetTimestamps();

			// A page that is built again means the previous window is gone: its popup (if any) will never
			// report a dismissal, so the popup lease it held is dropped here.
			App.ResetPopupLease();

			WeakReferenceMessenger.Default.Register<object, string>(this, "DeviceInfoUpdateRequest", (_, _) => ListSavedDevices());

			manager.Connected += Manager_Connected;
			manager.Disconnected += Manager_Disconnected;
			manager.DeviceDiscovered += Manager_DeviceDiscovered;
			manager.DeviceUndiscovered += Manager_DeviceUndiscovered;
			manager.DeviceDeleted += Manager_DeviceDeleted;
			manager.Message += Manager_Message;
			manager.PairingRequested += Manager_PairingRequested;
			manager.ConnectingChanged += Manager_ConnectingChanged;
			manager.ChatStarted += Manager_ChatStarted;
			
			PageLoaded();
		}

		/// <summary>
		/// Stops this page from listening to the manager. Used when a recreated activity builds a new
		/// MainPage: the old page would otherwise keep updating the views of a UI that no longer exists.
		/// </summary>
		private void DetachHandlers()
		{
			manager.Connected -= Manager_Connected;
			manager.Disconnected -= Manager_Disconnected;
			manager.DeviceDiscovered -= Manager_DeviceDiscovered;
			manager.DeviceUndiscovered -= Manager_DeviceUndiscovered;
			manager.DeviceDeleted -= Manager_DeviceDeleted;
			manager.Message -= Manager_Message;
			manager.PairingRequested -= Manager_PairingRequested;
			manager.ConnectingChanged -= Manager_ConnectingChanged;
			manager.ChatStarted -= Manager_ChatStarted;
			WeakReferenceMessenger.Default.UnregisterAll(this);
		}

		#region saved devices

		private void ListSavedDevices()
		{

			// Remove labels of devices that are no longer saved.
			void CheckLayout(StackBase layout, IEnumerable<WkcDeviceInfo> savedDevices, bool isConnect)
			{
				for (int i = layout.Count - 1; i >= 0; i--)
				{
					if (layout[i] is not DeviceLabel deviceLabel)
					{
						layout.RemoveAt(i);
						continue;
					}

					bool isValid = false;
					foreach (WkcDeviceInfo device in savedDevices)
					{
						if (!ReferenceEquals(device, deviceLabel.DeviceInfo))
							continue;

						isValid = true;
						if (isConnect)
							deviceLabel.IsConnected = ReferenceEquals(manager.ConnectedDevice, deviceLabel.DeviceInfo);
						break;
					}

					if (!isValid && deviceLabel.IsFrozen)
					{
						// Kept while its device is being connected or verified; RemovePendingLabels drops it afterwards.
						deviceLabel.RemovalPending = true;
					}
					else if (!isValid)
					{
						layout.RemoveAt(i);
						deviceLabel.DisconnectHandlers();
					}
				}
				// Add labels of saved devices that are not listed yet.
				foreach (WkcDeviceInfo device in savedDevices)
				{
					bool isDeviceListed = false;
					foreach (IView control in layout)
					{
						if (control is DeviceLabel deviceLabel && ReferenceEquals(deviceLabel.DeviceInfo, device))
						{
							isDeviceListed = true;
							break;
						}
					}

					if (isDeviceListed)
						continue;

					DeviceLabel created = CreateDeviceLabel(device);
					created.IsSaved = true;
					layout.Add(created);
				}
			}
			CheckLayout(MyDeviceLayout, manager.SavedDevices!, true);
			CheckLayout(ChatOnlyDeviceLayout, manager.ChatOnlyDevices!, false);
		}

		private void ResetSignal()
		{
			foreach (IView control in MyDeviceLayout)
			{
				if (control is not DeviceLabel deviceLabel || deviceLabel.DeviceInfo == null)
					continue;

				deviceLabel.DeviceInfo.Signal = -1;
				deviceLabel.Update();
			}
		}

		/// <summary>Rebuilds the cards after the preferences changed in another window.</summary>
		public void RefreshContent() => UpdateLayout();

		private void UpdateLayout()
		{
			foreach (IView view in AllViews)
			{
				if (view is DeviceLabel deviceLabel)
					deviceLabel.Update();
			}
		}

		private void UpdateConnectionState()
		{
			foreach (IView view in AllViews)
			{
				if (view is not DeviceLabel deviceLabel)
					continue;

				deviceLabel.IsConnected = ReferenceEquals(deviceLabel.DeviceInfo, manager.ConnectedDevice);
				deviceLabel.IsConnecting = ReferenceEquals(deviceLabel.DeviceInfo, manager.ConnectingDevice);
			}
		}

		private DeviceLabel CreateDeviceLabel(WkcDeviceInfo deviceInfo)
		{
			DeviceLabel deviceLabel = new(deviceInfo)
			{
				// Rows built for an already connected device (for example after the app re-created its UI)
				// have to show that connection instead of waiting for a connection event.
				IsConnected = ReferenceEquals(manager.ConnectedDevice, deviceInfo),
			// A row built while this device is being connected shows the ellipsis right away.
			IsConnecting = ReferenceEquals(manager.ConnectingDevice, deviceInfo),
			};

			deviceLabel.Selected += DeviceLabel_Selected;
			return deviceLabel;
		}

		#endregion

		#region manager events

		private void Manager_ConnectingChanged(object? sender, EventArgs e)
		{
			foreach (IView view in AllViews)
			{
				if (view is not DeviceLabel deviceLabel)
					continue;

				// The manager reports which device is being connected: only that row shows the ellipsis,
				// and only that row is kept on the page while the operation runs.
				bool isConnecting = ReferenceEquals(manager.ConnectingDevice, deviceLabel.DeviceInfo);
				deviceLabel.IsConnecting = isConnecting;
				deviceLabel.IsFrozen = isConnecting;
			}

			// Rows whose device disappeared during that window are removed once it is over.
			RemovePendingLabels();
		}

		/// <summary>Removes rows that were kept only because their device was being connected or verified.</summary>
		private void RemovePendingLabels()
		{
			foreach (StackBase layout in new StackBase[] { NearbyDeviceLayout, ChatOnlyDeviceLayout, MyDeviceLayout })
			{
				for (int i = layout.Count - 1; i >= 0; i--)
				{
					if (layout[i] is not DeviceLabel deviceLabel)
						continue;
					if (!deviceLabel.RemovalPending || deviceLabel.IsFrozen)
						continue;

					layout.RemoveAt(i);
					deviceLabel.DisconnectHandlers();
				}
			}
		}

		private void Manager_Connected(object? sender, DeviceInfoEventArgs e)
		{
			WkcDeviceInfo? deviceInfo = e.DeviceInfo;
			if (deviceInfo != null)
			{
				DeviceLabel? deviceLabel = FindLabel(deviceInfo);
				if (deviceLabel != null)
				{
					// A device that just connected is saved by the manager: move its row to "my devices".
					// A removal that was postponed while the connection ran is obsolete.
					deviceLabel.RemovalPending = false;
					deviceLabel.IsFrozen = false;
					deviceLabel.IsSaved = true;

					NearbyDeviceLayout.Remove(deviceLabel);
					ChatOnlyDeviceLayout.Remove(deviceLabel);
					MyDeviceLayout.Remove(deviceLabel);
					MyDeviceLayout.Insert(0, deviceLabel);
					deviceLabel.Update();
				}
			}

			UpdateConnectionState();
		}

		private void Manager_Disconnected(object? sender, DeviceInfoEventArgs e)
		{
			WkcDeviceInfo? deviceInfo = e.DeviceInfo;
			if (deviceInfo != null)
			{
				deviceInfo.Signal = -1;
				FindLabel(deviceInfo)?.Update();
			}

			UpdateConnectionState();
		}

		private void Manager_DeviceDiscovered(object? sender, DeviceInfoEventArgs e)
		{
			if (e.DeviceInfo == null)
				return;

			UpdateUiFromDevice(e.DeviceInfo);
		}

		private void Manager_DeviceUndiscovered(object? sender, DeviceInfoEventArgs e)
		{
			WkcDeviceInfo? deviceInfo = e.DeviceInfo;
			if (deviceInfo == null)
				return;

			for (int i = NearbyDeviceLayout.Count - 1; i >= 0; i--)
			{
				if (NearbyDeviceLayout[i] is not DeviceLabel deviceLabel)
					continue;
				if (!ReferenceEquals(deviceLabel.DeviceInfo, deviceInfo))
					continue;

				if (deviceLabel.IsFrozen)
				{
					// Frozen for a running connection or verification: remove it when that operation ends.
					deviceLabel.RemovalPending = true;
					continue;
				}

				NearbyDeviceLayout.RemoveAt(i);
				deviceLabel.DisconnectHandlers();
			}

			FindLabel(deviceInfo)?.Update();
		}

		private async void Manager_DeviceDeleted(object? sender, DeviceInfoEventArgs e)
		{
			if (FindLabel(e.DeviceInfo) is DeviceLabel deviceLabel)
			{
				if (deviceLabel.IsFrozen)
				{
					// Deleted while a connection or verification is running: drop the row afterwards.
					deviceLabel.RemovalPending = true;
				}
				else if (deviceLabel.Parent is StackBase stack)
					stack.Remove(deviceLabel);
			}
			await ScanAsync();
		}

		private async void Manager_Message(object? sender, ManagerMessageEventArgs e) =>
			await Toast.Make(e.Message).Show();

		private async void Manager_PairingRequested(object? sender, PairingRequestedEventArgs e)
		{
			try
			{
				if (RootPage.Current is not { } host)
					throw new InvalidOperationException("The page of the window is not built.");

				(bool Confirmed, int Key) result = await DevicePopupActions.ShowPairingPopupAsync(host);
				e.Result.TrySetResult(result);
			}
			catch
			{
				e.Result.TrySetResult((false, -1));
			}
		}

		private async void Manager_ChatStarted(object? sender, DeviceInfoEventArgs e)
		{
			if (e.DeviceInfo == null) return;
			if (e.DeviceInfo.KeyType == KeyType.ChatOnly)
			{
				// The row may be gone already (the device left the scan while the application ran), so the
				// move is only done for a row that is still on the page.
				if (FindLabel(e.DeviceInfo) is DeviceLabel currentLabel)
				{
					NearbyDeviceLayout.Remove(currentLabel);
					MyDeviceLayout.Remove(currentLabel);
					ChatOnlyDeviceLayout.Remove(currentLabel);
					ChatOnlyDeviceLayout.Insert(0, currentLabel);
					currentLabel.Update();
				}
			}
			if (RootPage.Current is { } root)
			{
				root.Select(1);
			}
		}

		/// <summary>Puts a device on the page, in the saved list or in the nearby list.</summary>
		private void UpdateUiFromDevice(WkcDeviceInfo deviceInfo)
		{
			bool isDeviceSaved = manager.SavedOrChatOnlyDevices
				.Any(saved => ReferenceEquals(saved, deviceInfo));

			DeviceLabel? deviceLabel = null;
			if (isDeviceSaved)
			{
				deviceLabel = FindLabel(deviceInfo, [.. MyDeviceLayout, .. ChatOnlyDeviceLayout]);
			}
			else
			{
				deviceLabel = FindLabel(deviceInfo, NearbyDeviceLayout.AsEnumerable());
				if (deviceLabel == null)
				{
					deviceLabel = CreateDeviceLabel(deviceInfo);
					NearbyDeviceLayout.Add(deviceLabel);
				}
			}

			deviceLabel?.Update();
		}

		private DeviceLabel? FindLabel(WkcDeviceInfo? deviceInfo) =>
			FindLabel(deviceInfo, [.. MyDeviceLayout, .. ChatOnlyDeviceLayout, .. NearbyDeviceLayout]);

		private DeviceLabel? FindLabel(WkcDeviceInfo? deviceInfo, IEnumerable<IView> views)
		{
			if (deviceInfo == null) return null;

			foreach (IView view in views)
			{
				if (view is DeviceLabel deviceLabel && ReferenceEquals(deviceLabel.DeviceInfo, deviceInfo))
					return deviceLabel;
			}

			return null;
		}

		#endregion

		private async Task ConnectDeviceByLabel(DeviceLabel deviceLabel, bool reverify = false)
		{
			if (deviceLabel.DeviceInfo == null || manager.IsConnecting)
				return;

			await manager.ConnectDeviceAsync(deviceLabel.DeviceInfo, reverify);
		}

		private async void DeviceLabel_Selected(object? sender, DeviceSelectedEventArgs e)
		{
			if (e.DeviceInfo == null || manager.IsConnecting)
				return;

			// A tap that lands while the previous menu is still closing must not open a second popup (that
			// used to tear the popup window down). The guard is a timestamp instead of a flag, so it expires
			// by itself and a popup that never reports its dismissal cannot block the menu forever.
			if (DateTime.UtcNow - _deviceMenuShownAt < DeviceMenuGuard)
				return;

			_deviceMenuShownAt = DateTime.UtcNow;
			if (RootPage.Current is { } parent)
				await new DevicePopupView().ShowAsync(parent, e.DeviceInfo);
		}

		private async Task ScanAsync()
		{
			try
			{
				if (!await manager.ScanAsync())
					await Toast.Make(AppResources.MainPage_PermissionNotEnabled).Show();
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"Scan failed: {ex.Message}");
			}
		}

		private async void PageLoaded()
		{
			ListSavedDevices();
			ResetSignal();
			UpdateLayout();
			await ScanAsync();
		}

		private async void RefreshView_Refreshing(object sender, EventArgs e)
		{
			MainRefreshView.IsRefreshing = false;
			await ScanAsync();
		}

		private async void CheckNavigated()
		{
			ListSavedDevices();
			UpdateLayout();
			await ScanAsync();
		}

		/// <summary>Called when this view is shown again: the devices and the preferences are re-read.</summary>
		public void OnShown()
		{
			CheckNavigated();
		}

		private bool _isListeningPreference;

		/// <summary>
		/// Follows the preferences that change the list of devices. The event belongs to the preferences, not to the
		/// page that edits them, so the page is created and closed without anyone subscribing or unsubscribing.
		/// </summary>
		public void StartListenPreference()
		{
			if (_isListeningPreference)
				return;

			_isListeningPreference = true;
			AppPreference.Current.Changed += OnPreferenceChanged;
		}

		private void OnPreferenceChanged(object? sender, PreferenceChangedEventArgs e)
		{
			if (e.Area is PreferenceArea.Appearance or PreferenceArea.CardTitle
				or PreferenceArea.CardStyle or PreferenceArea.CardElements)
				CheckNavigated();
		}
	}
}
