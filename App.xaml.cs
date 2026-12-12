using System.Diagnostics;
using WkcCommunicator.Utils.Ui;

namespace WkcCommunicator
{
	public partial class App : Application
	{
		public static byte[] ProtocolVersion { get; } = { 0, 3, 0, 0 };

		/// <summary>Protocol version as shown in the UI, for example "0.2.0.0".</summary>
		public static string ProtocolVersionString => string.Join(".", ProtocolVersion);

		public const string BrowserUserAgent =
			"Mozilla/5.0 (Linux; Android 13; Mobile) AppleWebKit/537.36 (KHTML, like Gecko) " +
			"Chrome/126.0.0.0 Mobile Safari/537.36";

		public App()
		{
			InitializeComponent();

			// The colour scheme of the stored choice is installed before the first window, so the views are built
			// with it; see AppTheme.
			AppColors.Install();
		}

		protected override Window CreateWindow(IActivationState? activationState)
		{
			// The shell is only the root container; the page draws the application (see RootPage).
			return new MainWindow(new AppShell());
		}

		/// <summary>
		/// Drops the popup lease because the window that owned it is gone (activity recreation). Without
		/// this the next popup would wait for a dismissal that can never arrive.
		/// </summary>
		public static void ResetPopupLease() => PopupPresenter.ResetLease();

		/// <summary>Shows <paramref name="content"/> as a popup; see <see cref="PopupPresenter"/>.</summary>
		/// <returns><c>false</c> when another popup owns the screen, so the caller does nothing.</returns>
		public static Task<bool> ShowCommonPopupAsync(Page parent, View content) =>
			PopupPresenter.ShowAsync(parent, content);

		/// <summary>Closes the popup of <paramref name="page"/>, if there is one; safe to call more than once.</summary>
		public static Task ClosePopupSafeAsync(Page? page) => PopupPresenter.CloseCurrentAsync();

		/// <summary>Closes the popup that is on screen, for the back key and for a tap outside it.</summary>
		public static bool ClosePopupFromGesture() => PopupPresenter.CloseFromGesture();
	}
}
