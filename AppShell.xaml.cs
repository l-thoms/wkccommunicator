using Microsoft.Maui.Platform;
using System.Diagnostics;
using WkcCommunicator.Utils.Ui;

namespace WkcCommunicator
{
	public partial class AppShell : Shell
	{
		// Tab icons and their ligature: the selected tab is drawn filled, the others outlined.
		private (ShellContent Content, string Icon)[] TabIcons = Array.Empty<(ShellContent, string)>();
		private ShellContent? _appliedTabSelection;

		// The destination shown before a page window was opened: the shell comes back on its first one
		// after the window closed, so it is put back (see ActivityClosed).
		public int TabBeforePageWindow { get; set; } = -1;

		// A shell whose window was covered is rebuilt: this one must not react to the activity any more.
		private bool _isRebuilt;
		private Window? _previousWindow = null;


		public PreferencePage PreferencePage { get; private set; } = new();

		private bool IsLandscape
		{
			get
			{
				if (Window is { } window)
					return window.Width > window.Height;
				return false;
			}
		}

		private const string RouteName = "preferences";
		public AppShell()
		{
			InitializeComponent();

			// Keeps the scroll position of the covered page: PreferencePage hides the tab bar, which
			// makes the page underneath taller and would leave it scrolled by the tab bar height.
			ScrollPositionKeeper.Attach(this);
			this.Navigated += AppShell_Navigated;

			// The page window is another window of the same application: when this one is resumed again,
			// the page window is gone and the covered page has to get its chrome back.
			Microsoft.Maui.ApplicationModel.Platform.ActivityStateChanged += (_, state) =>
			{
				if (state?.State == Microsoft.Maui.ApplicationModel.ActivityState.Resumed
					&& Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is not PageHostActivity)
					ActivityClosed();
			};
			this.Navigating += AppShell_Navigating;

			// Icons are drawn from the icon font. The shell does not tint the toolbar icon, so it follows the
			// theme and is rendered again when the theme changes; the tab bar tints its own icons, so they are
			// drawn in one fixed colour and only the selected tab is filled.
			ApplyToolbarIcon();
			if (Application.Current != null)
			if (Application.Current != null)
			{
				Application.Current.RequestedThemeChanged += (_, _) =>
				{
					ApplyToolbarIcon();
				};
			}

			// The tab bar tint comes from the palette, so a provider that changes it (a dynamic colour,

			TabIcons = new[]
			{
				(DiscoveryTab, "search"),
				(ChatTab, "chat"),
				(MyDeviceTab, "star"),
				(SettingsTab, "settings"),
			};
			ApplyTabIcons();
			PropertyChanged += (_, e) =>
			{
				if (e.PropertyName is nameof(CurrentItem) or nameof(CurrentState))
				{
					ApplyTabIcons();
					SyncRailSelection();
				}
				if (e.PropertyName is nameof(Window))
				{
					UpdateWindow();
				}
			};

			// The rail only reports taps; the shell owns which destination is selected, so the tab bar
			// and the rail always agree.
			Rail.SelectionRequested += Rail_SelectionRequested;

			// The preferences are a route instead of a page pushed by hand: a page pushed into the section of
			// another tab showed that tab under the title of the page on .NET 11. A route always opens in the
			// section that is selected, so it works from every tab.
			Routing.RegisterRoute(RouteName, typeof(PreferencePage));
		}

		private void UpdateWindow()
		{
			if (ReferenceEquals(_previousWindow, Window))
				return;
			if (_previousWindow != null)
			{
				try
				{
					_previousWindow.SizeChanged -= Window_SizeChanged;
				}
				catch {; }
			}
			else if (Window != null)
			{
				Window.SizeChanged += Window_SizeChanged;
			}
			UpdateLayoutMode();
			Debug.WriteLine("UpdateWindow");
		}

		private void Rail_SelectionRequested(object? sender, int index)
		{
			SelectTab(index);
		}

		/// <summary>
		/// Switches between the bottom tab bar (portrait) and the navigation rail (landscape) whenever the
		/// window changes shape. The shell itself receives no size allocation on Android, so the window is
		/// the source of the size; the flyout is locked open for the rail, with the rail as its width.
		/// </summary>
		protected override void OnParentSet()
		{
			base.OnParentSet();
			if (Window is not { } window)
				return;

			window.SizeChanged -= Window_SizeChanged;
			window.SizeChanged += Window_SizeChanged;

			// Coming back from another app has to find the chrome as it was: an interrupted navigation may
			// have left it hidden, and it stayed hidden until the window was rotated.
			window.Resumed -= Window_Resumed;
			window.Resumed += Window_Resumed;
			UpdateLayoutMode();
		}

