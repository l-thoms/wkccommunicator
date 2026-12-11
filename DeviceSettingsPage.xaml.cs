using CommunityToolkit.Mvvm.Messaging;
using WkcCommunicator.Utils.Ui;
using Newtonsoft.Json;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using WkcCommunicator.Utils.Protocol;
using WkcCommunicator.Controls;
using WkcCommunicator.Types;

namespace WkcCommunicator;

public partial class DeviceSettingsPage : ContentView
{
	private static DeviceSettingsPage? _current = null;
	private AdapterManager Manager { get => AdapterManager.Current; }

	private void ClearSettingsControls()
	{
		// Detach the views first: a disconnected view can no longer be removed from its layout, because
		// MAUI needs the MauiContext that dies with the handler.
		List<IView> children = [.. SettingsTableLayout];
		SettingsTableLayout.Clear();
		foreach (var child in children)
			child.DisconnectHandlers();
	}

	private async Task UpdateBasicInformation()
	{
		ClearSettingsControls();
		if (Manager.ConnectedDevice == null) return;
		if (Manager.ConnectedDevice.ProtocolVersion == null || Manager.ConnectedDevice.ProtocolVersion[1] == 0)
		{
			LegacySettingsBorder.IsVisible = true;
			DeviceNameEntry.Text = Manager.ConnectedDevice.Name;
			OwnerEntry.Text = Manager.ConnectedDevice.Owner;
			CharacterEntry.Text = Manager.ConnectedDevice.Character;
			ManufacturerEntry.Text = Manager.ConnectedDevice.Manufacturer;
		}
		else
		{
			LegacySettingsBorder.IsVisible = false;
			await FetchSettingsAsync();
		}
	}

	private async Task FetchSettingsAsync()
	{
		if (Manager.ConnectedDevice is not { } currentDevice) return;
		if (!await currentDevice.RequestQueue()) return;
		byte[]? result = await Manager.SendCustomCommandAsync([(byte)CommandType.ReadSettingsTable]);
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
				Dispatcher.Dispatch(() => DeviceTableUi.InsetTableToLayout(groups, SettingsTableLayout, TableGroupType.Settings));
			}
			else currentDevice.ReleaseQueue();
		}
		else
		{
			currentDevice.ReleaseQueue();
			Debug.WriteLine("Failed to fetch settings");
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
			DeviceSettingsDisconnectedSign.IsVisible = true;
			DeviceSettingsView.IsVisible = false;
			DeviceNameEntry.ClearValue(Entry.TextProperty);
			OwnerEntry.ClearValue(Entry.TextProperty);
			CharacterEntry.ClearValue(Entry.TextProperty);
			ManufacturerEntry.ClearValue(Entry.TextProperty);
			return;
		}
		var physicalDevice = AdapterManager.GetPhysicalDevice(Manager.ConnectedDevice);
		if (physicalDevice == null) return;
		DeviceSettingsDisconnectedSign.IsVisible = false;
		DeviceSettingsView.IsVisible = true;
		await UpdateBasicInformation();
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
		if (e.Type != TableGroupType.Settings) return;

		ReloadSettings(sender, EventArgs.Empty);
	}

	private void ReloadSettings(object? sender, EventArgs e)
	{
		// The notifications can arrive from the bluetooth thread, but the table is a view tree.
		if (!MainThread.IsMainThread)
		{
			Dispatcher.Dispatch(() => ReloadSettings(sender, e));
			return;
		}

		if (_isReloading)
		{
			// One reload is running already: run once more after it, instead of starting a second,
			// overlapping load that would append a second copy of every group.
			_isReloadPending = true;
			return;
		}

		Dispatcher.Dispatch(async () => await ReloadSettingsAsync());
	}

	private async Task ReloadSettingsAsync()
	{
		_isReloading = true;
		try
		{
			do
			{
				_isReloadPending = false;
				ClearSettingsControls();
				await FetchSettingsAsync();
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

	public DeviceSettingsPage()
	{
		InitializeComponent();
		_current?.DetachHandlers();
		_current = this;

		// The Manager lives for the whole process, so the page has to follow it: subscribe first (events can
		// arrive at any time) and run the first load on the UI thread. Loading from a worker thread made
		// every view update in here hit the wrong thread, so the settings table stayed empty.

		// The Manager reports both directions separately; the page refreshes for either of them.
		Manager.Connected += Connected;
		Manager.Disconnected += Disconnected;
		// A whole table update (for example after the language changed on the device) is reported with the
		// reload event; without this subscription the table was only cleared and never loaded again.
		DeviceTableUi.ReloadRequested += ReloadRequested;
		Dispatcher.Dispatch(async () => await UpdateManagerAsync());
	}

	private async Task UploadSettingsAsync<TVal>(string key, TVal value) where TVal : notnull
	{
		if (Manager.ConnectedDevice is not { } currentDevice) return;
		JsonObject jObject = new JsonObject();
		JsonValue? jValue = JsonValue.Create(value);
		if (jValue == null) return;
		jObject.Add(key, jValue);
		string jsonResult = jObject.ToJsonString();
		byte[] sendResult = new byte[Encoding.UTF8.GetByteCount(jsonResult) + 1];
		sendResult[0] = (byte)CommandType.WriteSettings;
		Buffer.BlockCopy(Encoding.UTF8.GetBytes(jsonResult), 0, sendResult, 1, sendResult.Length - 1);
		if (!await currentDevice.RequestQueue()) return;
		if (await Manager.SendCustomCommandAsync(sendResult) == null)
			Debug.WriteLine("Failed to send settings");
		currentDevice.ReleaseQueue();
	}

	private async void LegacyTextChanged(object sender, TextChangedEventArgs e)
	{
		if (Manager.ConnectedDevice == null) return;
		if (Manager.ConnectedDevice.ProtocolVersion != null && Manager.ConnectedDevice.ProtocolVersion[1] != 0) return;
		string key = "";
		string value = "";
		Entry? entry = sender as Entry;
		if (entry != null)
			value = entry.Text ?? "";
		if (entry == DeviceNameEntry)
		{
			while (Encoding.UTF8.GetByteCount(value) > 30)
				value = value.Substring(0, value.Length - 1);
			key = "device_name";
			Manager.ConnectedDevice.Name = value;
		}
		else if (entry == OwnerEntry)
		{
			key = "owner";
			Manager.ConnectedDevice.Owner = value;
		}
		else if (entry == CharacterEntry)
		{
			key = "character";
			Manager.ConnectedDevice.Character = value;
		}
		else if (entry == ManufacturerEntry)
		{
			key = "manufacturer";
			Manager.ConnectedDevice.Manufacturer = value;
		}
		await UploadSettingsAsync(key, value);
		Manager.SaveDevicePreference();
	}

	private async void DisconnectButton_Clicked(object sender, EventArgs e)
	{
		await Manager.DisconnectToDeviceForce(Manager.ConnectedDevice);
	}

	private async void DeleteDeviceButton_Clicked(object sender, EventArgs e)
	{
		if (Manager.ConnectedDevice == null) return;
		if (RootPage.Current is not { } parent) return;
		await DevicePopupActions.ShowDeletePopupAsync(parent, Manager.ConnectedDevice!);
	}
}
