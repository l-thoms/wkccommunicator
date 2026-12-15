using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using AColor = Android.Graphics.Color;
using AView = Android.Views.View;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Platform;

namespace WkcCommunicator
{
	/// <summary>
	/// Opens a page in an activity of its own, with the transition of the platform window.
	///
	/// A page pushed into the shell cannot be animated from the outside: the platform AView of the covered
	/// page is taken out of the fragment container as soon as the push runs, and that container refuses
	/// views that do not belong to a fragment (so neither the previous page nor a scrim can be kept). An
	/// activity window keeps both pages alive for the whole transition, which is what the settings of the
	/// phone use as well.
	///
	/// Any page can be opened this way; nothing here knows the preferences.
	/// </summary>
	internal static class PageNavigator
	{
		// The page is handed over in the process instead of through the intent: a page is an object with
		// state and event handlers, not a serializable description.
		private static Page? _pending;
		private static bool _opening;

		/// <summary>Opens <paramref name="page"/>; returns false when a window cannot be started.</summary>
		public static bool Open(Page page)
		{
			if (_opening || Platform.CurrentActivity is not { } activity)
				return false;

			_opening = true;
			_pending = page;
			try
			{
				activity.StartActivity(new Intent(activity, typeof(PageHostActivity)));
				activity.OverridePendingTransition(Resource.Animation.page_enter, Resource.Animation.page_exit);
				return true;
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"The page window could not be opened: {ex.Message}");
				_pending = null;
				return false;
			}
			finally
			{
				_opening = false;
			}
		}

		/// <summary>The page the window that is starting has to show.</summary>
		internal static Page? TakePending()
		{
			Page? page = _pending;
			_pending = null;
			return page;
		}

