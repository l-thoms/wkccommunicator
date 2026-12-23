using CommunityToolkit.Maui.Alerts;
using System.Diagnostics;
using WkcCommunicator.Types;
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
			App.Current?.UserAppTheme = AppPreference.Current.Theme;
			AppColors.Install();

			// Choosing a theme of the app changes the requested theme without changing the ui mode of the
			// activity, so the generated palette follows the requested theme here rather than waiting for a
			// configuration change of the window (the system switch still arrives the same way).
			RequestedThemeChanged += (_, _) => AppColors.RefreshForSystemTheme();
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



		public static async void OpenLink(string url)
		{
			try
			{
				Uri uri = new Uri(url);

				var options = new BrowserLaunchOptions()
				{
					LaunchMode = BrowserLaunchMode.External,
				};
				await Browser.Default.OpenAsync(uri, options);
			}
			catch (Exception ex)
			{
				using var source = new CancellationTokenSource();
				await Toast.Make(string.Format(AppResources.Common_FailedToOpenLink, ex.Message)).Show();
			}
		}
	}
}
