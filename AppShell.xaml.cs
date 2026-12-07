using System.Diagnostics;
using WkcCommunicator.Utils;

namespace WkcCommunicator
{
	public partial class AppShell : Shell
	{
		// Tab icons and their ligature: the selected tab is drawn filled, the others outlined.
		private (ShellContent Content, string Icon)[] TabIcons = Array.Empty<(ShellContent, string)>();
		private ShellContent? _appliedTabSelection;

		// Toolbar items taken off the shell while the full screen PreferencePage is open.
		private readonly List<ToolbarItem> HiddenToolbarItems = new();

		public PreferencePage PreferencePage { get; private set; } = new PreferencePage();
		public AppShell()
		{
			InitializeComponent();

			// Keeps the scroll position of the covered page: PreferencePage hides the tab bar, which
			// makes the page underneath taller and would leave it scrolled by the tab bar height.
			ScrollPositionKeeper.Attach(this);
			this.Navigated += AppShell_Navigated;
			this.Navigating += AppShell_Navigating;

			// Icons are drawn from the icon font. The shell does not tint the toolbar icon, so it follows the
			// theme and is rendered again when the theme changes; the tab bar tints its own icons, so they are
			// drawn in one fixed colour and only the selected tab is filled.
			ApplyToolbarIcon();
			if (Application.Current != null)
				Application.Current.RequestedThemeChanged += (_, _) => ApplyToolbarIcon();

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
			};

			// The rail only reports taps; the shell owns which destination is selected, so the tab bar
			// and the rail always agree.
			Rail.SelectionRequested += (_, index) => _ = SelectTabAsync(index);
		}

		// A wide (landscape) window shows the navigation rail instead of the bottom tab bar.
		private bool _wide;

