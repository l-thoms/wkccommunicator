namespace WkcCommunicator.Controls;

public partial class DisconnectedSign : ContentView
{
	private bool _isChat = false;
	public bool IsChat {
		get => _isChat;
		set
		{
			_isChat = value;
			if (_isChat)
			{
				DisconnectImage.SetAppTheme(Image.SourceProperty, "chat_disabled.png", "bluetooth_disabled_dark.png");
				DisconnectLabel.Text = AppResources.DisconnectedSign_ChatDisabled;
			}
			else
			{
				DisconnectImage.SetAppTheme(Image.SourceProperty, "bluetooth_disabled.png", "bluetooth_disabled_dark.png");
				DisconnectLabel.Text = AppResources.DisconnectedSign_NoDeviceConnected;
			}
		}
	}
	public DisconnectedSign()
	{
		InitializeComponent();
	}
}