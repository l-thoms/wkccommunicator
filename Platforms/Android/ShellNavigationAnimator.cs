using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using Microsoft.Maui.ApplicationModel;
using AColor = Android.Graphics.Color;
using View = Android.Views.View;

namespace WkcCommunicator
{
	/// <summary>
	/// The transition of a push and a pop, played on the platform views.
	///
	/// The page of the shell that is covered is taken away from the fragment container as soon as the push
	/// runs, so it cannot be shown or dimmed any more, and the container only accepts views that belong to
	/// a fragment. The covered page is therefore captured into a picture, and that picture (with a scrim on
	/// top of it) becomes the background of the container for the length of the motion: the new page slides
	/// in from the right over it, which leaves the previous page visible beside the page that comes in.
	///
	/// The motions are view animations rather than changed positions, because a page is laid out again while
	/// the transition runs and would reset an animated position.
	/// </summary>
	internal static class ShellNavigationAnimator
	{
		private const int DurationMilliseconds = 260;

		/// <summary>How strongly the page underneath is dimmed while the pushed page is in front of it.</summary>
		private const float ScrimAlpha = 0.35f;

		// The picture of the covered page, kept for the pop that brings it back.
		private static Bitmap? _previousPicture;

		/// <summary>
		/// Slides <paramref name="page"/> in from the right edge over a picture of
		/// <paramref name="previous"/>, which is dimmed by a scrim that fades in.
		/// </summary>
		public static void PushIn(Page? previous, Page page)
		{
			if (page.Handler?.PlatformView is not View front || !front.IsAttachedToWindow)
			{
				void Retry(object? sender, EventArgs e)
				{
					page.Loaded -= Retry;
					page.HandlerChanged -= Retry;
					PushIn(previous, page);
				}

				page.Loaded += Retry;
				page.HandlerChanged += Retry;
				page.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(16), () =>
				{
					page.Loaded -= Retry;
					page.HandlerChanged -= Retry;
					PushIn(previous, page);
				});
				return;
			}

			int distance = WindowWidth(front);
			if (distance <= 0)
				return;

			_previousPicture?.Recycle();
			_previousPicture = previous?.Handler?.PlatformView is View covered ? Capture(covered) : null;

			ShowBehindLayer(front, _previousPicture, ScrimAlpha);

			var move = new TranslateAnimation(distance, 0f, 0f, 0f) { Duration = DurationMilliseconds };
			var set = new AnimationSet(false) { Interpolator = new CubicEaseOutInterpolator() };
			set.AddAnimation(move);
			front.StartAnimation(set);
		}

		/// <summary>
		/// Slides <paramref name="page"/> out to the right and waits for it, over the picture of the page
		/// that comes back; the scrim over that picture fades away again.
		/// </summary>
		public static async Task PopOutAsync(Page page, Action pop)
		{
			if (page.Handler?.PlatformView is not View front)
				return;

			int distance = WindowWidth(front);
			if (distance <= 0)
				return;

			ShowBehindLayer(front, _previousPicture, ScrimAlpha);

			var move = new TranslateAnimation(0f, distance, 0f, 0f)
			{
				Duration = DurationMilliseconds,
				// The page stays outside the window until it is popped, so it cannot flash back for a frame.
				FillAfter = true,
			};

			var set = new AnimationSet(false) { Interpolator = new CubicEaseOutInterpolator() };
			set.AddAnimation(move);

			var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			set.AnimationEnd += (_, _) => finished.TrySetResult();
			front.StartAnimation(set);

			await Task.WhenAny(finished.Task, Task.Delay(DurationMilliseconds + 120));
			// The page is popped as soon as it is out of the window, so it never shows again for a frame.
			pop();

			HideBehindLayer(front);
			_previousPicture?.Recycle();
			_previousPicture = null;
		}

		/// <summary>Drops the animation of a page, so the next visit of it starts clean.</summary>
		public static void Clear(Page page)
		{
			if (page.Handler?.PlatformView is View view)
				view.ClearAnimation();
		}

		/// <summary>
		/// Makes the page fill the window. The shell lays a page of a wide window inside the column that is
		/// left by the flyout and keeps that column even after the flyout is closed, and the content area
		/// keeps the gap of the bar after the bar is hidden, so both are given the whole window here.
		/// </summary>
		public static void FillScreen(Page page)
		{
			// Only the values are changed: the parents expect their own parameter types.
			if (Platform.CurrentActivity?.FindViewById(Resource.Id.shellitem_coordinator) is View coordinator
				&& coordinator.LayoutParameters is { } coordinatorLayout)
			{
				coordinatorLayout.Width = ViewGroup.LayoutParams.MatchParent;
				coordinatorLayout.Height = ViewGroup.LayoutParams.MatchParent;
				coordinator.RequestLayout();
			}

			if (page.Handler?.PlatformView is not View view || view.Parent is not ViewGroup)
				return;

			try
			{
				if (view.LayoutParameters is { } parameters
					&& (parameters.Width != ViewGroup.LayoutParams.MatchParent
						|| parameters.Height != ViewGroup.LayoutParams.MatchParent))
				{
					parameters.Width = ViewGroup.LayoutParams.MatchParent;
					parameters.Height = ViewGroup.LayoutParams.MatchParent;
					view.RequestLayout();
				}
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"The page could not be stretched: {ex.Message}");
			}
		}

		private static Bitmap? Capture(View view)
		{
			if (view.Width <= 0 || view.Height <= 0)
				return null;

			try
			{
				var bitmap = Bitmap.CreateBitmap(view.Width, view.Height, Bitmap.Config.Argb8888!);
				using var canvas = new Canvas(bitmap);
				view.Draw(canvas);
				return bitmap;
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"The page could not be captured: {ex.Message}");
				return null;
			}
		}

		/// <summary>
		/// Puts the picture of the covered page under the page that comes in, with a scrim over the picture.
		/// The picture becomes the background of the container of the page, which is drawn under the page.
		/// </summary>
		private static Drawable? ShowBehindLayer(View front, Bitmap? picture, float scrimAlpha)
		{
			if (front.Parent is not ViewGroup container || picture is null)
				return null;

			try
			{
				var context = container.Context;
				if (context is null)
					return null;

				var drawing = new BitmapDrawable(context.Resources, picture);
				var scrim = new ColorDrawable(AColor.Argb((int)(scrimAlpha * 255), 0, 0, 0));
				var layers = new LayerDrawable(new Drawable[] { drawing, scrim });
				container.Background = layers;
				return scrim;
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"The transition layer could not be shown: {ex.Message}");
				return null;
			}
		}

		private static void HideBehindLayer(View front)
		{
			try
			{
				if (front.Parent is ViewGroup container)
					container.Background = null;
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"The transition layer could not be hidden: {ex.Message}");
			}
		}

		private static int WindowWidth(View view)
		{
			if (view.Width > 0)
				return view.Width;

			return view.Context?.Resources?.DisplayMetrics?.WidthPixels ?? 0;
		}
	}
	/// <summary>Ease out with a cubic curve: the motion starts fast and settles gently.</summary>
	internal sealed class CubicEaseOutInterpolator : Java.Lang.Object, IInterpolator
	{
		public float GetInterpolation(float input)
		{
			float remaining = 1f - input;
			return 1f - remaining * remaining * remaining;
		}
	}
}
