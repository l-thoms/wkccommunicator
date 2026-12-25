using System.Diagnostics;
using WkcCommunicator.Controls;
using WkcCommunicator.Types;
using WkcCommunicator.Utils.Ui;

namespace WkcCommunicator
{
	/// <summary>
	/// The one page of the application: it draws the title bar, the destinations (a rail in a wide window
	/// and a tab bar in a tall one) and the page of the selected destination in a single grid.
	///
	/// Nothing of that is delegated to the navigation of the shell, so the state here is the only truth:
	/// a single index that selects the destination, and the views keep their instance while the window
	/// changes shape or another window covers this one.
	/// </summary>
	public partial class RootPage : ContentPage
	{
		// The view of each destination, created once and kept for the life of the window.
		private readonly ContentView[] _views;

		/// <summary>The index of the page that shows the chat.</summary>
		public const int ChatIndex = 1;

		private int _selectedIndex;

		// The shape the chrome was last laid out for, so the page is measured again only when it changes.
		private bool? _wide;

		// The width the host last had when the content of the page was measured again.
		private double _hostWidth = -1;

		/// <summary>The page that is drawing the window, for the views it holds.</summary>
		public static RootPage? Current { get; private set; }

		public RootPage()
		{
			InitializeComponent();
			Current = this;

			_views =
			[
				new MainPage(),
				new ChatPage(),
				new MyDevicePage(),
				new DeviceSettingsPage(),
			];

			Rail.SelectionRequested += (_, index) => Select(index);
			TabBar.SelectionRequested += (_, index) => Select(index);

			// The chrome draws its own colours instead of binding them, so it repaints itself on every frame of a
			// scheme change; the icons are tinted at run time, which makes that repaint cheap enough for a fade.
			// Only the page of the activity that is in front repaints: a covered main activity is brought to the
			// current scheme without a fade when it comes back.
			AppColors.Changed += (_, _) =>
			{
				if (!IsInFront())
					return;

				Rail.Refresh();
				TabBar.Refresh();
			};

			// A freeform window can change the width of the column of the page without the shape of the rail
			// changing, so the view of the page is measured again whenever that width really changes: a view that
			// was measured against a wider window keeps that width and runs off the edge on the right.
			PageHost.SizeChanged += (_, _) =>
			{
				if (PageHost.Content is not { } content)
					return;

				double width = PageHost.Width;

				if (Math.Abs(width - _hostWidth) < 0.5)
					return;

				_hostWidth = width;
				Dispatcher.Dispatch(() =>
				{
					PageHost.Content = null;
					PageHost.Content = content;
				});
			};

			PreferenceImage.Source = IconsHelper.GetIcon("tune", size: 24, color: IconsHelper.ThemeIconColor);

			if (Application.Current is { } application)
				application.RequestedThemeChanged += (_, _) => ApplyTheme();

			DeviceThemeFollow.EnsureAttached();

			Select(0);
			if (DateTime.Now - AppPreference.Current.SkipCheckUpdateTime > TimeSpan.FromDays(7) && AppPreference.Current.AutoCheckUpdate)
				CheckUpdate();
		}

		private async void CheckUpdate()
		{
			bool updateResult = await UpdateChecker.CheckAsync();
			if (updateResult && UpdateChecker.UpdateAvailable)
			{
				var updateView = new UpdateView();
				await updateView.ShowAsync(this);
			}
		}

		/// <summary>The destination that is shown right now.</summary>
		public int SelectedIndex => _selectedIndex;

