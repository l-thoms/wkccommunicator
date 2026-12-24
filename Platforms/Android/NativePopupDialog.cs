using System.Diagnostics;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using AView = Android.Views.View;
using ADialog = Android.App.Dialog;
using AColor = Android.Graphics.Color;
using AndroidX.Fragment.App;
using AndroidX.Activity;
using Microsoft.Maui.Platform;
using WkcCommunicator.Utils.Ui;

namespace WkcCommunicator.Platforms.Android
{
	/// <summary>
	/// Shows a MAUI view as a popup, on a dialog window of its own.
	///
	/// The popup is not a page of the shell: it is a dialog fragment whose window fills the screen, paints no
	/// background and holds two views of ours 闂?a scrim that dims the app and the surface that holds the MAUI
	/// content. Everything the transition touches is therefore ours: the scrim fades with the same alpha the
	/// status bar gets, the surface fades and scales in, a tap on the scrim closes the popup, and dismissing
	/// the fragment is the only way the window can go away, so a closed popup can never stay on top of the app
	/// and swallow its touches.
	/// </summary>
	public sealed class NativePopupDialog : DialogFragment
	{
		public const string Tag = "wkc-popup";

		private const float DimOpacity = 0.32f;
		private const float StartScale = 0.92f;

		private FrameLayout? _root;
		private AView? _scrim;
		private FrameLayout? _host;
		private AView? _content;
		private bool _closing;
		private float _startOffset;
		private float _scrimAlpha;

		/// <summary>The platform view of the MAUI content, set before the fragment is shown.</summary>
		public AView? ContentView { get; set; }

		/// <summary>Whether the popup is on its way out (its transition is running).</summary>
		public bool IsClosing => _closing;

		/// <summary>Called when the popup asked to be closed (scrim or back key).</summary>
		public event EventHandler? CloseRequested;

		/// <summary>Called once the window of the popup is gone.</summary>
		public event EventHandler? Dismissed;

		public static NativePopupDialog? Current { get; private set; }

		// Every popup reports the dim of its scrim; the status bar follows the combination, so a popup that
		// opens while another one is closing keeps the bar where it is instead of starting over.
		private static readonly HashSet<NativePopupDialog> s_open = new();

		/// <summary>The combined dim of the popups that are on screen (0 clear, 1 fully dimmed).</summary>
		internal static float CurrentStatusBarDim
		{
			get
			{
				float clear = 1f;
				foreach (NativePopupDialog popup in s_open)
					clear *= 1f - Math.Clamp(popup._scrimAlpha, 0f, 1f);

				return 1f - clear;
			}
		}

		public override ADialog OnCreateDialog(Bundle? savedInstanceState)
		{
			var dialog = base.OnCreateDialog(savedInstanceState) ?? throw new InvalidOperationException("No dialog");
			dialog.SetCancelable(false);
			dialog.SetCanceledOnTouchOutside(false);

			if (dialog.Window is { } window)
			{
				window.RequestFeature(WindowFeatures.NoTitle);
				window.SetBackgroundDrawableResource(global::Android.Resource.Color.Transparent);
				window.ClearFlags(WindowManagerFlags.DimBehind);
				window.SetDimAmount(0f);

				// The window itself does not animate (that moved the scrim with the dialog); the transition
				// belongs to the views inside it.
				window.SetWindowAnimations(0);
			}

			// The back key runs the closing transition instead of dropping the window in one frame.
			dialog.SetOnKeyListener(new BackKeyListener(this));

			return dialog;
		}

		public override AView OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
		{
			var context = RequireContext();

			var root = new FrameLayout(context) { LayoutParameters = MatchParent() };

			_scrim = new AView(context) { LayoutParameters = MatchParent() };
			_scrim.SetBackgroundColor(AColor.Black);
			_scrim.Alpha = 0f;
			_scrim.Click += (_, _) => RequestClose();
			root.AddView(_scrim);

			_host = new FrameLayout(context)
			{
				LayoutParameters = new FrameLayout.LayoutParams(
					ViewGroup.LayoutParams.MatchParent,
					ViewGroup.LayoutParams.MatchParent)
				{
					Gravity = GravityFlags.Center,
				},
			};
			root.AddView(_host);

			_root = root;

			if (ContentView is { } contentView)
				SetContent(contentView);
			return root;
		}

