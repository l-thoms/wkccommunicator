using WkcCommunicator.Utils.Protocol;

namespace WkcCommunicator.Controls;

public partial class DisconnectedSign : ContentView
{
	private bool _isChat = false;
	public bool IsChat {
		get => _isChat;
		set
		{
			_isChat = value;

			// Each state has its own image: an image whose name is swapped in code would ask the icon
			// provider for a size that was never rendered for that name.
			DisconnectImage.IsVisible = !value;
			ChatDisconnectImage.IsVisible = value;
			DisconnectLabel.Text = value ? AppResources.DisconnectedSign_ChatDisabled : AppResources.DisconnectedSign_NoDeviceConnected;
		}
	}
	public DisconnectedSign()
	{
		InitializeComponent();
	}
}
