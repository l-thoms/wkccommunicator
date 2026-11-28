using CommunityToolkit.Mvvm.Messaging;
using Newtonsoft.Json;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using WkcCommunicator.Utils;
using WkcCommunicator.Controls;
using WkcCommunicator.Types;

namespace WkcCommunicator;

public partial class DeviceSettingsPage : ContentPage
{
	private async Task UpdateBasicInformation()
	{
		var manager = AdapterManager.Current;
		foreach (var child in SettingsTableLayout)
			child.DisconnectHandlers();
		SettingsTableLayout.Clear();
		if (manager.ConnectedDevice == null) return;
		if (manager.ConnectedDevice.ProtocolVersion == null || manager.ConnectedDevice.ProtocolVersion[1] == 0)
		{
			LegacySettingsBorder.IsVisible = true;
			DeviceNameEntry.Text = manager.ConnectedDevice.Name;
			OwnerEntry.Text = manager.ConnectedDevice.Owner;
			CharacterEntry.Text = manager.ConnectedDevice.Character;
			ManufacturerEntry.Text = manager.ConnectedDevice.Manufacturer;
		}
		else
		{
			LegacySettingsBorder.IsVisible = false;
			await FetchSettingsAsync();
		}
	}

	private async Task FetchSettingsAsync()
	{
		var manager = AdapterManager.Current;
		if (!await manager.RequestQueue()) return;
		byte[]? result = await manager.SendCustomCommandAsync([(byte)CommandType.ReadSettingsTable]);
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
				manager.InsetTableToLayout(groups, SettingsTableLayout, TableGroupType.Settings);
			}
			else manager.ReleaseQueue();
		}
		else
		{
			manager.ReleaseQueue();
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

		var manager = AdapterManager.Current;
		if (manager.ConnectedDevice == null)
		{
			DeviceSettingsDisconnectedSign.IsVisible = true;
			DeviceSettingsView.IsVisible = false;
			DeviceNameEntry.ClearValue(Entry.TextProperty);
			OwnerEntry.ClearValue(Entry.TextProperty);
			CharacterEntry.ClearValue(Entry.TextProperty);
			ManufacturerEntry.ClearValue(Entry.TextProperty);
			return;
		}
		var physicalDevice = AdapterManager.GetPhysicalDevice(manager.ConnectedDevice);
		if (physicalDevice == null) return;
		DeviceSettingsDisconnectedSign.IsVisible = false;
		DeviceSettingsView.IsVisible = true;
		await UpdateBasicInformation();
	}

	public DeviceSettingsPage()
	{
		InitializeComponent();

		// The manager lives for the whole process, so the page has to follow it: subscribe first (events can
		// arrive at any time) and run the first load on the UI thread. Loading from a worker thread made
		// every view update in here hit the wrong thread, so the settings table stayed empty.
		var manager = AdapterManager.Current;
			// The manager reports both directions separately; the page refreshes for either of them.
			manager.Connected += (_, _) => Dispatcher.Dispatch(async () => await UpdateManagerAsync());
			manager.Disconnected += (_, _) => Dispatcher.Dispatch(async () => await UpdateManagerAsync());
		Dispatcher.Dispatch(async () => await UpdateManagerAsync());
	}

	private async Task UploadSettingsAsync<TVal>(string key, TVal value) where TVal : notnull
	{
		var manager = AdapterManager.Current;
		if (manager.ConnectedDevice == null) return;
		JsonObject jObject = new JsonObject();
		JsonValue? jValue = JsonValue.Create(value);
		if (jValue == null) return;
		jObject.Add(key, jValue);
		string jsonResult = jObject.ToJsonString();
		byte[] sendResult = new byte[Encoding.UTF8.GetByteCount(jsonResult) + 1];
		sendResult[0] = (byte)CommandType.WriteSettings;
		Buffer.BlockCopy(Encoding.UTF8.GetBytes(jsonResult), 0, sendResult, 1, sendResult.Length - 1);
		if (!await manager.RequestQueue()) return;
		byte[]? settingsResult = await manager.SendCustomCommandAsync(sendResult);
		if (settingsResult == null) Debug.WriteLine("Failed to send settings");
		manager.ReleaseQueue();
	}

	private async void LegacyTextChanged(object sender, TextChangedEventArgs e)
	{
		var manager = AdapterManager.Current;
		if (manager.ConnectedDevice == null) return;
		if (manager.ConnectedDevice.ProtocolVersion != null && manager.ConnectedDevice.ProtocolVersion[1] != 0) return;
		string key = "", value = "";
		var entry = sender as Entry;
		if (entry != null) value = entry.Text;
		if (entry == DeviceNameEntry) // Limit name to 30 bytes
		{
			while (Encoding.UTF8.GetByteCount(value) > 30)
				value = value.Substring(0, value.Length - 1);
			key = "device_name";
			manager.ConnectedDevice.Name = value;
		}
		else if(entry == OwnerEntry)
		{
			key = "owner";
			manager.ConnectedDevice.Owner = value;
		}
		else if(entry == CharacterEntry)
		{
			key = "character";
			manager.ConnectedDevice.Character = value;
		}
		else if(entry == ManufacturerEntry)
		{
			key = "manufacturer";
			manager.ConnectedDevice.Manufacturer = value;
		}
		await UploadSettingsAsync(key, value);
		manager.SaveDevicePreference();
	}

	private async void DisconnectButton_Clicked(object sender, EventArgs e)
	{
		var manager = AdapterManager.Current;
		await manager.DisconnectToDeviceForce(manager.ConnectedDevice);
	}

	private async void DeleteDeviceButton_Clicked(object sender, EventArgs e)
	{
		var manager = AdapterManager.Current;
		if (manager.ConnectedDevice != null)
			await manager.ShowDeletePopupAsync(this, manager.ConnectedDevice);
	}
}
