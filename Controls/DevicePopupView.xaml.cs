using CommunityToolkit.Maui.Extensions;
using WkcCommunicator.Types;
using WkcCommunicator.Utils.Ui;
using WkcCommunicator.Utils.Protocol;

namespace WkcCommunicator.Controls;


public partial class DevicePopupView : ContentView
{
	private WkcDeviceInfo? DeviceInfo { get; set; }
	private AdapterManager Manager { get => AdapterManager.Current; }
	private bool _isShowing = false;
	private Page? _parentPage = null;
	private bool _closed = false;

	public DevicePopupView()
	{
		InitializeComponent();
	}

	private void UpdateByDeviceInfo(WkcDeviceInfo deviceInfo)
	{
		DeviceInfo = deviceInfo;
		TitleGrid.BackgroundColor = DeviceVisuals.GetBackgroundColor(deviceInfo);
		TitleGrid.Shadow = new Shadow() { Radius = 8, Opacity = 0.5f, Brush = new SolidColorBrush(Colors.Black), Offset = new Point(0, 0) };
		DeviceNameLabel.TextColor = TitleGrid.BackgroundColor.GetLuma() > 0.5 ? Colors.Black : Colors.White;
		DeviceNameLabel.Text = deviceInfo.Name;
		OwnerLabel.Text = deviceInfo.Owner;
		CharacterLabel.Text = deviceInfo.Character;
		ManufacturerLabel.Text = deviceInfo.Manufacturer;
		ModelLabel.Text = deviceInfo.Model;
		PersonalSignatureLabel.Text = deviceInfo.PersonalSignature;
		ChatStatusLabel.Text = deviceInfo.ChatStatus switch
		{
			ChatStatus.Open => AppResources.DeviceLabel_Open,
			ChatStatus.Limited => AppResources.DeviceLabel_Limited,
			_ => AppResources.DeviceLabel_Disabled
		};
		ProtocolVersionLabel.Text = AdapterManager.VersionToString(deviceInfo.ProtocolVersion);
		MinimalSupportedVersionLabel.Text = deviceInfo.MinimalSupportedVersion == null? AppResources.DevicePopupView_None :
			AdapterManager.VersionToString(deviceInfo.MinimalSupportedVersion);
		MacAddressLabel.Text = AdapterManager.AddressToString(deviceInfo.Address);

		WarningGrid.IsVisible = true;
		if (deviceInfo.MinimalSupportedVersion != null && AdapterManager.CompareVersion(App.ProtocolVersion, deviceInfo.MinimalSupportedVersion) < 0)
		{
			WarningLabel.Text = AppResources.DevicePopupView_UnsupportedProtocolVersion;
		}
		else if (AdapterManager.CompareVersion(deviceInfo.MinimalSupportedVersion, deviceInfo.ProtocolVersion) > 0)
		{
			WarningLabel.Text = AppResources.DevicePopupView_HigherMinimalSupportedVersion;
		}
		else
		{
			WarningGrid.IsVisible = false;
		}

		ChatGrid.IsVisible = deviceInfo.ChatStatus is ChatStatus.Limited or ChatStatus.Open;
		if (deviceInfo.KeyType == KeyType.FullAccess)
		{
			if (Manager.ConnectedDevice == deviceInfo)
			{
				ConnectGrid.IsVisible = false;
				ReverifyGrid.IsVisible = false;
				DisconnectGrid.IsVisible = true;
				ReverifyChatGrid.IsVisible = false;
				ElevateGrid.IsVisible = false;
				DeleteGrid.IsVisible = true;
			}
			else
			{
				ConnectGrid.IsVisible = true;
				ReverifyGrid.IsVisible = true;
				DisconnectGrid.IsVisible = false;
				ReverifyChatGrid.IsVisible = false;
				ElevateGrid.IsVisible = false;
				DeleteGrid.IsVisible = true;
			}
		}
		else if (deviceInfo.KeyType == KeyType.ChatOnly)
		{
			ConnectGrid.IsVisible = false;
			ReverifyGrid.IsVisible = false;
			DisconnectGrid.IsVisible = false;
			ReverifyChatGrid.IsVisible = deviceInfo.ChatStatus == ChatStatus.Limited;
			ElevateGrid.IsVisible = true;
			DeleteGrid.IsVisible = true;
		}
		else
		{
			ConnectGrid.IsVisible = true;
			ReverifyGrid.IsVisible = false;
			DisconnectGrid.IsVisible = false;
			ReverifyChatGrid.IsVisible = false;
			ElevateGrid.IsVisible = false;
			DeleteGrid.IsVisible = false;
		}
	}

	public async Task ShowAsync(Page parent, WkcDeviceInfo? deviceInfo)
	{
		if (deviceInfo == null || _isShowing) return;

		_isShowing = true;
		try
		{
			_parentPage = parent;
			UpdateByDeviceInfo(deviceInfo);
			_closed = false;
			await App.ShowCommonPopupAsync(parent, this);
		}
		finally
		{
			_isShowing = false;
		}
	}

	private async Task CloseAsync()
	{
		if (_closed) return;

		_closed = true;
		await App.ClosePopupSafeAsync(_parentPage);
	}

	private async void ConnectButton_Clicked(object sender, EventArgs e)
	{
		await CloseAsync();
		await Manager.ConnectDeviceAsync(DeviceInfo);
	}

	private async void ReverifyButton_Clicked(object sender, EventArgs e)
	{
		await CloseAsync();
		await Manager.ConnectDeviceAsync(DeviceInfo, true);
	}

	private async void DisconnectButton_Clicked(object sender, EventArgs e)
	{
		await CloseAsync();
		await Manager.DisconnectToDeviceForce(DeviceInfo);
	}

	private async void ChatButton_Clicked(object sender, EventArgs e)
	{
		await CloseAsync();
		await Manager.StartChatAsync(DeviceInfo);
	}

	private async void ReverifyChatButton_Clicked(object sender, EventArgs e)
	{
		await CloseAsync();
		await Manager.StartChatAsync(DeviceInfo, true);
	}

	private async void ElevateButton_Clicked(object sender, EventArgs e)
	{
		await CloseAsync();
		await Manager.ConnectDeviceAsync(DeviceInfo);
		await Manager.DisconnectToDeviceForce(DeviceInfo);
	}

	private async void DeleteButton_Clicked(object sender, EventArgs e)
	{
		await CloseAsync();
		if (_parentPage != null && DeviceInfo != null)
		await DevicePopupActions.ShowDeletePopupAsync(_parentPage, DeviceInfo);
	}
}
