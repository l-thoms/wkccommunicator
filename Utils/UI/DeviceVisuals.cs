using System.Security.Cryptography;
using WkcCommunicator.Types;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// The colours a device is drawn with. The protocol reports a device colour; when it does not, one is
	/// derived from the address so every device keeps its own tone.
	/// </summary>
	public static class DeviceVisuals
	{
		public static Color GetBackgroundColor(WkcDeviceInfo? deviceInfo)
		{
			if (deviceInfo == null) return Colors.Transparent;
			byte[] calculatedColorBytes = Array.Empty<byte>();
			if (deviceInfo.BackgroundColor == null || deviceInfo.BackgroundColor.Length < 3)
			{
				if (deviceInfo.Address != null)
				{
					calculatedColorBytes = SHA256.HashData(deviceInfo.Address).Take(3).ToArray();
				}
			}
			else calculatedColorBytes = deviceInfo.BackgroundColor.Take(3).ToArray();

			if (calculatedColorBytes.Length >= 3)
			{
				return new Color(calculatedColorBytes[0], calculatedColorBytes[1], calculatedColorBytes[2]);
			}
			else return Colors.Transparent;
		}
	}
}