		public override void OnStart()
		{
			base.OnStart();

			if (Dialog?.Window is { } window)
			{
				window.SetWindowAnimations(0);
				window.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
				// The widgets of the popup (fields, switches) belong to the activity in front even though their
				// window is a dialog of its own; the themed handlers repaint this window together with it.
				WkcCommunicator.Controls.ThemedHandlers.SetOverlayRoot(window.DecorView);
			}

			Current = this;

			// The first frame of the window is the first frame of the transition.
			_scrimAlpha = 0f;
			s_open.Add(this);
			PaintSharedStatusBar(Activity);
			AnimateIn();
		}

		public override void OnDestroyView()
		{
			if (ReferenceEquals(Current, this))
				Current = null;

			_root = null;
			_scrim = null;
			_host = null;
			_content = null;

			base.OnDestroyView();
		}

		public override void OnDismiss(global::Android.Content.IDialogInterface dialog)
		{
			// The window can be dismissed by the system at any time; the popup leaves the dim of the bar here
			// as well, so a dismissal that did not come through DismissNow cannot leave the bar dimmed.
			if (s_open.Remove(this))
			{
				PaintSharedStatusBar(Activity);
			}

			base.OnDismiss(dialog);

			if (ReferenceEquals(Current, this))
			{
				Current = null;
				WkcCommunicator.Controls.ThemedHandlers.SetOverlayRoot(null);
			}

			Dismissed?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>Puts the MAUI view into the window and measures it.</summary>
		public void SetContent(AView platformView)
		{
			_content = platformView;

			if (_host is null)
				return;

			_host.RemoveAllViews();

			var layout = new FrameLayout.LayoutParams(
				ViewGroup.LayoutParams.MatchParent,
				ViewGroup.LayoutParams.MatchParent)
			{
				Gravity = GravityFlags.Center,
			};

			platformView.LayoutParameters = layout;
			platformView.Alpha = 0f;
			_startOffset = 18f * ((RequireContext().Resources?.DisplayMetrics?.Density) ?? 1f);
			platformView.TranslationY = _startOffset;

			_host.AddView(platformView);
		}
		public void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

		/// <summary>Runs the opening transition.</summary>
		public void AnimateIn()
		{
			float scale = AnimationScale();

			if (scale <= 0f)
			{
				Apply(1f);
				return;
			}

			AnimateFrom(0f, 1f, (long)Math.Round(250 * scale), null);
		}

		/// <summary>
		/// Runs the closing transition and dismisses the window when it ends.
		/// </summary>
		public void AnimateOutAndDismiss()
		{
			if (_closing)
				return;

			_closing = true;

			float scale = AnimationScale();

			if (scale <= 0f)
			{
				DismissNow();
				return;
			}

			AnimateFrom(1f, 0f, (long)Math.Round(150 * scale), DismissNow, true);

			// The window has to go away even if the animator never reports its end (it is stopped when the
			// window loses focus), otherwise it stays on top of the next popup and takes its touches.
			_root?.PostDelayed(DismissNow, (long)Math.Round(150 * scale) + 250);
		}

		/// <summary>
		/// Moves the transition from one end to the other with a single animator: the scrim, the surface and
		/// the status bar are all updated in the same frame, so a dropped frame cannot make one of them lag
		/// behind the others.
		/// </summary>
		private void AnimateFrom(float from, float to, long duration, Action? onEnd, bool closing = false)
		{
			var animator = global::Android.Animation.ValueAnimator.OfFloat(from, to);
			if (animator is null)
			{
				Apply(to);
				onEnd?.Invoke();
				return;
			}

			animator.SetDuration(duration);
			animator.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
			animator.Update += (_, e) => Apply((float)(e.Animation?.AnimatedValue ?? to), closing);

			if (onEnd is not null)
				animator.AnimationEnd += (_, _) => onEnd();

			animator.Start();
		}

		/// <summary>Puts every part of the transition at <paramref name="progress"/> (0 closed, 1 open).</summary>
		private void Apply(float progress, bool closing = false)
		{
			float value = Math.Clamp(progress, 0f, 1f);

			if (_scrim is not null)
				_scrim.Alpha = DimOpacity * value;

			if (_content is not null)
			{
				_content.Alpha = value;
				_content.TranslationY = (closing ? -1 : 1) * _startOffset * MathF.Pow(1 - value, 3);
			}

			_scrimAlpha = DimOpacity * value;
			PaintSharedStatusBar(Activity);
		}
		/// <summary>
		/// Paints the status bar with the combined dim of the popups that are on screen: two popups that
		/// overlap dim the bar as much as they dim the page, and the tone never jumps back when one closes
		/// while the next opens. With no popup left the bar returns to the theme.
		/// </summary>
		private static void PaintSharedStatusBar(global::Android.App.Activity? hostActivity = null)
		{
			ApplyBarDim(CurrentStatusBarDim, hostActivity);
		}

		/// <summary>Re-applies the current popup dim to the bar of the window that is in front.</summary>
		internal static void RefreshStatusBar(global::Android.App.Activity? hostActivity = null)
		{
			ApplyBarDim(CurrentStatusBarDim, hostActivity);
		}

		// The scrim that covers the band of the bar on the versions that draw behind it. It belongs to the window
		// of the activity that is in front, because a page opened in its own window (PageHostActivity) has a band
		// of its own and the bar of the shell is not on screen then.
		private static AView? s_barScrim;
		private static global::Android.Views.ViewGroup? s_barScrimParent;

		/// <summary>
		/// Paints the bar of the activity that is in front with <paramref name="dim"/> of the popup scrim: 0 is the
		/// theme bar of the app, 1 the fully dimmed one.
		/// </summary>
		private static void ApplyBarDim(float dim, global::Android.App.Activity? targetActivity = null)
		{
			try
			{
				global::Android.App.Activity? activity = targetActivity
					?? Microsoft.Maui.ApplicationModel.Platform.CurrentActivity;
				if (activity is null || activity.Window is not { } window)
					return;

				float alpha = Math.Clamp(dim, 0f, 1f);

				bool night = AppColors.IsDarkMode;
				var surface = AppColors.Surface(night).ToPlatform();
				bool shell = activity is MainActivity;

				if (!OperatingSystem.IsAndroidVersionAtLeast(35))
				{
					// The platform paints the bar of the window, so the dim is its colour.
					float factor = 1f - alpha;

					window.SetStatusBarColor(AColor.Argb(
						255,
						(int)Math.Round(surface.R * factor),
						(int)Math.Round(surface.G * factor),
						(int)Math.Round(surface.B * factor)));
				}
				else if (!shell)
				{
					// These versions ignore that colour and let the app draw behind the bar. The window of the
					// shell paints its whole band itself (below), so only a page window needs a view of its own.
					ApplyBarScrim(activity, window, alpha);
				}

				// The window of the shell paints its whole band itself (the rail keeps its colour).
				if (activity is MainActivity main)
					main.ApplyStatusBarBand(1f - alpha);

				// Icons are white while the bar is dimmed; without a dim they follow the theme.
				// Keep this after the band/scrim: an unavailable controller must not skip the mask.
				AndroidX.Core.View.WindowCompat.GetInsetsController(window, window.DecorView)?
					.AppearanceLightStatusBars = alpha <= 0.02f && !night;
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"Painting the status bar failed: {ex.Message}");
			}
		}

