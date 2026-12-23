using AndroidX.Core.Graphics;
using AndroidX.Core.View;
using Microsoft.Maui.Platform;
using WkcCommunicator.Utils.Ui;
using WkcCommunicator.Platforms.Android;
using AColor = Android.Graphics.Color;
using MauiContext = Microsoft.Maui.IMauiContext;

namespace WkcCommunicator;

public partial class MainWindow
{
	/// <summary>
	/// Applies the status bar appearance of the current theme.
	///
	/// Light theme: the status bar keeps its own accent background (the theme's primary dark tone,
	/// as before this restyle) and only its content color is forced to the light set, so the clock
	/// and the status icons read white instead of black.
	/// Dark theme: the status bar is tinted with the surface color, so it blends with the app bar
	/// and the page background, again with the light icon set.
	///
	/// The night mode is read from the Activity configuration and the colors from the Android theme
	/// resources, so both follow the resource qualifiers Android has already resolved. The color is
	/// painted from the decor view background as well as through the window API, because Android
	/// re-resolves the window decorations whenever a popup or a dialog is shown (the icon set is
	/// also pinned in the theme, see Platforms/Android/Resources/values*/styles.xml, and re-applied
	/// on every resume through MainActivity.RefreshStatusBar).
	/// </summary>
	internal void ApplyStatusBarColor()
	{
#if ANDROID
		if (Handler?.MauiContext is not MauiContext mauiContext)
			return;

		var activity = mauiContext.Context.GetActivity();
		if (activity?.Window is not { } window)
			return;

		var night = AppColors.IsDarkMode;

		var surface = AppColors.Surface(night).ToPlatform();
		float dim = Math.Clamp(NativePopupDialog.CurrentStatusBarDim, 0f, 1f);
		float factor = 1f - dim;
		var color = AColor.Argb(
			255,
			(int)Math.Round(surface.R * factor),
			(int)Math.Round(surface.G * factor),
			(int)Math.Round(surface.B * factor));

		window.SetStatusBarColor(color);
		window.DecorView?.SetBackgroundColor(surface);

		// Dark icons on a light bar, light icons on a dark one: the theme decides, so a dark status bar in the
		// dark theme does not keep the dark icons. A popup still dimming the bar keeps the light icon set even
		// when a layout/rotation/theme callback repaints the window behind it.
		AndroidX.Core.View.WindowCompat.GetInsetsController(window, window.DecorView)!
			.AppearanceLightStatusBars = dim <= 0.02f && !night;
	}
#endif

	/// <summary>
	/// Applies the status bar of the current theme, multiplied by <paramref name="factor"/>: 1 is the normal
	/// appearance, a smaller value gives the dimmed tone of a popup that is on screen (the dimmed layer of
	/// the popup does not reach the status bar, so it is painted here with the same alpha).
	/// </summary>
	internal void ApplyStatusBarColor(float factor)
	{
#if ANDROID
		if (Handler?.MauiContext is not MauiContext mauiContext)
			return;

		var activity = mauiContext.Context.GetActivity();
		if (activity?.Window is not { } window)
			return;

		var night = AppColors.IsDarkMode;

		var color = AppColors.Surface(night).ToPlatform();

		float clamped = Math.Clamp(factor, 0f, 1f);
		var dimmed = AColor.Argb(255, (int)Math.Round(color.R * clamped), (int)Math.Round(color.G * clamped), (int)Math.Round(color.B * clamped));

		window.SetStatusBarColor(dimmed);
		window.DecorView?.SetBackgroundColor(dimmed);
		AndroidX.Core.View.WindowCompat.GetInsetsController(window, window.DecorView)!
			.AppearanceLightStatusBars = clamped >= 0.98f && !night;
#endif
	}
}