		protected override void OnHandlerChanged()
		{
			base.OnHandlerChanged();
			if (Window is { } window)
				UpdateLayoutMode();
		}


		private void Window_SizeChanged(object? sender, EventArgs e)
		{
			Debug.WriteLine("WindowSizeChanged");
			if (Window is { } window)
				UpdateLayoutMode();
		}

		private void UpdateLayoutMode()
		{
			ApplyChrome();
			SyncRailSelection();
		}

		/// <summary>
		/// The page the shell shows right now: the top of the navigation stack of the current section, or the
		/// content of its shell content. <see cref="Shell.CurrentPage"/> returns null on .NET 11, so the page is
		/// resolved here instead of trusting it.
		/// </summary>
		private Page? ShownPage
		{
			get
			{
				ShellSection? section = CurrentItem?.CurrentItem;
				if (section?.Navigation?.NavigationStack is { Count: > 0 } stack && stack[^1] is { } top)
					return top;

				return section?.CurrentItem?.Content as Page ?? CurrentPage;
			}
		}

		private void ApplyChrome()
		{
			if (IsLandscape)
			{
				if (CurrentPage != null)
					SetTabBarIsVisible(CurrentPage, false);
				try
				{
					FlyoutContent = null;
					FlyoutContent = Rail;
				}
				catch (Exception ex)
				{
					Debug.WriteLine($"The rail could not be put back into the flyout: {ex.Message}");
				}

				// The rail is shown even when the flyout could not be put back: a failed rebuild must not
				// leave the column empty.
				Rail.IsVisible = true;
				FlyoutBehavior = FlyoutBehavior.Locked;
				// The rail keeps the width it was laid out with while the column was closed (0), so it is given
				// its own width again and measured once more.
				Rail.WidthRequest = Controls.NavigationRail.RailWidth;
				Rail.InvalidateMeasure();
				RestoreRailView();

				if (Rail.Handler?.PlatformView is not Android.Views.View railView || !railView.IsAttachedToWindow)
				{
					Dispatcher.Dispatch(() =>
					{
						if (IsLandscape)
							return;

						Rail.Handler?.DisconnectHandler();
						Rail.Handler = null;
						FlyoutContent = null;
						FlyoutContent = Rail;
						Rail.IsVisible = true;
						FlyoutBehavior = FlyoutBehavior.Locked;
					});
				}
				Shell.SetFlyoutWidth(this, Controls.NavigationRail.RailWidth);
			}
			else
			{
				if (CurrentPage != null)
					SetTabBarIsVisible(CurrentPage, true);
				Rail.IsVisible = false;
				FlyoutBehavior = FlyoutBehavior.Disabled;
			}
		}

		/// <summary>
		/// Puts the rail into the flyout of the shell again when the flyout was taken apart. The drawer is
		/// rebuilt while the window rotates, and .NET 11 does not always put the rail back; the view of the
		/// rail is attached to the platform flyout directly, so it survives the rotations of the window.
		/// </summary>
		private void RestoreRailView()
		{
#if ANDROID
			if (Rail.Handler?.PlatformView is not Android.Views.View rail
				|| Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Window?.DecorView is not Android.Views.ViewGroup decor)
				return;

			Android.Views.ViewGroup? flyout = FindFlyout(decor);
			if (flyout is null)
				return;

			if (rail.Parent != flyout)
			{
				(rail.Parent as Android.Views.ViewGroup)?.RemoveView(rail);
				int width = (int)Math.Round(Controls.NavigationRail.RailWidth * (Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Resources?.DisplayMetrics?.Density ?? 1f));
				flyout.AddView(rail, new Android.Views.ViewGroup.LayoutParams(width, Android.Views.ViewGroup.LayoutParams.MatchParent));
			}

			flyout.Visibility = Android.Views.ViewStates.Visible;
			flyout.RequestLayout();

			static Android.Views.ViewGroup? FindFlyout(Android.Views.ViewGroup group)
			{
				for (int index = 0; index < group.ChildCount; index++)
				{
					if (group.GetChildAt(index) is not { } child)
						continue;

					if (child.GetType().Name.Contains("ShellFlyoutLayout", StringComparison.Ordinal))
						return child as Android.Views.ViewGroup;

					if (child is Android.Views.ViewGroup nested && FindFlyout(nested) is { } found)
						return found;
				}

				return null;
			}
#endif
		}

