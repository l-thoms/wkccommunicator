using Android.Graphics;
using Android.Views;
using Android.Widget;
using Google.Android.Material.BottomNavigation;
using Microsoft.Maui.ApplicationModel;

namespace WkcCommunicator;

/// <summary>
/// Slides the navigation chrome (the bottom tab bar and the rail of a wide window) in and out, so switching
/// between the two navigation forms, or between the destinations and a pushed page, animates.
///
/// The real views are never moved: the shell hides them before the animation starts, so it can give the
/// space back at once. What slides is a picture of the view, drawn over the window for the duration of the
/// animation. Moving the real view instead would leave the area it uncovered unpainted for a few frames,
/// which showed up as a black strip, and it would make the shell resize the page during the animation.
/// </summary>
internal static class ShellTabBarAnimator
{
	private const int DurationMilliseconds = 220;

	// The pictures that currently slide; a new animation removes them first, so two cannot pile up.
	private static ImageView? _pendingBar;
	private static ImageView? _pendingRail;

	/// <summary>Hides the bottom tab bar with a slide down.</summary>
	/// <param name="hide">Applies the visibility the shell owns.</param>
	public static void AnimateOut(Action hide)
	{
		RemovePending(ref _pendingBar);

		if (FindBar() is not { } bar || !bar.IsShown)
		{
			hide();
			return;
		}

		bar.Alpha = 1f;
		ImageView? snapshot = Snapshot(bar);
		_pendingBar = snapshot;
		hide();

		if (snapshot is null || snapshot.Animate() is not { } animator)
		{
			Remove(snapshot);
			return;
		}

		animator
			.TranslationY(bar.Height > 0 ? bar.Height : FallbackDistance())
			.SetDuration(DurationMilliseconds)
			.WithEndAction(new Java.Lang.Runnable(() => Remove(snapshot)))
			.Start();
	}

	/// <summary>Shows the bottom tab bar again with a slide up.</summary>
	/// <param name="show">Makes the tab bar visible (the shell owns that property).</param>
	public static void AnimateIn(Action show)
	{
		RemovePending(ref _pendingBar);

		if (FindBar() is not { } bar)
		{
			show();
			return;
		}

		bar.Alpha = 1f;
		ImageView? snapshot = Snapshot(bar);
		_pendingBar = snapshot;
		show();

		// The bar is in place but keeps still: the picture of it animates.
		bar.Alpha = 0f;

		if (snapshot is null)
		{
			bar.Alpha = 1f;
			return;
		}

		snapshot.TranslationY = bar.Height > 0 ? bar.Height : FallbackDistance();

		if (snapshot.Animate() is not { } animator)
		{
			Remove(snapshot);
			bar.Alpha = 1f;
			return;
		}

		animator
			.TranslationY(0f)
			.SetDuration(DurationMilliseconds)
			.WithEndAction(new Java.Lang.Runnable(() =>
			{
				Remove(snapshot);
				bar.Alpha = 1f;
			}))
			.Start();
	}

	/// <summary>Hides the rail of a wide window with a slide to the left.</summary>
	/// <param name="rail">The platform view of the rail.</param>
	/// <param name="hide">Closes the flyout the rail lives in.</param>
	public static void AnimateRailOut(Android.Views.View rail, Action hide)
	{
		RemovePending(ref _pendingRail);

		int distance = rail.Width > 0 ? rail.Width : FallbackRailWidth();
		ImageView? snapshot = Snapshot(rail);
		_pendingRail = snapshot;
		hide();

		if (snapshot is null || snapshot.Animate() is not { } animator)
		{
			Remove(snapshot);
			return;
		}

		animator
			.TranslationX(-distance)
			.SetDuration(DurationMilliseconds)
			.WithEndAction(new Java.Lang.Runnable(() => Remove(snapshot)))
			.Start();
	}

	/// <summary>Draws a view into a picture that is placed exactly where the view is.</summary>
	private static ImageView? Snapshot(Android.Views.View source)
	{
		if (source.Parent is not ViewGroup { Context: { } context })
			return null;

		if (source.Width <= 0 || source.Height <= 0)
			return null;

		var bitmap = Bitmap.CreateBitmap(source.Width, source.Height, Bitmap.Config.Argb8888!);
		if (bitmap is null)
			return null;

		// The views paint themselves over the surface container colour of the theme.
		bitmap.EraseColor(SurfaceContainerColor(context));

		using (var canvas = new Canvas(bitmap))
			source.Draw(canvas);

		var image = new ImageView(context);
		image.SetImageBitmap(bitmap);
		image.SetScaleType(ImageView.ScaleType.FitXy);

		int[] sourceLocation = new int[2];
		source.GetLocationOnScreen(sourceLocation);

		if (Platform.CurrentActivity?.Window?.DecorView is ViewGroup decor)
		{
			int[] decorLocation = new int[2];
			decor.GetLocationOnScreen(decorLocation);

			var parameters = new FrameLayout.LayoutParams(source.Width, source.Height)
			{
				LeftMargin = sourceLocation[0] - decorLocation[0],
				TopMargin = sourceLocation[1] - decorLocation[1],
			};

			decor.AddView(image, parameters);
			image.TranslationZ = 100f;
			return image;
		}

		return null;
	}

	/// <summary>Removes the picture of an animation that was replaced by a newer one.</summary>
	private static void RemovePending(ref ImageView? pending)
	{
		if (pending is null)
			return;

		ImageView previous = pending;
		pending = null;
		Remove(previous);
	}

	private static void Remove(ImageView? image)
	{
		if (ReferenceEquals(_pendingBar, image))
			_pendingBar = null;

		if (ReferenceEquals(_pendingRail, image))
			_pendingRail = null;

		if (image is null || image.Parent is not ViewGroup parent)
			return;

		image.Alpha = 1f;
		parent.RemoveView(image);
	}

	private static BottomNavigationView? FindBar()
	{
		if (Platform.CurrentActivity?.Window?.DecorView is not ViewGroup root)
			return null;

		return Find(root);

		static BottomNavigationView? Find(ViewGroup group)
		{
			for (int index = 0; index < group.ChildCount; index++)
			{
				if (group.GetChildAt(index) is not { } child)
					continue;

				if (child is BottomNavigationView bar)
					return bar;

				if (child is ViewGroup nested && Find(nested) is { } found)
					return found;
			}

			return null;
		}
	}

	private static int SurfaceContainerColor(Android.Content.Context context)
	{
		try
		{
			return AndroidX.Core.Content.ContextCompat.GetColor(context, Resource.Color.colorSurfaceContainer);
		}
		catch
		{
			return Android.Graphics.Color.Gray;
		}
	}

	/// <summary>Height of a bar that has not been measured yet: the Material tab bar is about 80dp.</summary>
	private static int FallbackDistance() => DipToPixels(80);

	/// <summary>Width of the rail: it is exactly the width the wide navigation form uses.</summary>
	private static int FallbackRailWidth() => DipToPixels(Controls.NavigationRail.RailWidth);

	private static int DipToPixels(double dip)
	{
		float density = Platform.CurrentActivity?.Resources?.DisplayMetrics?.Density ?? 1f;
		return (int)Math.Round(dip * density);
	}
}