		/// <summary>Selects one destination: the chrome, the view and the title follow it.</summary>
		public void Select(int index)
		{
			if (index < 0 || index >= _views.Length)
				return;

			if (index == _selectedIndex && PageHost.Content is not null)
				return;

			_selectedIndex = index;
			Rail.SelectedIndex = index;
			TabBar.SelectedIndex = index;

			TitleLabel.Text = TitleOf(index);

			// Each destination is a view of its own rather than the content of a page, so it is measured by the
			// host it is placed in and takes the width that is really left beside the rail. A view that still
			// belonged to a page would be laid out with the width of the whole window and end up under the edge.
			PageHost.Content = _views[index];

			// The activity in front follows the keys of the page that is on screen now; a destination switched to
			// during a fade is shown at the target at once (a navigation does not fade), and the other activity
			// keeps its colours until it comes to the front. A selection made while the preference activity is
			// in front (a chat started in the background, for example) does not take the fade over to this page:
			// the main activity activates itself again when it resumes.
			if (Application.Current is { } application
				&& (AppColors.ActivePage is null || AppColors.IsActivePage(this)))
				AppColors.SetActivePage(this, application.Resources, force: true);

			// The page reads the devices and the preferences again every time it is shown, which is what the
			// navigation event of a page used to do.
			if (_views[index] is MainPage shown)
				shown.OnShown();

			// A chat follows the chat device's colour only while the chat page is on screen; every other page
			// follows the connected device (or the theme of the preferences).
			DeviceThemeFollow.Refresh();
		}

		/// <summary>Shows the custom tab bar in a tall window and the rail in a wide one.</summary>
		private void ApplyForm()
		{
			bool wide = Width > Height;

			if (_wide == wide)
				return;

			_wide = wide;
			Rail.IsVisible = wide;
			TabBar.IsVisible = !wide;

			// The column of the rail is given its width here instead of being measured from the rail (see the grid).
			RailColumn.Width = new GridLength(wide ? 80 : 0);
		}

		private void ApplyTheme()
		{
			Rail.Refresh();
			TabBar.Refresh();
			PreferenceImage.Source = IconsHelper.GetIcon("tune", size: 24, color: IconsHelper.ThemeIconColor);
		}

		/// <summary>
		/// Reserves the height of the status bar inside the page, in device independent units. The platform sets
		/// it where the window does not paint the bar itself, so the title bar is pushed down and the tab bar
		/// keeps reaching the bottom of the screen.
		/// </summary>
		public void SetStatusBarInset(double height)
		{
			double inset = Math.Max(0, height);

			if (Math.Abs(StatusBarSpacer.HeightRequest - inset) < 0.5)
				return;

			StatusBarSpacer.HeightRequest = inset;
		}

		protected override void OnSizeAllocated(double width, double height)
		{
			base.OnSizeAllocated(width, height);
			ApplyForm();
		}

		private static string TitleOf(int index) => index switch
		{
			0 => AppResources.AppShell_Discovery,
			1 => AppResources.AppShell_Chat,
			2 => AppResources.AppShell_MyDevice,
			_ => AppResources.AppShell_DeviceSettings,
		};

		private void PreferenceButton_Clicked(object? sender, EventArgs e)
		{
			PreferencePage preferencePage = new PreferencePage();
			foreach (var view in _views)
			{
				if (view is MainPage mainPage)
					mainPage.StartListenPreference();
			}
			PageNavigator.Open(preferencePage);
		}

		/// <summary>
		/// Whether this page belongs to the window the user is looking at. The active page is the normal answer;
		/// the activity in front is checked as well so the chrome still follows a colour change that arrives in a
		/// moment where the active page is not registered again yet (for example while the main activity comes
		/// back from the preference window).
		/// </summary>
		private bool IsInFront()
		{
			if (AppColors.IsActivePage(this))
				return true;
#if ANDROID
			try
			{
				return Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is MainActivity;
			}
			catch
			{
				return false;
			}
#else
			return false;
#endif
		}

		/// <summary>Called when the main activity comes to the front again (see <see cref="MainActivity.RefreshStatusBar"/>).</summary>
		public void OnActivityResumed()
		{
			if (Application.Current is { } application)
				AppColors.SetActivePage(this, application.Resources);
		}

		/// <summary>The page window was closed; the destination of this page is shown again.</summary>
		public void ActivityClosed()
		{
			Select(_selectedIndex);

			if (_views[_selectedIndex] is MainPage main)
				main.OnShown();
		}
	}
}