		/// <summary>Index of the destination the shell currently shows.</summary>
		private int CurrentTabIndex =>
			CurrentItem?.Items is { } sections && CurrentItem?.CurrentItem is { } section
				? sections.IndexOf(section)
				: -1;

		public bool SelectTab(int index)
		{
			Debug.WriteLine($"SelectTab: {index}");
			if (index < ShellTabs.Items.Count)
			{
				ShellTabs.CurrentItem = ShellTabs.Items[index];
				return true;
			}
			else
			{
				Debug.WriteLine("Select tab failed");
				return false;
			}
		}

		private void Window_Resumed(object? sender, EventArgs e) => ReconcileChrome();

		protected override void OnAppearing()
		{
			base.OnAppearing();
			ReconcileChrome();

			// An app that starts in a wide window has no window size while the shell is created, so the
			// rail would not be shown until the next rotation.
			if (Window is { } window)
			{
				UpdateLayoutMode();
				return;
			}

			Dispatcher.Dispatch(() =>
			{
				if (Window is { } later)
					UpdateLayoutMode();
			});
		}

		/// <summary>
		/// Applies the chrome that belongs to the page which is shown right now, whatever happened before.
		/// A navigation that is interrupted before its animation ends never reports a navigation, so the
		/// toolbar items, the tab bar and the rail are put back from the state of the shell instead of from
		/// the callbacks of the animation that was cut off.
		/// </summary>
		private void ReconcileChrome()
		{
			SyncRailSelection();
		}

		private void SyncRailSelection()
		{
			int index = CurrentTabIndex;
			if (index >= 0 && Rail.SelectedIndex != index)
				Rail.SelectedIndex = index;
		}

		// Whether the bar is hidden right now: a page pushed in a narrow window hides it, and the return has to
		/// <summary>
		/// <summary>
		/// The title bar takes the surface role and the on-surface title of the palette; the appearance of the
		/// title is applied on the platform toolbar.
		/// </summary>
		private void ApplyTitleBar()
		{
			SetValue(Shell.BackgroundColorProperty, ThemePalette.Surface);
#if ANDROID
			// The shell colour does not always reach the platform app bar of a shell that replaced another one:
			// the bar takes the surface role directly.
			if (Platform.CurrentActivity?.FindViewById(Resource.Id.navigationlayout_appbar) is { } appbar)
				ApplyBarColor(appbar, ThemePalette.Surface.ToPlatform());
#endif
			SetValue(Shell.TitleColorProperty, ThemePalette.TitleText);
		}

		/// <summary>
		/// Paints a toolbar and its app bar: the Material style of the bar overrides the colour of the shell on
		/// a shell that replaced another one, so both are painted directly.
		/// </summary>
		private static void ApplyBarColor(Android.Views.View view, Android.Graphics.Color color)
		{
			view.SetBackgroundColor(color);

			if (view is Android.Views.ViewGroup group)
			{
				for (int index = 0; index < group.ChildCount; index++)
				{
					if (group.GetChildAt(index) is { } child)
						ApplyBarColor(child, color);
				}
			}
		}

		/// Paints the bottom tab bar with the colours of the rail: the primary as the pill of the selected tab,
		/// a darker selected icon and label, and the on-surface-variant role for the rest.
		/// </summary>
		private void ApplyTabBarColors()
		{
			SetValue(Shell.TabBarForegroundColorProperty, ThemePalette.TabBarSelected);
			SetValue(Shell.TabBarUnselectedColorProperty, ThemePalette.TabBarUnselected);
			SetValue(Shell.TabBarBackgroundColorProperty, ThemePalette.TabBarBackground);
			SetValue(Shell.TabBarTitleColorProperty, ThemePalette.TabBarSelected);
		}

		private void ApplyToolbarIcon()
		{
			PreferenceToolbarItem.IconImageSource = IconsHelper.GetIcon("tune", size: 24, color: IconsHelper.ThemeIconColor);
		}

