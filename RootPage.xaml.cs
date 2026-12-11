using WkcCommunicator.Resources;
using WkcCommunicator.Utils.Ui;

namespace WkcCommunicator
{
	/// <summary>
	/// The one page of the application: it draws the title bar, the destinations (a rail in a wide window
	/// and a tab bar in a tall one) and the page of the selected destination in a single grid.
	///
	/// Nothing of that is delegated to the navigation of the shell, so the state here is the only truth:
	/// a single index that selects the destination, and the pages keep their instance while the window
	/// changes shape or another window covers this one.
	/// </summary>
	public partial class RootPage : ContentPage
	{
		// The page of each destination, created once and kept for the life of the window.
		private readonly ContentPage[] _pages;

		private int _selectedIndex;

		/// <summary>The page that is drawing the window, for the pages it holds.</summary>
		public static RootPage? Current { get; private set; }

		public RootPage()
		{
			InitializeComponent();
			Current = this;

			_pages =
			[
				new MainPage(),
				new ChatPage(),
				new MyDevicePage(),
				new DeviceSettingsPage(),
			];

			Rail.SelectionRequested += (_, index) => Select(index);
			TabBar.SelectionRequested += (_, index) => Select(index);

			PreferenceButton.Source = IconsHelper.GetIcon("tune", size: 24, color: IconsHelper.ThemeIconColor);

			if (Application.Current is { } application)
				application.RequestedThemeChanged += (_, _) => ApplyTheme();

			Select(0);
		}

		/// <summary>The destination that is shown right now.</summary>
		public int SelectedIndex => _selectedIndex;

		/// <summary>Selects one destination: the chrome, the page and the title follow it.</summary>
		public void Select(int index)
		{
			if (index < 0 || index >= _pages.Length || index == _selectedIndex && PageHost.Content is not null)
				return;

			_selectedIndex = index;
			Rail.SelectedIndex = index;
			TabBar.SelectedIndex = index;

			// A view belongs to one parent only: the previous content is released before the next one.
			PageHost.Content = null;
			TitleLabel.Text = TitleOf(index);
			PageHost.Content = PageContentOf(index);
		}

		/// <summary>Shows the custom tab bar in a tall window and the rail in a wide one.</summary>
		private void ApplyForm()
		{
			bool wide = Width > Height;
			Rail.IsVisible = wide;
			TabBar.IsVisible = !wide;
		}

		private void ApplyTheme()
		{
			Rail.Refresh();
			TabBar.Refresh();
			PreferenceButton.Source = IconsHelper.GetIcon("tune", size: 24, color: IconsHelper.ThemeIconColor);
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

		// The content of the page, which is what the host shows; the page itself stays alive so its state
		// and its events survive the switch.
		private View PageContentOf(int index) => _pages[index].Content;

		private void PreferenceButton_Clicked(object? sender, EventArgs e)
		{
			PageNavigator.Open(new PreferencePage());
		}

		/// <summary>The page window was closed; the destination of this page is shown again.</summary>
		public void ActivityClosed()
		{
			Select(_selectedIndex);
		}
	}
}