		/// <summary>The band of the bar of <paramref name="activity"/>, dimmed by the alpha of the popup.</summary>
		private static void ApplyBarScrim(global::Android.App.Activity activity, global::Android.Views.Window window, float alpha)
		{
			if (window.DecorView is not global::Android.Views.ViewGroup decor)
				return;

			if (s_barScrim is null || !ReferenceEquals(s_barScrimParent, decor) || s_barScrim.Parent is null)
			{
				s_barScrim = new AView(activity);
				s_barScrim.SetBackgroundColor(AColor.Black);
				s_barScrim.Clickable = false;
				s_barScrim.Focusable = false;
				s_barScrim.Alpha = 0f;

				decor.AddView(s_barScrim, new FrameLayout.LayoutParams(
					ViewGroup.LayoutParams.MatchParent, 0)
				{
					Gravity = GravityFlags.Top,
				});

				s_barScrimParent = decor;
				s_barScrim.BringToFront();
			}

			int pixels = 0;
			bool hasWindowInsets = false;

			// A split or freeform window can legitimately have no status-bar inset even though the device resource
			// still reports the full-screen bar height. Prefer the current window, and use the resource only before
			// the first insets dispatch.
			if (OperatingSystem.IsAndroidVersionAtLeast(30) && decor.RootWindowInsets is { } insets)
			{
				int bars = global::Android.Views.WindowInsets.Type.StatusBars()
					| global::Android.Views.WindowInsets.Type.CaptionBar();
				pixels = insets.GetInsets(bars).Top;
				hasWindowInsets = true;
			}

			if (!hasWindowInsets && activity.Resources?.GetIdentifier("status_bar_height", "dimen", "android") is { } id && id != 0)
				pixels = activity.Resources!.GetDimensionPixelSize(id);

			if (s_barScrim.LayoutParameters is { } parameters && parameters.Height != pixels)
			{
				parameters.Height = pixels;
				s_barScrim.LayoutParameters = parameters;
			}

			s_barScrim.Alpha = alpha;
			s_barScrim.BringToFront();
		}


