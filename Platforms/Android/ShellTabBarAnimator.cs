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
///
/// The motion follows the curve and the duration the platform uses for the flyout of a wide window
/// (quintic ease out, 250 ms, see <c>ViewDragHelper</c>), and it is animated by hand instead of with
/// <see cref="ViewPropertyAnimator"/>: an animator honours the developer setting "Animator duration
/// scale", so with that scale at 0 the bar of a narrow window would jump instead of slide, while the
/// flyout of a wide one still slides.
/// </summary>
internal static class ShellTabBarAnimator
{
	// The duration and the curve of ViewDragHelper, which animates the flyout of a wide window.
	private const int DurationMilliseconds = 300;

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

		if (snapshot is null)
			return;

		Slide(snapshot, 0f, bar.Height > 0 ? bar.Height : FallbackDistance(), () => Remove(snapshot), 0);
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

		int distance = bar.Height > 0 ? bar.Height : FallbackDistance();
		snapshot.TranslationY = distance;

		Slide(snapshot, 0f, -distance, () =>
		{
			Remove(snapshot);
			bar.Alpha = 1f;
		}, 400);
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

		if (snapshot is null)
			return;

		Slide(snapshot, -distance, 0f, () => Remove(snapshot), 0);
	}

	/// <summary>
	/// Moves a view by <paramref name="deltaX"/>/<paramref name="deltaY"/> over
	/// <see cref="DurationMilliseconds"/> with the quintic ease out of the flyout animation, using animation
	/// frames of the view rather than an animator, so the developer setting "Animator duration scale" does
	/// not change or skip it.
	/// </summary>
	private static void Slide(Android.Views.View view, float deltaX, float deltaY, Action? finished = null, int duration = DurationMilliseconds)
	{
		float startX = view.TranslationX;
		float startY = view.TranslationY;
		long startTime = Android.OS.SystemClock.UptimeMillis();

		Java.Lang.Runnable? step = null;
		step = new Java.Lang.Runnable(() =>
		{
			float progress = duration == 0 ? 1f : Math.Min(
				1f,
				(Android.OS.SystemClock.UptimeMillis() - startTime) / (float)duration);
			float eased = EaseOut(progress);

			view.TranslationX = startX + (deltaX * eased);
			view.TranslationY = startY + (deltaY * eased);

			// progress is clamped to one, so the comparison has to be strict: with "<=" the loop never
			// ends, the picture stays on screen and the bar keeps the look it had when the picture was
			// taken (the highlighted tab then never changes).
			if (progress < 1f && view.Parent is not null)
			{
				view.PostOnAnimation(step!);
				return;
			}

			view.TranslationX = startX + deltaX;
			view.TranslationY = startY + deltaY;
			finished?.Invoke();
		});

		view.PostOnAnimation(step!);
	}


	/// <summary>The curve of <c>ViewDragHelper</c>: a ease out curve.</summary>
	private static float EaseOut(float progress) =>
		1 - MathF.Pow(2, -10 * progress);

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

		if (Platform.CurrentActivity?.Window?.DecorView is not ViewGroup decor)
			return null;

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
		{
			_pendingBar = null;

			// The bar is hidden behind its picture while a picture exists: the picture that goes away has
			// to hand the bar back, otherwise it stays transparent and never repaints.
			if (FindBar() is { } bar)
				bar.Alpha = 1f;
		}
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
