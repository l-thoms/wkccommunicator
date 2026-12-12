using CommunityToolkit.Mvvm.Messaging;
using WkcCommunicator.Utils.Ui;
using Plugin.BLE.Android;
using System.Diagnostics;
using System.Text;
using WkcCommunicator.Utils.Protocol;
using WkcCommunicator.Controls;
using WkcCommunicator.Types;

namespace WkcCommunicator;

public partial class MyDevicePage : ContentView
{
	private static MyDevicePage? _current = null;
	private AdapterManager Manager { get => AdapterManager.Current; }

	private bool IsBatteryUpdating { get; set; } = false;
	private bool IsKeyButtonSending { get; set; } = false;
	private byte KeyBacklog { get; set; } = 0;
	private bool IsLocking { get; set; } = false;
	private int LockBacklog{ get; set; } = -1;

	private async Task SendKeyCodeAsync(byte keyCode)
	{
		if (Manager.ConnectedDevice is not { } currentDevice) return;
		if (!await currentDevice.RequestQueue()) return;
		byte[]? keyResult = await Manager.SendCustomCommandAsync([(byte)CommandType.KeyCode, keyCode]);
		if (keyResult == null) Debug.WriteLine("Failed to send key code");
		currentDevice.ReleaseQueue();
	}

	private void ClearShortcutControls()
	{
		// Detach the views first: a disconnected view can no longer be removed from its layout, because
		// MAUI needs the MauiContext that dies with the handler.
		List<IView> children = [.. ShortcutTableLayout];
		ShortcutTableLayout.Clear();
		foreach (var child in children)
			child.DisconnectHandlers();
	}

	private async Task FetchShortcutsAsync()
	{
		if (Manager.ConnectedDevice is not { } currentDevice) return;
		if (!await currentDevice.RequestQueue()) return;
		byte[]? result = await Manager.SendCustomCommandAsync([(byte)CommandType.ReadShortcutTable]);
		if (result != null)
		{
			if (result.Length >= 1 && result[0] == 0)
			{
				byte[]? fetchResult = await Manager.GetCommandOutputAsync();
				currentDevice.ReleaseQueue();
				if (fetchResult == null) return;
				string fetchString = Encoding.UTF8.GetString(fetchResult);
				TableGroup[]? groups = Manager.ParseTableGroups(fetchString);
				if (groups is null) return;
				Dispatcher.Dispatch(() => DeviceTableUi.InsetTableToLayout(groups, ShortcutTableLayout, TableGroupType.Shortcut));
			}
			else currentDevice.ReleaseQueue();
		}
		else
		{
			currentDevice.ReleaseQueue();
			Debug.WriteLine("Failed to fetch shortcuts");
		}
	}

	private async Task UpdateManagerAsync()
	{
		// Events can arrive from the bluetooth thread: all view updates have to run on the UI thread.
		if (!MainThread.IsMainThread)
		{
			await MainThread.InvokeOnMainThreadAsync(UpdateManagerAsync);
			return;
		}


		if (Manager.ConnectedDevice == null)
		{
			MyDeviceDisconnectedSign.IsVisible = true;
			MyDeviceView.IsVisible = false;
			return;
		}
		var physicalDevice = AdapterManager.GetPhysicalDevice(Manager.ConnectedDevice);
		if (physicalDevice == null) return;
		MyDeviceDisconnectedSign.IsVisible = false;
		MyDeviceView.IsVisible = true;
		ClearShortcutControls();
		if (Manager.ConnectedDevice.ProtocolVersion != null && Manager.ConnectedDevice.ProtocolVersion[1] >= 1)
			await FetchShortcutsAsync();
	}

	private void Connected(object? sender, DeviceInfoEventArgs e)
	{
		Dispatcher.Dispatch(async () => await UpdateManagerAsync());
	}

	private void Disconnected(object? sender, DeviceInfoEventArgs e)
	{
		Dispatcher.Dispatch(async () => await UpdateManagerAsync());
	}

	private bool _isReloading;
	private bool _isReloadPending;

	private void ReloadRequested(object? sender, TableReloadEventArgs e)
	{
		if (e.Type != TableGroupType.Shortcut) return;

		ReloadShortcut(sender, EventArgs.Empty);
	}

	private void ReloadShortcut(object? sender, EventArgs e)
	{
		// The notifications can arrive from the bluetooth thread, but the table is a view tree.
		if (!MainThread.IsMainThread)
		{
			Dispatcher.Dispatch(() => ReloadShortcut(sender, e));
			return;
		}

		if (_isReloading)
		{
			// One reload is running already: run once more after it, instead of starting a second,
			// overlapping load that would append a second copy of every group.
			_isReloadPending = true;
			return;
		}

		Dispatcher.Dispatch(async () => await ReloadShortcutAsync());
	}

	private async Task ReloadShortcutAsync()
	{
		_isReloading = true;
		try
		{
			do
			{
				_isReloadPending = false;
				ClearShortcutControls();
				await FetchShortcutsAsync();
			}
			while (_isReloadPending);
		}
		finally
		{
			_isReloading = false;
		}
	}

	private void DetachHandlers()
	{
		Manager.Connected -= Connected;
		Manager.Disconnected -= Disconnected;
		DeviceTableUi.ReloadRequested -= ReloadRequested;
	}

	public MyDevicePage()
	{
		InitializeComponent();
		_current?.DetachHandlers();
		_current = this;

		// The Manager lives for the whole process, so the page has to follow it: subscribe first (events can
		// arrive at any time) and run the first load on the UI thread. Loading from a worker thread made
		// every view update in here hit the wrong thread, so the shortcut table stayed empty.

		// The Manager reports both directions separately; the page refreshes for either of them.
		Manager.Connected += Connected;
		Manager.Disconnected += Disconnected;
		DeviceTableUi.ReloadRequested += ReloadRequested;
		Dispatcher.Dispatch(async () => await UpdateManagerAsync());
	}

	private async void KeyButton_Clicked(object sender, EventArgs e)
	{
		byte keyCode =
			sender == KeyUpButton ? (byte)1 :
			sender == KeyLeftButton ? (byte)2 :
			sender == KeyRightButton ? (byte)3 :
			sender == KeyDownButton ? (byte)4 :
			sender == KeyOkButton ? (byte)5 :
			sender == KeyMenuButton ? (byte)6 :
			sender == KeyBackButton ? (byte)7 :
			(byte)0;
		if (IsKeyButtonSending)
		{
			KeyBacklog = keyCode;
			return;
		}
		IsKeyButtonSending = true;
		await SendKeyCodeAsync(keyCode);
		if(KeyBacklog != 0)
		{
			await SendKeyCodeAsync(KeyBacklog);
			KeyBacklog = 0;
		}
		 IsKeyButtonSending = false;
	}
}