		/// <summary>
		/// Puts the bar of the app back the way it is without a popup: the theme colour, the theme icons and no
		/// band of its own (the last popup of a stack leaves it behind otherwise).
		/// </summary>
		private static void RestoreAppStatusBar(global::Android.App.Activity? hostActivity = null)
		{
			try
			{
				// The window that is in front owns the bar that is on screen: it is a page window when a page was
				// opened in its own window, and the window of the shell otherwise.
				ApplyBarDim(0f, hostActivity);

				// The window of the shell keeps its own band as well; the call above already repainted it when the
				// activity in front is that window, this one covers the case where it is not.
				if (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault() is MainWindow window)
					window.ApplyStatusBarColor();
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"Restoring the app status bar failed: {ex.Message}");
			}
		}

		public void DismissNow()
		{
			global::Android.App.Activity? hostActivity = Activity;
			bool removed = s_open.Remove(this);

			if (s_open.Count > 0)
				PaintSharedStatusBar(hostActivity);
			else
				RestoreAppStatusBar(hostActivity);


			try
			{
				DismissAllowingStateLoss();
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"Dismissing the popup failed: {ex.Message}");
			}
		}

		/// <summary>Paints the status bar of the window with the tone of the dimmed page behind the popup.</summary>
		public void ApplyStatusBar(float fraction)
		{
			PaintActivityStatusBar(fraction);

			if (Dialog?.Window is not { } window)
				return;

			try
			{
				var surface = SurfaceColor(window.Context);
				float factor = 1f - DimOpacity * Math.Clamp(fraction, 0f, 1f);

				window.SetStatusBarColor(AColor.Argb(
					255,
					(int)Math.Round(surface.R * factor),
					(int)Math.Round(surface.G * factor),
					(int)Math.Round(surface.B * factor)));
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"Painting the popup status bar failed: {ex.Message}");
			}
		}

		/// <summary>
		/// Paints the status bar of the window of the activity: the window of the popup does not own the bar,
		/// so its tone has to be set where the bar actually is.
		/// </summary>
		private void PaintActivityStatusBar(float fraction)
		{
			var activity = Activity;
			if (activity?.Window is not { } window)
				return;

			try
			{
				// Icons and clock turn white while the bar is dimmed, and go back with RestoreStatusBar.
				if (fraction > 0.02f)
					AndroidX.Core.View.WindowCompat.GetInsetsController(window, window.DecorView)!
						.AppearanceLightStatusBars = false;

				var surface = SurfaceColor(activity);
				float factor = 1f - DimOpacity * Math.Clamp(fraction, 0f, 1f);

				window.SetStatusBarColor(AColor.Argb(
					255,
					(int)Math.Round(surface.R * factor),
					(int)Math.Round(surface.G * factor),
					(int)Math.Round(surface.B * factor)));
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"Painting the app status bar failed: {ex.Message}");
			}
		}

		/// <summary>
		/// Moves the tone of the status bar with the same curve and duration as the scrim, so the two never
		/// differ in opacity while they fade.
		/// </summary>
		private void AnimateStatusBar(float from, float to, long duration)
		{
			var animator = global::Android.Animation.ValueAnimator.OfFloat(from, to);
			animator!.SetDuration(duration);
			animator.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
			animator.Update += (_, e) => ApplyStatusBar((float)e.Animation!.AnimatedValue!);
			animator.Start();
		}

		private static AColor SurfaceColor(Context? context)
		{
			if (context is null)
				return AColor.White;

			return AppColors.Surface(AppColors.IsDarkMode).ToPlatform();
		}

		private static float AnimationScale()
		{
			if (OperatingSystem.IsAndroidVersionAtLeast(26) && !global::Android.Animation.ValueAnimator.AreAnimatorsEnabled())
				return 0f;

			var context = global::Android.App.Application.Context;
			return global::Android.Provider.Settings.Global.GetFloat(
				context.ContentResolver,
				global::Android.Provider.Settings.Global.AnimatorDurationScale,
				1f);
		}

		private static FrameLayout.LayoutParams MatchParent() =>
			new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);

		private sealed class BackKeyListener : Java.Lang.Object, global::Android.Content.IDialogInterfaceOnKeyListener
		{
			private readonly NativePopupDialog _popup;

			public BackKeyListener(NativePopupDialog popup) => _popup = popup;

			public bool OnKey(global::Android.Content.IDialogInterface? dialog, Keycode keyCode, KeyEvent? e)
			{
				if (keyCode != Keycode.Back || e?.Action != KeyEventActions.Down)
					return false;

				_popup.RequestClose();
				return true;
			}
		}
	}
}
