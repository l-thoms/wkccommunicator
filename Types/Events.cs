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
}
