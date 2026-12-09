using WkcCommunicator.Types;

namespace WkcCommunicator.Types
{
	public class DeviceInfoEventArgs : EventArgs
	{
		public WkcDeviceInfo? DeviceInfo { get; set; }
		public DeviceInfoEventArgs(WkcDeviceInfo? deviceInfo)
		{
			DeviceInfo = deviceInfo;
		}
		private DeviceInfoEventArgs() { }
	}

	public delegate void DeviceInfoEventHandler(object? sender, DeviceInfoEventArgs e);

	/// <summary>
	/// Raised when the connection flow needs the pairing code from the user. The page that shows the
	/// prompt completes <see cref="Result"/>; the flow waits for it (and gives up after a timeout, so a
	/// page that disappears cannot block the request queue).
	/// </summary>
	public class PairingRequestedEventArgs : EventArgs
	{
		public PairingRequestedEventArgs(WkcDeviceInfo device) => Device = device;

		public WkcDeviceInfo Device { get; }

		public TaskCompletionSource<(bool Confirmed, int Key)> Result { get; } =
			new(TaskCreationOptions.RunContinuationsAsynchronously);
	}

	/// <summary>Raised when the connection flow wants to tell the user something (shown as a toast).</summary>
	public class ManagerMessageEventArgs : EventArgs
	{
		public ManagerMessageEventArgs(string message, bool isError = false)
		{
			Message = message;
			IsError = isError;
		}

		public string Message { get; }

		public bool IsError { get; }
	}

	/// <summary>
	/// Raised when the device announced a change that makes a whole table stale (for example a language
	/// change, which rewrites every label). The table layer decides when to reload it.
	/// </summary>
	public class TableReloadEventArgs : EventArgs
	{
		public TableReloadEventArgs(TableGroupType type) => Type = type;

		public TableGroupType Type { get; }
	}

	/// <summary>
	/// Raised when one item of a table changed on the device; the row of that item refreshes itself.
	/// <see cref="Type"/> is <c>null</c> when the protocol of the device does not say which table it was.
	/// </summary>
	public class TableItemChangedEventArgs : EventArgs
	{
		public TableItemChangedEventArgs(TableGroupType? type, string? itemName)
		{
			Type = type;
			ItemName = itemName;
		}

		public TableGroupType? Type { get; }

		public string? ItemName { get; }
	}

	/// <summary>Raised when one group of a table changed on the device; that group refreshes itself.</summary>
	public class TableGroupChangedEventArgs : EventArgs
	{
		public TableGroupChangedEventArgs(TableGroupType type, string? groupName)
		{
			Type = type;
			GroupName = groupName;
		}

		public TableGroupType Type { get; }

		public string? GroupName { get; }
	}
}
