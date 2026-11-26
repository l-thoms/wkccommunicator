using WkcCommunicator.Utils;

namespace WkcCommunicator.Controls;

public partial class DisconnectedSign : ContentView
{
	private bool _isChat = false;
	public bool IsChat {
		get => _isChat;
		set
		{
			_isChat = value;
			// The attached property draws the icon and keeps it in sync with the app theme.
			IconImage.SetName(DisconnectImage, _isChat ? "chat_bubble" : "bluetooth_disabled");
			DisconnectLabel.Text = _isChat ? AppResources.DisconnectedSign_ChatDisabled : AppResources.DisconnectedSign_NoDeviceConnected;
		}
	}
	public DisconnectedSign()
	{
		InitializeComponent();
	}
}