		/// <summary>
		/// Draws the selected tab filled and every other tab outlined. The bar tints its icons itself, so they
		/// are drawn in one fixed colour, and only the tabs whose state flipped receive a new image.
		/// </summary>
		private void ApplyTabIcons()
		{
			if (TabIcons.Length == 0)
				return;

			ShellContent? selected = CurrentItem?.CurrentItem?.CurrentItem;
			if (ReferenceEquals(selected, _appliedTabSelection))
				return;

			_appliedTabSelection = selected;
			foreach ((ShellContent content, string icon) in TabIcons)
			{
				ImageSource? source = IconsHelper.GetIcon(icon, size: 24, fill: ReferenceEquals(content, selected), color: Colors.Black);
				if (!ReferenceEquals(content.Icon, source))
					content.Icon = source;
			}
		}

		private async void ToolbarItem_Clicked(object sender, EventArgs e)
		{
			// A tap on the toolbar while a popup is opening takes over: the popup is dropped first.
			if (PopupPresenter.IsOpen)
			{
				await PopupPresenter.AbandonAsync();
			}

			// The preferences open in a window of their own: the platform animates both pages there, which a
			// page pushed into the shell cannot do (see PageNavigator).
			ScrollPositionKeeper.Capture(ShownPage);
			TabBeforePageWindow = CurrentTabIndex;
			PageNavigator.Open(PreferencePage);
		}

		/// <summary>The page window was closed; the chrome of the shell comes back.</summary>
		public void ActivityClosed()
		{
			if (_isRebuilt)
				return;

			RebuildShell(TabBeforePageWindow);
		}

		/// <summary>
		/// Builds the shell again with the pages that are already alive. Once the window of the shell has been
		/// covered by a page window, its destinations stop responding to their own item: a new shell is built
		/// and the existing pages are put into it, so a destination can be selected again.
		/// </summary>
		private void RebuildShell(int target)
		{
			if (Application.Current?.Windows.FirstOrDefault() is not { } window)
				return;

			_isRebuilt = true;

			object?[] pages = { DiscoveryTab.Content, ChatTab.Content, MyDeviceTab.Content, SettingsTab.Content };

			var shell = new AppShell() { TabBeforePageWindow = target};
			ShellContent[] contents = { shell.DiscoveryTab, shell.ChatTab, shell.MyDeviceTab, shell.SettingsTab };

			for (int index = 0; index < pages.Length && index < contents.Length; index++)
			{
				if (pages[index] is { } page)
					contents[index].Content = page;
			}

			// The title bar takes its colour before the window switches, so the new shell does not start with
			// the default one.
			shell.ApplyTitleBar();

			window.Page = shell;

			// The new shell takes over the window asynchronously: its chrome and the destination that was shown
			// are set once it owns the window, and again after it has finished selecting its first one.
			// The destination that was shown is selected once the new shell owns the window; the rest of the
			// chrome (the title bar, the rail) follows after that, so it cannot disturb the selection.
			// The window selects the first destination of a new shell when it takes it over: the one that was
			// shown is selected once the new shell is loaded, and again after it has settled.

			// The title bar is painted once the destination is settled: the platform toolbar of a new shell
			// is created a moment after it takes the window over.
			shell.Dispatcher.Dispatch(shell.ApplyTitleBar);
		}

		/// <summary>The routes of the destinations, in the order of the sections of the shell.</summary>
		private static readonly string[] Routes = { "discovery", "chat", "mydevice", "settings" };

		/// <summary>
		/// Selects a destination through the navigation stack of the shell. Replacing the page of the window
		/// forces the first destination, and the item of the shell does not change it afterwards.
		/// </summary>
		private static void SelectRoute(AppShell shell, int target)
		{
			if (target < 0 || target >= Routes.Length)
				return;

			_ = shell.GoToAsync($"//{Routes[target]}");
		}

		private void AppShell_Navigating(object? sender, ShellNavigatingEventArgs e)
		{
			if (!PopupPresenter.IsOpen)
				return;

			_ = PopupPresenter.AbandonAsync();
		}


		private void AppShell_Navigated(object? sender, ShellNavigatedEventArgs e)
		{
			this.Title = ShellTabs.CurrentItem.Title;
			ReconcileChrome();
			if (CurrentPage != null)
				SetTabBarIsVisible(CurrentPage, !IsLandscape);
		}

		private void Shell_Loaded(object sender, EventArgs e)
		{
			this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(100), () =>
			{
				if (TabBeforePageWindow >= 0 && TabBeforePageWindow < ShellTabs.Items.Count)
				{
					Debug.WriteLine($"TabBeforePageWindow: {TabBeforePageWindow}");
					this.SelectTab(TabBeforePageWindow);
					TabBeforePageWindow = -1;
				}
			});
		}
	}
}
