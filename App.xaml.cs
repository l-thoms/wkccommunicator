using System.Diagnostics;
using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Views;
using WkcCommunicator.Types;
using Newtonsoft.Json;

namespace WkcCommunicator
{
	public partial class App : Application
	{
		public static byte[] ProtocolVersion { get; } = { 0, 3, 0, 0 };

		/// <summary>Protocol version as shown in the UI, for example "0.2.0.0".</summary>
		public static string ProtocolVersionString => string.Join(".", ProtocolVersion);

		/// <summary>
		/// Only one popup can be on screen. Showing the next one while the previous is still being
		/// dismissed tears the popup window down in the middle of its animation; a tap that lands in that
		/// short window (for example right after choosing "delete device" in the device menu) used to crash
		/// the app. Requests wait for the running popup to finish, and are dropped when it takes too long,
		/// so a stray tap is ignored instead of breaking the window.
		///
		/// The owner is a lease id rather than a semaphore: Android can destroy and recreate the activity
		/// while a popup is open, and the popup of the destroyed window never reports its dismissal. A
		/// semaphore would stay taken forever (no popup could be opened again), while a lease can be
		/// dropped by <see cref="ResetPopupLease"/>, and a late release of the old popup is ignored
		/// because its id no longer matches.
		/// </summary>
		private static int s_popupOwner;

		private static int s_popupSequence;

		private static readonly TimeSpan PopupGateTimeout = TimeSpan.FromMilliseconds(600);

		// Safety net: a popup that never reports its dismissal would keep the lease forever. When this
		// limit passes the lease is released anyway, so the app stays usable instead of losing every popup.
		private static readonly TimeSpan PopupLifetimeLimit = TimeSpan.FromMinutes(10);

		public App()
		{
			InitializeComponent();
		}

		protected override Window CreateWindow(IActivationState? activationState)
		{
			return new MainWindow(new AppShell());
		}

		/// <summary>
		/// Drops the popup lease because the window that owned it is gone (activity recreation). Without
		/// this the next popup would wait for a dismissal that can never arrive.
		/// </summary>
		public static void ResetPopupLease()
		{
			if (Interlocked.Exchange(ref s_popupOwner, 0) != 0)
				Debug.WriteLine("The UI was recreated while a popup was open; the popup lease is released");
		}

		/// <summary>
		/// Shows <paramref name="content"/> as a popup.
		/// </summary>
		/// <returns><c>false</c> when another popup owns the screen, so the caller does nothing.</returns>
		public static async Task<bool> ShowCommonPopupAsync(Page parent, View content)
		{
			int lease = await TakePopupLeaseAsync(PopupGateTimeout);
			if (lease == 0)
			{
				Debug.WriteLine("A popup is already showing; the request is ignored");
				return false;
			}

			try
			{
				Popup popup = new Popup() { Padding = new Thickness(0) };
				var popupOptions = new PopupOptions();
				if (popupOptions.Shadow != null)
				{
					popupOptions.Shadow.Opacity = 0.25f;
					popupOptions.Shadow.Offset = new Point(0, 4);
					popupOptions.Shadow.Radius = 8;
				}
				var shape = new Microsoft.Maui.Controls.Shapes.RoundRectangle();
				shape.CornerRadius = 24;
				shape.StrokeThickness = 0;
				shape.Margin = 24;
				popupOptions.Shape = shape;
				popup.Content = content;
				Task show = parent.ShowPopupAsync(popup, popupOptions);
				await show;
				return true;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Showing the popup failed: {ex.Message}");
				return false;
			}
			finally
			{
				ReleasePopupLease(lease);
			}
		}

		/// <summary>Closes the popup of <paramref name="page"/>, if there is one; safe to call more than once.</summary>
		public static async Task ClosePopupSafeAsync(Page? page)
		{
			if (page == null)
				return;

			try
			{
				await page.ClosePopupAsync();
			}
			catch (Exception ex)
			{
				// Closing a popup that is already gone must not crash the caller.
				Debug.WriteLine($"Closing the popup failed: {ex.Message}");
			}
		}

		/// <summary>Waits for the popup lease; returns 0 when another popup keeps it beyond the timeout.</summary>
		private static async Task<int> TakePopupLeaseAsync(TimeSpan timeout)
		{
			DateTime deadline = DateTime.UtcNow + timeout;
			while (true)
			{
				int lease = Interlocked.Increment(ref s_popupSequence);
				if (Interlocked.CompareExchange(ref s_popupOwner, lease, 0) == 0)
					return lease;

				if (DateTime.UtcNow >= deadline)
					return 0;

				await Task.Delay(20);
			}
		}

		/// <summary>Releases the lease; a lease of a window that is already gone is ignored.</summary>
		private static void ReleasePopupLease(int lease)
		{
			if (lease == 0)
				return;

			Interlocked.CompareExchange(ref s_popupOwner, 0, lease);
		}
	}
}
