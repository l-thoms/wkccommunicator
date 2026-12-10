using Android.Graphics;
using WkcCommunicator.Utils.Ui;
using Microsoft.Maui.Platform;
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
/// The motion is animated by hand instead of with <see cref="ViewPropertyAnimator"/>: an animator honours
/// the developer setting "Animator duration scale", so with that scale at 0 the bar of a narrow window
/// would jump instead of slide, while the flyout of a wide one still slides.
/// </summary>
internal static class ShellTabBarAnimator
{
	private const int DurationMilliseconds = 300;


	// The pictures that currently slide; a new animation removes them first, so two cannot pile up. The
	// generation rejects the deferred work of an animation that was replaced in the meantime.
	private static ImageView? _pendingBar;
	private static ImageView? _pendingRail;
	private static int _generation;



	/// <summary>Starts the appear animation once the bar sits at the bottom of the window.</summary>
	private static void StartWhenPlaced(int generation, BottomNavigationView bar, int attemptsLeft)
	{
		if (generation != _generation || bar.Alpha > 0f)
			return;

		if (attemptsLeft > 0 && !IsAtWindowBottom(bar))
		{
			bar.PostOnAnimation(new Java.Lang.Runnable(() => StartWhenPlaced(generation, bar, attemptsLeft - 1)));
			return;
		}

		ImageView? snapshot = Snapshot(bar, out Action? update);
		_pendingBar = snapshot;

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
		}, 400, update);
	}

	/// <summary>Whether the view is laid out at the bottom of the window.</summary>
	private static bool IsAtWindowBottom(Android.Views.View view)
	{
		if (view.Width <= 0 || view.Height <= 0)
			return false;

		if (Platform.CurrentActivity?.Window?.DecorView is not { } decor)
			return true;

		int[] viewLocation = new int[2];
		view.GetLocationOnScreen(viewLocation);

		int[] decorLocation = new int[2];
		decor.GetLocationOnScreen(decorLocation);

		int bottom = (viewLocation[1] - decorLocation[1]) + view.Height;
		return Math.Abs(bottom - decor.Height) <= 2;
	}



	/// <summary>
	/// Moves a view by <paramref name="deltaX"/>/<paramref name="deltaY"/> over
	/// <paramref name="duration"/> with an ease out curve, using animation frames of the view rather than an
	/// animator, so the developer setting "Animator duration scale" does not change or skip it.
	/// </summary>
	private static void Slide(Android.Views.View view, float deltaX, float deltaY, Action? finished = null, int duration = DurationMilliseconds, Action? update = null)
	{
		float startX = view.TranslationX;
		float startY = view.TranslationY;
		long startTime = Android.OS.SystemClock.UptimeMillis();

		Java.Lang.Runnable? step = null;
		step = new Java.Lang.Runnable(() =>
		{
			update?.Invoke();

			float progress = duration == 0 ? 1f : Math.Min(
				1f,
				(Android.OS.SystemClock.UptimeMillis() - startTime) / (float)duration);
			float eased = EaseOut(progress);

			view.TranslationX = startX + (deltaX * eased);
			view.TranslationY = startY + (deltaY * eased);

			// progress is clamped to one, so the comparison has to be strict: with "<=" the loop would
			// never end, the picture would stay on screen and the bar would keep the look it had when the
			// picture was taken (the highlighted tab then never changes).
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

	private static float EaseOut(float progress) =>
		1 - MathF.Pow(2, -10 * progress);

	/// <summary>Draws a view into a bitmap of its current size.</summary>
	private static Bitmap? Draw(Android.Views.View source, Android.Content.Context context)
	{
		if (source.Width <= 0 || source.Height <= 0)
			return null;

		var bitmap = Bitmap.CreateBitmap(source.Width, source.Height, Bitmap.Config.Argb8888!);
		if (bitmap is null)
			return null;

		// The views paint themselves over the surface container colour of the theme.
		bitmap.EraseColor(SurfaceContainerColor(context));

		using (var canvas = new Canvas(bitmap))
			source.Draw(canvas);

		return bitmap;
	}

	/// <summary>
	/// Draws a view into a picture that is placed where the view is.
	/// </summary>
	/// <param name="source">The view to copy.</param>
	/// <param name="update">
	/// Keeps the picture on the view. The window can change size while an animation runs (free form or
	/// split screen), and the layout of the view is often still the old one when its picture is taken;
	/// with a fixed position the picture would appear in the middle of the new window, or below it. The
	/// picture is drawn again when the size changes, because a stretched or squashed copy of the bar would
	/// be visible for the whole animation.
	/// </param>
	private static ImageView? Snapshot(Android.Views.View source, out Action? update)
	{
		update = null;

		if (source.Parent is not ViewGroup { Context: { } context })
			return null;

		if (Platform.CurrentActivity?.Window?.DecorView is not ViewGroup decor)
			return null;

		Bitmap? bitmap = Draw(source, context);
		if (bitmap is null)
			return null;

		var image = new ImageView(context);
		image.SetImageBitmap(bitmap);
		image.SetScaleType(ImageView.ScaleType.FitXy);

		var parameters = new FrameLayout.LayoutParams(bitmap.Width, bitmap.Height);
		decor.AddView(image, parameters);
		image.TranslationZ = 100f;

		void Sync()
		{
			int[] sourceLocation = new int[2];
			source.GetLocationOnScreen(sourceLocation);

			int[] decorLocation = new int[2];
			decor.GetLocationOnScreen(decorLocation);

			int width = source.Width > 0 ? source.Width : parameters.Width;
			int height = source.Height > 0 ? source.Height : parameters.Height;
			int left = sourceLocation[0] - decorLocation[0];
			int top = sourceLocation[1] - decorLocation[1];

			if (parameters.Width == width
				&& parameters.Height == height
				&& parameters.LeftMargin == left
				&& parameters.TopMargin == top)
				return;

			if (parameters.Width != width || parameters.Height != height)
			{
				Bitmap? redrawn = Draw(source, context);
				if (redrawn is not null)
				{
					image.SetImageBitmap(redrawn);
				}
			}

			parameters.Width = width;
			parameters.Height = height;
			parameters.LeftMargin = left;
			parameters.TopMargin = top;
			image.LayoutParameters = parameters;
		}

		update = Sync;
		Sync();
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

	/// <summary>
	/// Shows the destination at <paramref name="index"/> without the sliding transition of the pager. The
	/// slide of the platform pager runs across every page in between, and the pages that are not built yet
	/// are shown as blank during it; jumping instead shows only the destination.
	/// </summary>
	/// <returns><c>false</c> when the pager of the shell cannot be found, so the caller switches normally.</returns>
	/// <summary>The pager whose page changes are made instant, so the callback is installed only once.</summary>
	private static AndroidX.ViewPager2.Widget.ViewPager2? _jumpPager;

	/// <summary>
	/// Makes the pager of the shell show the destination it was asked for at once instead of sliding to it.
	/// The slide runs across every page in between, and the pages that are not built yet stay blank during
	/// it; the pager is returned to the position it already selected, so the motion stops immediately and a
	/// tap two destinations away is as fast as one next to it.
	/// </summary>
	public static void InstallImmediateJump(Microsoft.Maui.Controls.Shell shell)
	{
		int count = shell.CurrentItem?.Items.Count ?? 0;
		AndroidX.ViewPager2.Widget.ViewPager2? pager = FindSectionPager(count);
		if (pager is null || ReferenceEquals(_jumpPager, pager))
			return;

		_jumpPager = pager;
		pager.RegisterOnPageChangeCallback(new JumpCallback(pager));
	}



	private sealed class JumpCallback : AndroidX.ViewPager2.Widget.ViewPager2.OnPageChangeCallback
	{
		private readonly AndroidX.ViewPager2.Widget.ViewPager2 _pager;

		public JumpCallback(AndroidX.ViewPager2.Widget.ViewPager2 pager) => _pager = pager;

		public override void OnPageSelected(int position) => Stop(position);

		public override void OnPageScrollStateChanged(int state)
		{
			// The scroll that is settling is cut short at the page it is heading to.
			if (state == (int)AndroidX.ViewPager2.Widget.ViewPager2.ScrollStateSettling)
				Stop(_pager.CurrentItem);
		}

		/// <summary>
		/// Stops the pager on <paramref name="position"/> without animation. Moving the pager from inside the
		/// callback re-enters it, so the jump is posted; a jump that is already done does nothing.
		/// </summary>
		private void Stop(int position)
		{
			if (position < 0 || _pager.CurrentItem != position)
				return;

			_pager.Post(() =>
			{
				if (_pager.CurrentItem == position)
					_pager.SetCurrentItem(position, false);
			});
		}
	}

	public static bool JumpToSection(Microsoft.Maui.Controls.Shell shell, int index)
	{
		int count = shell.CurrentItem?.Items.Count ?? 0;
		AndroidX.ViewPager2.Widget.ViewPager2? pager = FindSectionPager(count);
		if (pager?.Adapter is not { } adapter || index < 0 || index >= adapter.ItemCount)
			return false;

		if (pager.CurrentItem != index)
			pager.SetCurrentItem(index, false);

		return true;
	}

	/// <summary>The pager that holds the destinations of the shell: the one with a page per destination.</summary>
	private static AndroidX.ViewPager2.Widget.ViewPager2? FindSectionPager(int pages)
	{
		if (Platform.CurrentActivity?.Window?.DecorView is not ViewGroup root)
			return null;

		return Find(root, pages);

		static AndroidX.ViewPager2.Widget.ViewPager2? Find(ViewGroup group, int pages)
		{
			for (int index = 0; index < group.ChildCount; index++)
			{
				if (group.GetChildAt(index) is not { } child)
					continue;

				if (child is AndroidX.ViewPager2.Widget.ViewPager2 pager
					&& (pages <= 0 || pager.Adapter?.ItemCount == pages))
					return pager;

				if (child is ViewGroup nested && Find(nested, pages) is { } found)
					return found;
			}

			return null;
		}
	}


	public static void SetBarVisible(bool visible)
	{
		int barCount = 0;
		// The bar is hidden itself, and its container keeps being part of the layout: a container that is
		// gone keeps the shell from creating the bar again, which left a narrow window without a bar after
		// a rotation. The container only loses its height, so a wide window has no empty strip under the page.
		foreach (BottomNavigationView bar in FindBars())
		{
			barCount++;
			bar.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;
		}

		var container = Platform.CurrentActivity?.FindViewById(Resource.Id.navigationlayout_bottomtabs);
		if (container is not null)
		{
			container.Visibility = ViewStates.Visible;
			if (container.LayoutParameters is { } parameters)
			{
				parameters.Height = visible ? ViewGroup.LayoutParams.WrapContent : 0;
				container.RequestLayout();
			}
		}

	}

	/// <summary>
	/// Tints the real tab bar with the colours the rail uses: the highlight pill in the secondary-container
	/// role, the selected icon and label darker than the rail's primary, the rest in the on-surface-variant
	/// role. The shell drives the bar as well, but .NET 11 leaves it on the Material baseline (purple).
	/// </summary>
	public static void ApplyTabBarTint(Android.Graphics.Color selected, Android.Graphics.Color unselected)
	{
		int[][] states =
		{
			new[] { Android.Resource.Attribute.StateChecked },
			new[] { Android.Resource.Attribute.StateEnabled },
		};

		var tint = new Android.Content.Res.ColorStateList(states, new[] { selected.ToArgb(), unselected.ToArgb() });
		foreach (BottomNavigationView bar in FindBars())
		{
			bar.ItemIconTintList = tint;
			bar.ItemTextColor = tint;
			ApplyIndicatorStyle(bar);
		}
	}

	/// <summary>
	/// Paints the highlight pill of the bar. The control exposes the style only through Java
	/// (<c>setItemActiveIndicatorStyle</c>), so it is called through reflection; a build without the method
	/// keeps the Material default.
	/// </summary>
	private static void ApplyIndicatorStyle(BottomNavigationView bar)
	{
		try
		{
			using var type = Java.Lang.Class.FromType(typeof(BottomNavigationView));
			var parameters = new Java.Lang.Class?[] { Java.Lang.Integer.Type };
			using var method = type.GetMethod("setItemActiveIndicatorStyle", parameters);
			System.Diagnostics.Debug.WriteLine($"[tab] indicator method={(method is null ? "missing" : "found")}");
			if (method is null)
				return;

			using var style = Java.Lang.Integer.ValueOf(Resource.Style.WkcTabBarIndicator);
			method.Invoke(bar, style);
		}
		catch (Exception ex)
		{
			System.Diagnostics.Debug.WriteLine($"The tab bar indicator could not be styled: {ex.Message}");
		}
	}



	/// <summary>Every bottom tab bar of the window; the shell can hold one that is being replaced.</summary>
	private static List<BottomNavigationView> FindBars()
	{
		var bars = new List<BottomNavigationView>();
		if (Platform.CurrentActivity?.Window?.DecorView is not ViewGroup root)
			return bars;

		Collect(root, bars);
		return bars;

		static void Collect(ViewGroup group, List<BottomNavigationView> bars)
		{
			for (int index = 0; index < group.ChildCount; index++)
			{
				if (group.GetChildAt(index) is not { } child)
					continue;

				if (child is BottomNavigationView bar)
					bars.Add(bar);
				else if (child is ViewGroup nested)
					Collect(nested, bars);
			}
		}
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
	/// <summary>
	/// Gives the toolbar of the shell the title style of the app: bold, one size, the on-surface colour.
	/// The appearance comes from a style so both title bars (the shell and a page window) stay the same.
	/// </summary>
	public static void ApplyTitleAppearance()
	{
		if (Platform.CurrentActivity is not { } activity
			|| activity.FindViewById(Resource.Id.navigationlayout_appbar) is not Android.Views.ViewGroup appBar)
			return;

		foreach (Android.Views.View child in Children(appBar))
		{
			if (child is not Google.Android.Material.AppBar.MaterialToolbar bar)
				continue;
			bar.SetTitleTextColor(ThemePalette.TitleText.ToPlatform());
		}

		static IEnumerable<Android.Views.View> Children(Android.Views.ViewGroup group)
		{
			for (int index = 0; index < group.ChildCount; index++)
			{
				if (group.GetChildAt(index) is { } child)
					yield return child;
			}
		}
	}

	/// <summary>
	/// Makes the flyout of the shell visible and opens it. A rotation closes the drawer and the shell does not
	/// always open it again, which leaves the rail outside the window (it looks like a missing rail).
	/// </summary>
	public static bool RestoreRailView()
	{
		if (Platform.CurrentActivity?.Window?.DecorView is not ViewGroup decor)
			return false;

		ViewGroup? flyout = FindFlyout(decor);
		if (flyout is null)
			return false;

		flyout.Visibility = ViewStates.Visible;

		if (FindDrawer(decor) is { } drawer)
			drawer.OpenDrawer((int)Android.Views.GravityFlags.Left);

		flyout.RequestLayout();
		return true;

		static ViewGroup? FindFlyout(ViewGroup group)
		{
			for (int index = 0; index < group.ChildCount; index++)
			{
				if (group.GetChildAt(index) is not { } child)
					continue;

				if (child.GetType().Name.Contains("ShellFlyoutLayout", StringComparison.Ordinal))
					return child as ViewGroup;

				if (child is ViewGroup nested && FindFlyout(nested) is { } found)
					return found;
			}

			return null;
		}

		static AndroidX.DrawerLayout.Widget.DrawerLayout? FindDrawer(ViewGroup group)
		{
			if (group is AndroidX.DrawerLayout.Widget.DrawerLayout drawer)
				return drawer;

			for (int index = 0; index < group.ChildCount; index++)
			{
				if (group.GetChildAt(index) is ViewGroup nested && FindDrawer(nested) is { } found)
					return found;
			}

			return null;
		}
	}

}
