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

		// Toolbar items taken off the shell while the full screen PreferencePage is open.
		private readonly List<ToolbarItem> HiddenToolbarItems = new();

		public PreferencePage PreferencePage { get; private set; } = new();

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
					&& _preferenceOpened
					&& Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is not PageHostActivity)
					PreferenceClosed();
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
			};

			// The rail only reports taps; the shell owns which destination is selected, so the tab bar
			// and the rail always agree.
			Rail.SelectionRequested += (_, index) => _ = SelectTabAsync(index);

			// The preferences are a route instead of a page pushed by hand: a page pushed into the section of
			// another tab showed that tab under the title of the page on .NET 11. A route always opens in the
			// section that is selected, so it works from every tab.
			Routing.RegisterRoute(RouteName, typeof(PreferencePage));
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
			Shell.SetFlyoutWidth(this, wide ? Controls.NavigationRail.RailWidth : 0);
			ApplyChrome();

			// The shell is rebuilt while the window rotates and has no page for a moment, so the chrome is
			// applied again while the new layout settles; the first rotation after a portrait start needs the
			// later passes as well (the flyout is not ready yet when the size changes).
			foreach (int delay in new[] { 120, 320, 700 })
			{
				Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(delay), () =>
				{
					ApplyChrome();
					SyncRailSelection();
				});
			}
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

		/// </summary>
		private void ApplyChrome()
		{
			bool fullScreen = _preferenceOpened;
			bool railVisible = _wide && !fullScreen;
			if (railVisible)
			{
				// The flyout closes together with the rail (see HideRail), so the content is set again here: it
				// gives the rail a fresh platform view even after the flyout was taken apart, and a page pushed
				// and popped in a wide window always finds the rail again.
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
				ShellTabBarAnimator.SetBarVisible(false);

				// The first rotation after a portrait start still finds a flyout that was taken apart while it
				// had no platform view (the rail is not attached then); the view of the rail is rebuilt by
				// handing it to the flyout again with a fresh handler.
				if (Rail.Handler?.PlatformView is not Android.Views.View railView || !railView.IsAttachedToWindow)
				{
					Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(60), () =>
					{
						if (!_wide || _preferenceOpened)
							return;

						Rail.Handler?.DisconnectHandler();
						Rail.Handler = null;
						FlyoutContent = null;
						FlyoutContent = Rail;
						Rail.IsVisible = true;
						FlyoutBehavior = FlyoutBehavior.Locked;
					});
				}
			}
			else
			{
				// Full screen or a narrow window: the drawer is closed, otherwise its column stays beside the
				// page as a light strip even when the rail is hidden.
				// The drawer is closed in a narrow window, so its column does not take a strip beside the
				// page (a closed width still leaves the content pushed to the right).
				Rail.IsVisible = false;
				FlyoutBehavior = FlyoutBehavior.Disabled;
				Shell.SetFlyoutWidth(this, Controls.NavigationRail.RailWidth);
			}

			if (fullScreen)
			{
				// The preferences are full screen: the bar is hidden once the page is shown.
				if (ShownPage is { } shown)
					Shell.SetTabBarIsVisible(shown, false);
				Rail.IsVisible = false;
				ShellTabBarAnimator.SetBarVisible(false);
			}
			else
			{
				ApplyTabBarVisibility();
			}

			// The drawer is closed by a rotation and the rail lives inside it: it is opened again here, and once
			// more when the new layout of the window has settled.
			if (_wide && !_preferenceOpened)
			{
				ShellTabBarAnimator.RestoreRailView();
				Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), () => ShellTabBarAnimator.RestoreRailView());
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

			if (Navigation.NavigationStack.Count > 1 || ShownPage is WkcCommunicator.PreferencePage)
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
				if (ShownPage is WkcCommunicator.PreferencePage || Navigation.NavigationStack.Count > 1)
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
			if (_preferenceOpened && Platform.CurrentActivity is not PageHostActivity)
				PreferenceClosed();
			base.OnAppearing();
			ReconcileChrome();

			// An app that starts in a wide window has no window size while the shell is created, so the
			// rail would not be shown until the next rotation.
			if (Window is { } window)
			{
				UpdateLayoutMode(window.Width, window.Height);
				return;
			}

			Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(250), () =>
			{
				if (Window is { } later)
					UpdateLayoutMode(later.Width, later.Height);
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
#if ANDROID
			ShellTabBarAnimator.InstallImmediateJump(this);
#endif
			if (Navigation.NavigationStack.Count > 1)
				HideToolbarItems();
			else
				RevealToolbarItems();

			SyncRailSelection();
		}

		// True while a destination switch is leaving a pushed page.
		private bool _switchingDestination;

		// The page that was shown when the preferences were pushed: it slides back by half the width, so it
		// is still visible next to the pushed page and is returned to its place when the page is popped.
		private Page? _preferenceBackground;

		// The platform view of that page, captured before the push: the page may be detached by the time the
		// motion is played, and its view is what slides back and is dimmed.
		private Android.Views.View? _preferenceBackgroundView;

		private bool ShowDestination(ShellItem item, int index)
		{
#if ANDROID
			// Selecting a section through the shell makes the platform pager slide across every page in
			// between, which are not built yet and stay blank during the transition; the pager jumps to
			// the destination instead and only that page is shown.
			if (ShellTabBarAnimator.JumpToSection(this, index)
				&& ReferenceEquals(item.CurrentItem, item.Items[index]))
			{
				SyncRailSelection();
				return true;
			}
#endif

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
			if (ShownPage is not { } page || page is WkcCommunicator.PreferencePage)
			{
#if ANDROID
				// A rotation rebuilds the shell and leaves no page for a moment: the bar is set directly so the
				// chrome is never left in the wrong form until the next navigation.
				ShellTabBarAnimator.SetBarVisible(!_wide);
#endif
				return;
			}
			bool visible = !_wide;
#if ANDROID
			if (visible)
			{
				// The shell only creates the bar for a page whose flag is visible: the flag is set again
				// before the platform bar is shown, otherwise a rotation leaves the bar missing (the shell
				// never creates it while the flag is false).
				Shell.SetTabBarIsVisible(page, true);
				foreach (Page hidden in _hiddenTabBarPages)
					Shell.SetTabBarIsVisible(hidden, true);

				_hiddenTabBarPages.Clear();
				_barSlidOut = false;

				// The bar is re-tinted every time it comes back: the platform view is rebuilt on some
				// versions, and a rebuilt bar falls back to the Material purple.
				ApplyTabBarColors();
				ShellTabBarAnimator.SetBarVisible(true);
			}
			else
			{
				_hiddenTabBarPages.Add(page);

				// The bar is hidden at once instead of sliding out: a rotation reports size changes while the
				// shell re-applies its chrome, and an interrupted slide left the bar visible next to the rail.
				Shell.SetTabBarIsVisible(page, false);
				ShellTabBarAnimator.SetBarVisible(false);
				_barSlidOut = true;
			}
#endif
		}

		// The pages whose tab bar flag was set to hidden; it has to be cleared when the bar returns.
		private readonly HashSet<Page> _hiddenTabBarPages = new();

		// Whether the bar is hidden right now: a page pushed in a narrow window hides it, and the return has to
		/// <summary>
		/// <summary>
		/// The title bar takes the surface role and the on-surface title of the palette; the appearance of the
		/// title is applied on the platform toolbar.
		/// </summary>
		private void ApplyTitleBar()
		{
			SetValue(Shell.BackgroundColorProperty, ThemePalette.Surface);
			SetValue(Shell.TitleColorProperty, ThemePalette.TitleText);
#if ANDROID
			ShellTabBarAnimator.ApplyTitleAppearance();
#endif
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
#if ANDROID
			ShellTabBarAnimator.ApplyTabBarTint(
				ThemePalette.TabBarSelected.ToPlatform(),
				ThemePalette.TabBarUnselected.ToPlatform());
#endif
		}

		// slide it back in instead of just making it appear.
		private bool _barSlidOut;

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

		// Whether the preferences are on screen. It is kept here instead of asking the shell: on .NET 11 the
		// navigation stack of the current section still holds the page after a pop, which made the next tap
		// return early and leave the tab content under the title of the preferences.
		private bool _preferenceOpened;

		private async void ToolbarItem_Clicked(object sender, EventArgs e)
		{
			// A tap on the toolbar while a popup is opening takes over: the popup is dropped first.
			if (PopupPresenter.IsOpen)
			{
				await PopupPresenter.AbandonAsync();
			}

			if (_preferenceOpened)
				return;

			// The preferences open in a window of their own: the platform animates both pages there, which a
			// page pushed into the shell cannot do (see PageNavigator).
			ScrollPositionKeeper.Capture(ShownPage);
			if (PageNavigator.Open(new PreferencePage()))
				_preferenceOpened = true;
		}

		/// <summary>The page window was closed; the chrome of the shell comes back.</summary>
		public void PreferenceClosed()
		{
			_preferenceOpened = false;
			// The page window is gone: the chrome and the covered page are brought back.
			if (ShownPage is MainPage covered)
				covered.RefreshContent();

			Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () =>
			{
				ApplyChrome();
				SyncRailSelection();
			});
		}

		/// <summary>Clears the handlers of the preferences pages that are still in the navigation stack.</summary>
		public void ClearPreferenceEvents()
		{
			foreach (Page page in Navigation.NavigationStack)
			{
				if (page is WkcCommunicator.PreferencePage preferences)
					preferences.ClearEvents();
			}
		}

		/// <summary>
		/// Closes the preferences with the slide they were opened with. The back button of the page and the
		/// system back key both end up here (see <see cref="PreferencePage"/>), so the two never differ.
		/// </summary>
		public async Task ClosePreferenceAsync()
		{
			if (!_preferenceOpened)
				return;

#if ANDROID
			_preferenceBackground = null;
			Android.Views.View? behind = _preferenceBackgroundView;
			_preferenceOpened = false;
			_preferenceBackground = null;
			_preferenceBackgroundView = null;

			// The platform pop is used together with the push transition, so both directions match.
			await ShellNavigationAnimator.PopOutAsync(
				ShownPage as WkcCommunicator.PreferencePage ?? PreferencePage,
				() => _ = Navigation.PopAsync(false));

			// The chrome is applied once the navigation has settled.
			Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(120), () =>
			{
				ApplyChrome();
				SyncRailSelection();
			});
#else
			await Navigation.PopAsync();
#endif

			ReconcileChrome();
		}

		/// <summary>
		/// The system back key closes the preferences through <see cref="ClosePreferenceAsync"/> as well, so the
		/// slide of the push is played in reverse instead of the platform transition.
		/// </summary>
		protected override bool OnBackButtonPressed()
		{
			if (_preferenceOpened)
			{
				_ = ClosePreferenceAsync();
				return true;
			}

			return base.OnBackButtonPressed();
		}

		/// <summary>Puts the chrome back after a moment, should the navigation never settle.</summary>
		private async Task ReconcileChromeLaterAsync()
		{
			await Task.Delay(700);
			ReconcileChrome();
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
		}
	}
}
