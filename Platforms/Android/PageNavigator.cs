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
				Window.DecorView.SystemUiVisibility = (StatusBarVisibility)SystemUiFlags.LightStatusBar;

			var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
			root.SetBackgroundColor(surface);

			// The title bar is the Material toolbar, not a hand drawn row: it brings the back arrow, the
			// title style of Material 3 and no shadow under the bar.
			var bar = new Google.Android.Material.AppBar.MaterialToolbar(this);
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

			AView content = page.ToPlatform(mauiContext);
			root.AddView(content, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

			SetContentView(root);
		}


		/// <summary>Closes the window with the reverse transition.</summary>
		public void FinishHost()
		{
			if (IsFinishing)
				return;

			Finish();
			OverridePendingTransition(Resource.Animation.page_pop_enter, Resource.Animation.page_pop_exit);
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
