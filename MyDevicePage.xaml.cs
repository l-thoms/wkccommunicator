using CommunityToolkit.Mvvm.Messaging;
using Plugin.BLE.Android;
using System.Diagnostics;
using System.Text;
using WkcCommunicator.Utils;
using WkcCommunicator.Controls;
using WkcCommunicator.Types;

namespace WkcCommunicator;

public partial class MyDevicePage : ContentPage
{
	private bool IsBatteryUpdating { get; set; } = false;
	private bool IsKeyButtonSending { get; set; } = false;
	private byte KeyBacklog { get; set; } = 0;
	private bool IsLocking { get; set; } = false;
	private int LockBacklog{ get; set; } = -1;

	private async Task SendKeyCodeAsync(byte keyCode)
	{
		var manager = AdapterManager.Current;
		if (!await manager.RequestQueue()) return;
		byte[]? keyResult = await manager.SendCustomCommandAsync([(byte)CommandType.KeyCode, keyCode]);
		if (keyResult == null) Debug.WriteLine("Failed to send key code");
		manager.ReleaseQueue();
	}

	void ClearShortcutControls()
	{
		foreach (var child in ShortcutTableLayout)
			child.DisconnectHandlers();
		ShortcutTableLayout.Clear();
	}

	private async Task FetchShortcutsAsync()
	{
		var manager = AdapterManager.Current;
		if (manager.ConnectedDevice == null) return;
		if (!await manager.RequestQueue()) return;
		byte[]? result = await manager.SendCustomCommandAsync([(byte)CommandType.ReadShortcutTable]);
		if (result != null)
		{
			if (result.Length >= 1 && result[0] == 0)
			{
				byte[]? fetchResult = await manager.GetCommandOutputAsync();
				manager.ReleaseQueue();
				if (fetchResult == null) return;
				string fetchString = Encoding.UTF8.GetString(fetchResult);
				TableGroup[]? groups = manager.ParseTableGroups(fetchString);
				if (groups is null) return;
				manager.InsetTableToLayout(groups, ShortcutTableLayout, TableGroupType.Shortcut);
			}
			else manager.ReleaseQueue();
		}
		else
		{
			manager.ReleaseQueue();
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

		var manager = AdapterManager.Current;
		if (manager.ConnectedDevice == null)
		{
			MyDeviceDisconnectedSign.IsVisible = true;
			MyDeviceView.IsVisible = false;
			return;
		}
		var physicalDevice = AdapterManager.GetPhysicalDevice(manager.ConnectedDevice);
		if (physicalDevice == null) return;
		MyDeviceDisconnectedSign.IsVisible = false;
		MyDeviceView.IsVisible = true;
		ClearShortcutControls();
		if (manager.ConnectedDevice.ProtocolVersion != null && manager.ConnectedDevice.ProtocolVersion[1] >= 1)
			await FetchShortcutsAsync();
	}

	public MyDevicePage()
	{
		InitializeComponent();

		// The manager lives for the whole process, so the page has to follow it: subscribe first (events can
		// arrive at any time) and run the first load on the UI thread. Loading from a worker thread made
		// every view update in here hit the wrong thread, so the shortcut table stayed empty.
		var manager = AdapterManager.Current;
			// The manager reports both directions separately; the page refreshes for either of them.
			manager.Connected += (_, _) => Dispatcher.Dispatch(async () => await UpdateManagerAsync());
			manager.Disconnected += (_, _) => Dispatcher.Dispatch(async () => await UpdateManagerAsync());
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
