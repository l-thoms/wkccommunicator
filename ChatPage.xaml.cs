using WkcCommunicator.Utils.Protocol;
using WkcCommunicator.Types;
using System.Text;

namespace WkcCommunicator;

public partial class ChatPage : ContentView
{
	private static ChatPage? _current = null;
	private AdapterManager Manager { get => AdapterManager.Current; }

	private void DetachHandlers()
	{
		Manager.ChatStarted -= ChatStarted;
		Manager.ChatStopped -= ChatStopped;
	}

	public ChatPage()
	{
		InitializeComponent();
		_current?.DetachHandlers();
		_current = this;

		Manager.ChatStarted += ChatStarted;
		Manager.ChatStopped += ChatStopped;

		if (Manager.ChatDevice != null)
			ChatStarted(this, new DeviceInfoEventArgs(Manager.ChatDevice));
	}

	private void ChatStopped(object? sender, DeviceInfoEventArgs e)
	{
		ChatView.IsVisible = false;
		ChatDisconnectedSign.IsVisible = true;
	}

	private void ChatStarted(object? sender, DeviceInfoEventArgs e)
	{
		if (e.DeviceInfo == null) return;
		ChatTitleLabel.Text = string.Format(AppResources.ChatPage_ChatWith, e.DeviceInfo.Name);
		ChatView.IsVisible = true;
		ChatDisconnectedSign.IsVisible = false;
	}

	private void ExitButton_Clicked(object sender, EventArgs e)
	{
		Manager.ChatDevice = null;
	}

	private async void SendButton_Clicked(object sender, EventArgs e)
	{
		await Manager.SendChatMessageAsync(MessageEditor.Text);
	}

	private void MessageEditor_TextChanged(object sender, TextChangedEventArgs e)
	{
		WarningGrid.IsVisible = Encoding.UTF8.GetBytes(e.NewTextValue).Length > 100;
	}
}