		private bool _layoutApplied;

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
			UpdateLayoutMode(window.Width, window.Height);
		}

		protected override void OnHandlerChanged()
		{
			base.OnHandlerChanged();
			if (Window is { } window)
				UpdateLayoutMode(window.Width, window.Height);
		}

		private void Window_SizeChanged(object? sender, EventArgs e)
		{
			if (Window is { } window)
				UpdateLayoutMode(window.Width, window.Height);
		}

		private void UpdateLayoutMode(double width, double height)
		{
			if (double.IsNaN(width) || double.IsNaN(height) || width <= 0 || height <= 0)
			{
				// The window may not know its size yet; the display already reflects the rotation.
				DisplayInfo display = DeviceDisplay.MainDisplayInfo;
				width = display.Width;
				height = display.Height;
			}

			bool wide = width > height;
			if (_layoutApplied && wide == _wide)
				return;

			_wide = wide;
			_layoutApplied = true;
			Shell.SetFlyoutWidth(this, Controls.NavigationRail.RailWidth);
			ApplyChrome();
		}

		/// <summary>
		/// Applies the navigation chrome of the current page: the rail in a wide window, the bottom tab bar
		/// otherwise. A pushed page hides both, so it gets the whole window.
		/// </summary>
		private void ApplyChrome()
		{
			bool fullScreen = CurrentPage is WkcCommunicator.PreferencePage;
			FlyoutBehavior = _wide && !fullScreen ? FlyoutBehavior.Locked : FlyoutBehavior.Disabled;
			if (!fullScreen)
				ApplyTabBarVisibility();
		}

		/// <summary>Index of the destination the shell currently shows.</summary>
		private int CurrentTabIndex =>
			CurrentItem?.Items is { } sections && CurrentItem?.CurrentItem is { } section
				? sections.IndexOf(section)
				: -1;

		/// <summary>
		/// Switches to the destination with the given index, without touching a pushed page.
		/// </summary>
		/// <returns>
		/// False when the request was refused: a pushed page (the preferences) belongs to the stack of the
		/// section it was pushed on, so switching away would leave it hidden on that stack, and pushing it
		/// again afterwards would reuse a page that already has a parent (that crashed the app).
		/// </returns>
		public bool SelectTab(int index)
		{
			if (CurrentItem is not { } item || index < 0 || index >= item.Items.Count)
				return false;

			if (Navigation.NavigationStack.Count > 1 || CurrentPage is WkcCommunicator.PreferencePage)
				return false;

			return ShowDestination(item, index);
		}

		/// <summary>
		/// Switches to a destination, leaving a pushed page first: the rail keeps showing next to the
		/// preferences, so tapping one of its items is how the user returns to the destinations.
		/// </summary>
		public async Task<bool> SelectTabAsync(int index)
		{
			if (CurrentItem is not { } item || index < 0 || index >= item.Items.Count)
				return false;

			if (_switchingDestination)
				return false;

			_switchingDestination = true;
			try
			{
				if (CurrentPage is WkcCommunicator.PreferencePage || Navigation.NavigationStack.Count > 1)
					await Navigation.PopToRootAsync(false);

				return ShowDestination(item, index);
			}
			finally
			{
				_switchingDestination = false;
			}
		}

		private void Window_Resumed(object? sender, EventArgs e) => ReconcileChrome();

		protected override void OnAppearing()
		{
			base.OnAppearing();
			ReconcileChrome();
		}

		/// <summary>
		/// Applies the chrome that belongs to the page which is shown right now, whatever happened before.
		/// A navigation that is interrupted before its animation ends never reports a navigation, so the
		/// toolbar items, the tab bar and the rail are put back from the state of the shell instead of from
		/// the callbacks of the animation that was cut off.
		/// </summary>
		private void ReconcileChrome()
		{
#if ANDROID
			ShellTabBarAnimator.Restore();
#endif
			if (Navigation.NavigationStack.Count > 1)
				HideToolbarItems();
			else
				RevealToolbarItems();

			ApplyChrome();
			SyncRailSelection();
		}

		// True while a destination switch is leaving a pushed page.
		private bool _switchingDestination;

		private bool ShowDestination(ShellItem item, int index)
		{
			if (!ReferenceEquals(item.CurrentItem, item.Items[index]))
				item.CurrentItem = item.Items[index];

			SyncRailSelection();
			return true;
		}

		private void SyncRailSelection()
		{
			int index = CurrentTabIndex;
			if (index >= 0 && Rail.SelectedIndex != index)
				Rail.SelectedIndex = index;
		}

		/// <summary>
		/// Hides the bottom tab bar while the rail is shown. A pushed page decides for itself
		/// (PreferencePage is full screen and must keep its own value). The bar slides in and out, so the
		/// switch between the two navigation forms looks like the animation of the rail.
		/// </summary>
		private void ApplyTabBarVisibility()
		{
			if (CurrentPage is not { } page || page is WkcCommunicator.PreferencePage)
				return;

			bool visible = !_wide;
#if ANDROID
			if (visible)
			{
				bool wasHidden = !Shell.GetTabBarIsVisible(page);

				// Pages hidden earlier keep that flag; without clearing it, selecting one of them later
				// would hide the bar again and replay the animation (switching tabs in a wide window and
				// then selecting the previous tab in a narrow one, for example).
				foreach (Page hidden in _hiddenTabBarPages)
				{
					if (!ReferenceEquals(hidden, page))
						Shell.SetTabBarIsVisible(hidden, true);
				}

				_hiddenTabBarPages.Clear();

				// Position first, then let the shell show it: otherwise the bar flashes for one frame at
				// its final place before the animation starts (returning from the preferences did that).
				if (wasHidden)
					ShellTabBarAnimator.AnimateIn(() => Shell.SetTabBarIsVisible(page, true));
			}
			else if (Shell.GetTabBarIsVisible(page))
			{
				_hiddenTabBarPages.Add(page);

				// The animation runs first, so the shell hides the bar after it slid out.
				ShellTabBarAnimator.AnimateOut(() => Shell.SetTabBarIsVisible(page, false));
			}
#else
			Shell.SetTabBarIsVisible(page, visible);
#endif
		}

		// The pages whose tab bar flag was set to hidden; it has to be cleared when the bar returns.
		private readonly HashSet<Page> _hiddenTabBarPages = new();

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

		// True while the preferences are being pushed: the toolbar stays reachable during the animation,
		// and a second push of the same page would attach it twice.
		private bool _preferenceOpening;

		private async void ToolbarItem_Clicked(object sender, EventArgs e)
		{
			// The preferences replace the whole screen instead of staying above the selected tab, and the
			// toolbar lives on the shell itself, so it stays reachable while the page is open.
			if (_preferenceOpening
				|| CurrentPage is WkcCommunicator.PreferencePage
				|| Navigation.NavigationStack.Contains(PreferencePage))
				return;

			_preferenceOpening = true;
			try
			{
				ScrollPositionKeeper.Capture(CurrentPage);
				HideToolbarItems();
				PlayTabBarExit();

				// The rail goes away together with the push, and its picture covers the column the flyout
				// gives back, so nothing is unpacked for a frame (that flashed black).
				if (_wide)
					HideRail();

				// A push that is interrupted (a back press before the transition ends) never reports a
				// navigation, so the chrome is put back on its own shortly after, whatever happens to it.
				_ = ReconcileChromeLaterAsync();

				await this.Navigation.PushAsync(PreferencePage);
			}
			finally
			{
				_preferenceOpening = false;
			}
		}

		/// <summary>Puts the chrome back after a moment, should the navigation never settle.</summary>
		private async Task ReconcileChromeLaterAsync()
		{
			await Task.Delay(700);
			ReconcileChrome();
		}

		/// <summary>Slides the rail of a wide window out and closes the flyout it lives in.</summary>
		private void HideRail()
		{
#if ANDROID
			if (Rail.Handler?.PlatformView is Android.Views.View railView)
			{
				ShellTabBarAnimator.AnimateRailOut(railView, () => FlyoutBehavior = FlyoutBehavior.Disabled);
				return;
			}
#endif
			FlyoutBehavior = FlyoutBehavior.Disabled;
		}

		/// <summary>
		/// Slides the bottom tab bar out while the preferences push in, and hides it once it is gone. A wide
		/// window shows no bar: the rail replaces it and keeps showing.
		/// </summary>
		private void PlayTabBarExit()
		{
#if ANDROID
			if (CurrentPage is not { } page || page is WkcCommunicator.PreferencePage)
				return;

			// A wide window shows no bar at all (the rail replaces it), and the pushed page must not put
			// it back either: it simply stays hidden.
			if (_wide)
			{
				Shell.SetTabBarIsVisible(PreferencePage, false);
				return;
			}

			// The page keeps the bar visible while it slides out; the shell hides it afterwards.
			Shell.SetTabBarIsVisible(PreferencePage, true);
			ShellTabBarAnimator.AnimateOut(() =>
			{
				Shell.SetTabBarIsVisible(PreferencePage, false);
				Shell.SetTabBarIsVisible(page, false);
			});
#endif
		}

		/// <summary>
		/// Takes the shell toolbar items off the shell, for example while PreferencePage is open.
		/// </summary>
		private void HideToolbarItems()
		{
			HiddenToolbarItems.AddRange(ToolbarItems);
			ToolbarItems.Clear();
		}

		/// <summary>
		/// Puts the toolbar items back, for example when PreferencePage is navigated from.
		/// </summary>
		public void RevealToolbarItems()
		{
			foreach (var toolbarItem in HiddenToolbarItems.ToArray())
			{
				if (!ToolbarItems.Contains(toolbarItem))
					ToolbarItems.Add(toolbarItem);

				HiddenToolbarItems.Remove(toolbarItem);
			}
		}

		// True while the navigation that a popup interrupted is started again.
		private bool _replayingNavigation;

		/// <summary>
		/// A navigation that runs while a popup is showing (or is still opening) is pushed on the popup page:
		/// it comes in from the bottom and without the toolbar, and the popup only appears after it. The popup
		/// is closed first and the same navigation then runs on the shell, which gives it its normal
		/// transition and its title bar.
		/// </summary>
		private void AppShell_Navigating(object? sender, ShellNavigatingEventArgs e)
		{
			if (_replayingNavigation || !PopupPresenter.IsOpen)
				return;

			string location = e.Target?.Location?.OriginalString ?? "";

			// The popup is shown through a shell route of its own; it is not a navigation of the user.
			if (location.Contains("PopupPage", StringComparison.OrdinalIgnoreCase))
				return;
			if (!e.CanCancel)
				return;

			e.Cancel();

			if (string.IsNullOrEmpty(location))
				return;

			_replayingNavigation = true;
			Dispatcher.Dispatch(async () =>
			{
				try
				{
					await PopupPresenter.CloseCurrentAsync();
					await GoToAsync(location);
				}
				catch (Exception ex)
				{
					Debug.WriteLine($"Replaying the navigation after a popup failed: {ex.Message}");
				}
				finally
				{
					_replayingNavigation = false;
				}
			});
		}

		private void AppShell_Navigated(object? sender, ShellNavigatedEventArgs e) => ReconcileChrome();
	}
}