		/// <summary>Closes the window of the page that is in front, if that is a page window.</summary>
		public static bool Close()
		{
			if (Platform.CurrentActivity is not PageHostActivity host)
				return false;

			host.FinishHost();
			return true;
		}
	}

	/// <summary>
	/// The window that shows a page opened through <see cref="PageNavigator"/>. The title bar is drawn here,
	/// in the colours of the toolbar of the shell, instead of the action bar of the theme: the page keeps its
	/// own look and is not covered by a bar of the platform.
	/// </summary>
	[Activity(
		Label = "Page",
		Theme = "@style/Maui.MainTheme.NoActionBar",
		Exported = false,
		ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.SmallestScreenSize | ConfigChanges.LayoutDirection)]
	public sealed class PageHostActivity : MauiAppCompatActivity
	{
		private int _statusBarHeight;
		private LinearLayout? _root;
		private Google.Android.Material.AppBar.MaterialToolbar? _bar;
		private Page? _page;
		private int _rampVersion = -1;

		protected override void OnCreate(Bundle? savedInstanceState)
		{
			base.OnCreate(savedInstanceState);

			// The context of the running application carries the handlers; the service provider of the app
			// does not register an IMauiContext of its own.
			IMauiContext? mauiContext = Microsoft.Maui.Controls.Application.Current?.Handler?.MauiContext;
			Page? page = PageNavigator.TakePending();
			if (page is null || mauiContext is null)
			{
				System.Diagnostics.Debug.WriteLine("[page] could not be shown: the page or the context is missing.");
				Finish();
				return;
			}

			Android.Graphics.Color surface = WkcCommunicator.Utils.Ui.ThemePalette.Surface.ToPlatform();
			Android.Graphics.Color title = WkcCommunicator.Utils.Ui.ThemePalette.TitleText.ToPlatform();
			_statusBarHeight = StatusBarHeight;

			Window?.SetStatusBarColor(surface);
			if (Window is not null)
				AndroidX.Core.View.WindowCompat.GetInsetsController(Window, Window.DecorView)!
					.AppearanceLightStatusBars = !WkcCommunicator.Utils.Ui.AppColors.IsDarkMode;

			var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
			root.SetBackgroundColor(surface);
			_root = root;

			// The title bar is the Material toolbar, not a hand drawn row: it brings the back arrow, the
			// title style of Material 3 and no shadow under the bar.
			var bar = new Google.Android.Material.AppBar.MaterialToolbar(this);
			_bar = bar;
			// The appearance has to be set before the title, otherwise the title keeps the default style.
			bar.SetNavigationIcon(Resource.Drawable.abc_ic_ab_back_material);
			bar.NavigationIcon?.SetTint(WkcCommunicator.Utils.Ui.ThemePalette.ToolbarIcon.ToPlatform());
			bar.SetTitleTextColor(title.ToArgb());
			bar.Title = page.Title;
			bar.SetBackgroundColor(surface);
			// The bar runs under the status bar, so its content is kept below it.
			bar.SetPadding(0, _statusBarHeight, 0, 0);
			bar.SetNavigationOnClickListener(new ToolbarBack(this));
			root.AddView(bar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

			// The page is not a child of the window of the application, so it does not hear the changes of the
			// resources of the application; it carries the colours of the mode that is on screen in its own
			// resources instead, which are kept up to date here (see AppColors.ApplyThemeTo).
			_page = page;
			SyncPageThemeResource();
			SyncPageRamps();
			WkcCommunicator.Utils.Ui.AppColors.ApplyThemeTo(page.Resources);

			AView content = page.ToPlatform(mauiContext);
			if (content.Parent != null)
				content.RemoveFromParent();
			root.AddView(content, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

			SetContentView(root);

			WkcCommunicator.Utils.Ui.AppColors.Changed += OnColorsChanged;
			if (Microsoft.Maui.Controls.Application.Current is { } application)
				application.RequestedThemeChanged += OnRequestedThemeChanged;
		}

		protected override void OnDestroy()
		{
			WkcCommunicator.Utils.Ui.AppColors.Changed -= OnColorsChanged;
			if (Microsoft.Maui.Controls.Application.Current is { } application)
				application.RequestedThemeChanged -= OnRequestedThemeChanged;
			base.OnDestroy();
		}

		private void OnColorsChanged(object? sender, EventArgs e) => RepaintChrome();

		private void OnRequestedThemeChanged(object? sender, AppThemeChangedEventArgs e) => RepaintChrome();

		/// <summary>
		/// Gives the page the theme of the application in its own resources: the page is not a child of the window of
		/// the application, so the notification of a theme switch never reaches it, and an <c>AppThemeBinding</c>
		/// (which listens for that notification on the element it is applied to) would keep the Light or the Dark
		/// branch it was created with. The key is the one MAUI uses to carry that notification.
		/// </summary>
		private void SyncPageThemeResource()
		{
			if (_page is not { } page)
				return;

			object theme = WkcCommunicator.Utils.Ui.AppColors.IsDarkMode ? AppTheme.Dark : AppTheme.Light;
			string key = Microsoft.Maui.Controls.AppThemeBinding.AppThemeResource;

			if (!page.Resources.TryGetValue(key, out object? current) || !Equals(current, theme))
				page.Resources[key] = theme;
		}

		/// <summary>
		/// Keeps the tone ramps (Neutral*, Gray* …) of the page in step with the scheme: they are rewritten when the
		/// theme colour changes, and the page, not being in the tree of the application, is not told by itself.
		/// </summary>
		private void SyncPageRamps()
		{
			if (_page is not { } page)
				return;

			if (_rampVersion == WkcCommunicator.Utils.Ui.AppColors.RampVersion)
				return;

			_rampVersion = WkcCommunicator.Utils.Ui.AppColors.RampVersion;
			WkcCommunicator.Utils.Ui.AppColors.ApplyRampsTo(page.Resources);
		}

		/// <summary>Paints the window, the title bar and its bar with the colours that are on screen now.</summary>
		private void RepaintChrome()
		{
			RunOnUiThread(() =>
			{
				Android.Graphics.Color surface = WkcCommunicator.Utils.Ui.ThemePalette.Surface.ToPlatform();
				Android.Graphics.Color title = WkcCommunicator.Utils.Ui.ThemePalette.TitleText.ToPlatform();

				// The page follows the same change through its own dictionary (it is not in the tree of the
				// application, so the application cannot tell it).
				SyncPageThemeResource();
				SyncPageRamps();

				if (_page is { } page)
					WkcCommunicator.Utils.Ui.AppColors.ApplyThemeTo(page.Resources);

				Window?.SetStatusBarColor(surface);
				Window?.DecorView?.SetBackgroundColor(surface);
				_root?.SetBackgroundColor(surface);

				if (_bar is not null)
				{
					_bar.SetBackgroundColor(surface);
					_bar.SetTitleTextColor(title.ToArgb());
					_bar.NavigationIcon?.SetTint(WkcCommunicator.Utils.Ui.ThemePalette.ToolbarIcon.ToPlatform());
				}

				if (Window is not null)
					AndroidX.Core.View.WindowCompat.GetInsetsController(Window, Window.DecorView)!
						.AppearanceLightStatusBars = !WkcCommunicator.Utils.Ui.AppColors.IsDarkMode;
			});
		}


		/// <summary>Closes the window with the reverse transition.</summary>
		public void FinishHost()
		{
			if (IsFinishing)
				return;
			Finish();
		}

		/// <summary>The system back key closes the window with the reverse transition.</summary>
		public override void OnBackPressed()
		{
			FinishHost();
		}

		private int Dp(int value) =>
			(int)Math.Round(value * (Resources?.DisplayMetrics?.Density ?? 1f));

		private int StatusBarHeight
		{
			get
			{
				int id = Resources?.GetIdentifier("status_bar_height", "dimen", "android") ?? 0;
				return id == 0 ? Dp(24) : Resources!.GetDimensionPixelSize(id);
			}
		}

		private AColor RoleColor(string role, string fallback)
		{
			try
			{
				int id = Resources?.GetIdentifier(role, "AColor", PackageName) ?? 0;
				if (id != 0)
					return new AColor(Resources!.GetColor(id, Theme));
			}
			catch
			{
				// The fallback below is the colour of the shell.
			}

			return AColor.ParseColor(fallback);
		}
	}

	/// <summary>Closes the window from the back arrow of the toolbar.</summary>
	internal sealed class ToolbarBack(PageHostActivity host) : Java.Lang.Object, AView.IOnClickListener
	{
		public void OnClick(AView? view) => host.FinishHost();
	}
}
