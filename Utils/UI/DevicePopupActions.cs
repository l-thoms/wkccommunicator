using WkcCommunicator.Controls;
using WkcCommunicator.Types;
using WkcCommunicator.Utils.Protocol;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// The popups a device flow needs: the pairing prompt and the delete confirmation. They live here, on
	/// the UI side, so <see cref="AdapterManager"/> never shows a view; the manager only reports that a
	/// pairing code is needed, and the operation itself (deleting a device) stays in the manager.
	/// </summary>
	public static class DevicePopupActions
	{
		/// <summary>Asks the user for the pairing code of the device that wants to connect.</summary>
		public static async Task<(bool Confirmed, int Key)> ShowPairingPopupAsync(Page parent)
		{
			var pairingView = new PairingView(parent);
			await App.ShowCommonPopupAsync(parent, pairingView);
			return (pairingView.Confirmed, pairingView.Key);
		}

		/// <summary>Asks the user to confirm deleting a device, and deletes it when they do.</summary>
		public static async Task ShowDeletePopupAsync(Page parent, WkcDeviceInfo deviceInfo)
		{
			var deleteView = new DeleteView(parent);
			await App.ShowCommonPopupAsync(parent, deleteView);
			if (deleteView.Confirmed) await AdapterManager.Current.DeleteDevice(deviceInfo);
		}
	}
}
