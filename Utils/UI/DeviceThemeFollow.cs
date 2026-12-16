using Microsoft.Maui.Graphics;
using WkcCommunicator.Types;
using WkcCommunicator.Utils.Protocol;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// Makes the colour scheme follow the card colour of the device that is in use, when the preference asks for
	/// it: the device that is connected, or the device of the open chat while the chat page is the page on screen
	/// (a chat-only device is not "connected", it only exists while its chat is open). When neither is active the
	/// scheme returns to the colour chosen in the preferences. The stored preference is never changed by this
	/// class, so the user's own theme colour is what comes back afterwards.
	/// </summary>
	public static class DeviceThemeFollow
	{
		private static bool _attached;
		private static Color? _appliedColor;

		/// <summary>Starts following the manager, once for the lifetime of the process.</summary>
		public static void EnsureAttached()
		{
			if (_attached)
				return;

			_attached = true;
			AdapterManager manager = AdapterManager.Current;
			manager.Connected += (_, _) => Refresh();
			manager.Disconnected += (_, _) => Refresh();
			manager.ChatStarted += (_, _) => Refresh();
			manager.ChatStopped += (_, _) => Refresh();
		}

		/// <summary>Re-evaluates which colour belongs on screen (connection, chat or the shown page changed).</summary>
		public static void Refresh()
		{
			if (Application.Current?.Dispatcher is { IsDispatchRequired: true } dispatcher)
			{
				dispatcher.Dispatch(RefreshCore);
				return;
			}

			RefreshCore();
		}

		private static void RefreshCore()
		{
			if (!AppColors.IsInstalled)
				return;

			if (!AppPreference.Current.ThemeFollowDevices)
			{
				Restore();
				return;
			}

			Color? color = ColorOf(FollowedDevice());

			if (color is null)
			{
				Restore();
				return;
			}

			if (_appliedColor is { } current && current.Equals(color))
				return;

			_appliedColor = color;
			AppColors.UseDevice(color);
		}

		private static void Restore()
		{
			if (_appliedColor is null)
				return;

			_appliedColor = null;
			AppColors.UseConfigured();
		}

		/// <summary>
		/// The device whose colour is shown: the chat device while the chat page is on screen, otherwise the
		/// connected device.
		/// </summary>
		private static WkcDeviceInfo? FollowedDevice()
		{
			AdapterManager manager = AdapterManager.Current;

			if (RootPage.Current?.SelectedIndex == RootPage.ChatIndex && manager.ChatDevice is { } chat)
				return chat;

			return manager.ConnectedDevice;
		}

		private static Color? ColorOf(WkcDeviceInfo? device)
		{
			if (device is null)
				return null;

			Color color = DeviceVisuals.GetBackgroundColor(device);
			return color.Alpha > 0 ? color : null;
		}
	}
}
