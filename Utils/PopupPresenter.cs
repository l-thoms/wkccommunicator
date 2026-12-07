using System.Diagnostics;
using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Views;

namespace WkcCommunicator.Utils
{
	/// <summary>
	/// Shows and closes the popups of the app, with the transition the toolkit window does not have.
	///
	/// Only one popup can be on screen at a time. The popup window of the toolkit appears and disappears in
	/// one frame, so the transition is driven frame by frame on the MAUI properties of the popup content
	/// (a platform animator would be reset by the MAUI mapper, and the MAUI animation helpers do not advance
	/// reliably for a view inside the popup window). It starts with the first draw pass of the window,
	/// because an animation that starts at the Opened event is over before the dialog is on screen.
	/// </summary>
	public static class PopupPresenter
	{
		private static readonly TimeSpan GateTimeout = TimeSpan.FromMilliseconds(600);

		// Safety net: a popup that never reports its dismissal would keep the lease forever. When this
		// limit passes the lease is released anyway, so the app stays usable instead of losing every popup.
		private static readonly TimeSpan LifetimeLimit = TimeSpan.FromMinutes(10);

		private const long OpenMilliseconds = 250;
		private const long CloseMilliseconds = 150;
		private const float StartScale = 0.92f;
		private const float EndScale = 1f;

		// The shape of the popup and its shadow. The shadow is the one of the MAUI border (offset down a
		// little, with a real blur radius); the container keeps enough room around the surface for it.
		private const float CornerRadius = 24f;
		private const float ShadowInset = 12f;

		// The dimmed area behind the popup: the colour the transition fades in. The overlay of the toolkit
		// is disabled, because it is painted at full strength before the transition can start (that was a
		// frame of maximum dim behind the popup).
		private static readonly Color DimColor = Color.FromRgba(0f, 0f, 0f, 0.32f);

		/// <summary>
		/// Only one popup can be on screen. Showing the next one while the previous is still being dismissed
		/// tears the popup window down in the middle of its animation; a tap that lands in that short window
		/// (for example right after choosing "delete device" in the device menu) used to crash the app.
		/// Requests wait for the running popup to finish, and are dropped when it takes too long, so a stray
		/// tap is ignored instead of breaking the window.
		///
		/// The owner is a lease id rather than a semaphore: Android can destroy and recreate the activity
		/// while a popup is open, and the popup of the destroyed window never reports its dismissal. A
		/// semaphore would stay taken forever (no popup could be opened again), while a lease can be dropped
		/// by <see cref="ResetLease"/>, and a late release of the old popup is ignored because its id no
		/// longer matches.
		/// </summary>
		private static int s_owner;

		private static int s_sequence;

		// The popup that is on screen: the container of its surface (what the transition animates), the page
		// around it (whose background is the dimmed area behind the popup), the layout that receives the taps
		// outside the popup, and the page that closes it.
		private static View? s_container;
		private static Page? s_hostPage;
		private static Page? s_dimPage;
		private static Layout? s_dimLayout;
		private static Color s_dimColor = Colors.Black;

		/// <summary>
		/// Drops the popup lease because the window that owned it is gone (activity recreation).
		/// </summary>
		public static void ResetLease()
		{
			ReleaseState();

			if (Interlocked.Exchange(ref s_owner, 0) != 0)
				Debug.WriteLine("The UI was recreated while a popup was open; the popup lease is released");
		}

		/// <summary>Shows <paramref name="content"/> as a popup.</summary>
		/// <returns><c>false</c> when another popup owns the screen, so the caller does nothing.</returns>
		public static async Task<bool> ShowAsync(Page parent, View content)
		{
			int lease = await TakeLeaseAsync(GateTimeout);
			if (lease == 0)
			{
				Debug.WriteLine("A popup is already showing; the request is ignored");
				return false;
			}

			try
			{
				Popup popup = new Popup() { Padding = new Thickness(0) };

				// The window itself must stay unpainted: the surface and its shadow are drawn by the content,
				// so the whole popup is what the animation fades and scales.
				popup.BackgroundColor = Colors.Transparent;

				var popupOptions = new PopupOptions();

				popupOptions.PageOverlayColor = Colors.Transparent;

				// The shadow of the window is drawn by the platform and does not follow the transition (it
				// showed up as a dark box a frame before the content), so the surface carries its own.
				if (popupOptions.Shadow != null)
					popupOptions.Shadow.Opacity = 0f;

				// A tap outside runs the closing transition instead of dismissing the window in one frame.
				popupOptions.CanBeDismissedByTappingOutsideOfPopup = false;

				var shape = new Microsoft.Maui.Controls.Shapes.RoundRectangle();
				shape.CornerRadius = CornerRadius;
				shape.StrokeThickness = 0;
				popupOptions.Shape = shape;

				View container = CreateContent(content);

				// The content starts transparent and slightly smaller, so the first drawn frame of the window
				// is already the first frame of the transition.
				container.Opacity = 0;
				container.Scale = StartScale;

				s_container = container;
				s_hostPage = parent;

				popup.Opened += (_, _) => AnimateIn(container);
				popup.Closed += (_, _) =>
				{
					if (ReferenceEquals(s_container, container))
						ReleaseState();
				};

				popup.Content = container;
				Task show = parent.ShowPopupAsync(popup, popupOptions);

				// Safety net: a popup whose transition never runs must not stay invisible.
				_ = EnsureVisibleAsync(container);
				await show;
				return true;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Showing the popup failed: {ex.Message}");
				return false;
			}
			finally
			{
				Release(lease);
			}
		}

		/// <summary>
		/// Closes the popup that is on screen with its transition, for the back key. Returns <c>false</c>
		/// when no popup is open, so the window keeps its own behaviour then.
		/// </summary>
		/// <summary>Whether a popup is on screen (it may still be opening).</summary>
		public static bool IsOpen => s_container is not null;

		/// <summary>Closes the popup that is on screen, if there is one, and waits for it.</summary>
		public static Task CloseCurrentAsync() =>
			s_hostPage is { } page ? CloseAsync(page) : Task.CompletedTask;

		public static bool CloseFromGesture()
		{
			if (s_container is null || s_hostPage is null)
				return false;

			_ = CloseAsync(s_hostPage);
			return true;
		}

		/// <summary>Closes the popup of <paramref name="page"/>, if there is one; safe to call more than once.</summary>
		public static async Task CloseAsync(Page? page)
		{
			if (page == null)
				return;

			// The content collapses before the window is dismissed, so the popup does not vanish in one
			// frame. Taking it out of the field first keeps a second request (the button of the popup, the
			// back key, a tap outside) from animating a popup that is already on its way out.
			View? container = s_container;
			Page? dimPage = s_dimPage;
			s_container = null;

			if (container is not null)
				await AnimateAsync(container, dimPage, opening: false);

			try
			{
				await page.ClosePopupAsync();
			}
			catch (Exception ex)
			{
				// Closing a popup that is already gone must not crash the caller.
				Debug.WriteLine($"Closing the popup failed: {ex.Message}");
			}
		}

		/// <summary>
		/// The content of a popup: the rounded surface with its shadow, inside a container that the
		/// transition fades and scales. The padding gives the shadow its blur radius.
		/// </summary>
		private static View CreateContent(View content)
		{
			var surface = new Border
			{
				StrokeThickness = 0,
				StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = CornerRadius },
				AnchorX = 0.5,
				AnchorY = 0.5,
				Content = content,

				// The shadow of the window of the app before this: a little below the surface.
				Shadow = new Shadow
				{
					Brush = Brush.Black,
					Opacity = 0.25f,
					Offset = new Point(0, 4),
					Radius = 8,
				},
			};

			surface.SetAppThemeColor(
				VisualElement.BackgroundColorProperty,
				Color.FromArgb("#F7ECE5"),
				Color.FromArgb("#241F1B"));

			var container = new Grid
			{
				Children = { surface },
				Padding = new Thickness(ShadowInset),
				HorizontalOptions = LayoutOptions.Center,
				VerticalOptions = LayoutOptions.Center,
				AnchorX = 0.5,
				AnchorY = 0.5,
			};

			// A tap on the popup itself must not reach the tap of the dimmed area behind it.
			container.GestureRecognizers.Add(new TapGestureRecognizer());

			return container;
		}

		/// <summary>Animates the popup in, once its window is on screen.</summary>
		private static void AnimateIn(View container)
		{
			_ = AttachAsync();

			async Task AttachAsync()
			{
				for (int attempt = 0; attempt < 150 && container.Handler?.PlatformView is null; attempt++)
					await Task.Delay(16);

				// The page around the popup carries the dimmed area behind it; it fades with the surface.
				AttachDimPage(container);

#if ANDROID
				if (container.Handler?.PlatformView is Android.Views.View native)
				{
					Android.Views.ViewTreeObserver? observer = native.ViewTreeObserver;
					if (observer is { IsAlive: true })
					{
						observer.AddOnPreDrawListener(new PreDrawListener(native, () => _ = AnimateAsync(container, s_dimPage, opening: true)));
						return;
					}
				}
#endif
				await AnimateAsync(container, s_dimPage, opening: true);
			}
		}

		/// <summary>Forces the final state of a popup whose opening transition never ran.</summary>
		private static async Task EnsureVisibleAsync(View container)
		{
			await Task.Delay(2500);

			if (!ReferenceEquals(s_container, container) || container.Opacity >= 1)
				return;

			container.Opacity = 1;
			container.Scale = 1;
			SetDim(s_dimPage, 1f);
		}

		/// <summary>
		/// Finds the page the toolkit puts around the popup: its background is the dimmed area behind the
		/// popup, and a tap on the layout behind the popup closes it with the transition.
		/// </summary>
		private static void AttachDimPage(View container)
		{
			try
			{
				Page? dimPage = null;
				Layout? layout = null;

				for (Microsoft.Maui.Controls.Element? node = container.Parent; node is not null; node = node.Parent)
				{
					if (node is Page page)
					{
						dimPage = page;
						break;
					}

					if (layout is null && node is Layout candidate && candidate.GetType().Name.Contains("PopupPageLayout"))
						layout = candidate;
				}

				if (dimPage is null)
					return;

				// The dim starts invisible and fades in with the surface; its final colour is the one the
				// toolkit asked for.
				s_dimPage = dimPage;
				s_dimColor = DimColor;
				dimPage.BackgroundColor = s_dimColor.WithAlpha(0f);

				if (layout is null || ReferenceEquals(layout, s_dimLayout))
					return;

				s_dimLayout = layout;

				// The toolkit puts a tap handler of its own on a view above the dim; it is replaced here so
				// a tap outside closes the popup with the transition instead of doing nothing.
				if (TakeOverOutsideTap(layout))
					return;

				// A tap that lands on the dimmed area (and not on the popup, whose own recognizer takes it
				// first) closes the popup like its buttons do.
				var outsideTap = new TapGestureRecognizer();
				outsideTap.Tapped += (_, _) =>
				{
					if (s_hostPage is { } page)
						_ = CloseAsync(page);
				};
				layout.GestureRecognizers.Add(outsideTap);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Attaching the popup page failed: {ex.Message}");
			}
		}

		/// <summary>Fades the dimmed area behind the popup, from 0 to the alpha the toolkit asked for.</summary>
		/// <summary>
		/// Replaces the tap handler the toolkit puts on the view above the dimmed area (which only handles
		/// its own dismissal). Returns <c>false</c> when there is none, so the caller can add its own.
		/// </summary>
		private static bool TakeOverOutsideTap(Layout layout)
		{
			foreach (IView child in layout.Children)
			{
				if (child is not View view)
					continue;

				if (view.GestureRecognizers.Any(gesture => gesture is TapGestureRecognizer))
				{
					view.GestureRecognizers.Clear();

					var tap = new TapGestureRecognizer();
					tap.Tapped += (_, _) =>
					{
						if (s_hostPage is { } page)
							_ = CloseAsync(page);
					};
					view.GestureRecognizers.Add(tap);
					return true;
				}

				if (view is Layout nested && TakeOverOutsideTap(nested))
					return true;
			}

			return false;
		}

		private static void SetDim(Page? dimPage, float fraction)
		{
			if (dimPage is null)
				return;

			try
			{
				dimPage.BackgroundColor = s_dimColor.WithAlpha(s_dimColor.Alpha * Math.Clamp(fraction, 0f, 1f));
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Setting the popup dim failed: {ex.Message}");
			}
		}

		/// <summary>
		/// The factor the user configured for system animations ("Animator duration scale" in the developer
		/// options): 0 disables the transition, 1 is the normal speed, larger values slow it down.
		/// </summary>
		private static float AnimationScale()
		{
#if ANDROID
			if (OperatingSystem.IsAndroidVersionAtLeast(26) && !Android.Animation.ValueAnimator.AreAnimatorsEnabled())
				return 0f;

			Android.Content.Context context = Android.App.Application.Context;
			return Android.Provider.Settings.Global.GetFloat(
				context.ContentResolver,
				Android.Provider.Settings.Global.AnimatorDurationScale,
				1f);
#else
			return 1f;
#endif
		}

		/// <summary>
		/// Drives a popup transition frame by frame on the UI thread: the surface fades and scales while the
		/// dimmed area behind it fades in (or out) as well.
		/// </summary>
		private static async Task AnimateAsync(View container, Page? dimPage, bool opening)
		{
			float systemScale = AnimationScale();

			if (systemScale <= 0f)
			{
				// Animations are disabled on the device: the popup simply is (or is gone).
				container.Opacity = opening ? 1f : 0f;
				container.Scale = opening ? 1f : EndScale;
				SetDim(dimPage, opening ? 1f : 0f);
				return;
			}

			long duration = (long)Math.Round((opening ? OpenMilliseconds : CloseMilliseconds) * systemScale);
			int steps = (int)Math.Max(2, duration / 16);

			float fromOpacity = opening ? 0f : (float)container.Opacity;
			float toOpacity = opening ? 1f : 0f;
			float fromScale = opening ? StartScale : (float)container.Scale;
			float toScale = opening ? 1f : EndScale;
			float fromDim = opening ? 0f : 1f;
			float toDim = opening ? 1f : 0f;

			for (int step = 1; step <= steps; step++)
			{
				float progress = (float)step / steps;

				// Cubic ease out when opening, cubic ease in when closing.
				float eased = opening
					? 1f - (1f - progress) * (1f - progress) * (1f - progress)
					: progress * progress * progress;

				container.Opacity = fromOpacity + (toOpacity - fromOpacity) * eased;
				container.Scale = fromScale + (toScale - fromScale) * eased;
				SetDim(dimPage, fromDim + (toDim - fromDim) * eased);

				await Task.Delay(16);
			}

			container.Opacity = toOpacity;
			container.Scale = toScale;
			SetDim(dimPage, toDim);
		}

		private static void ReleaseState()
		{
			s_container = null;
			s_hostPage = null;
			s_dimPage = null;
			s_dimLayout = null;
		}

		private static async Task<int> TakeLeaseAsync(TimeSpan timeout)
		{
			DateTime deadline = DateTime.UtcNow + timeout;
			while (true)
			{
				int lease = Interlocked.Increment(ref s_sequence);
				if (Interlocked.CompareExchange(ref s_owner, lease, 0) == 0)
					return lease;

				if (DateTime.UtcNow >= deadline)
					return 0;

				await Task.Delay(20);
			}
		}

		private static void Release(int lease)
		{
			if (lease == 0)
				return;

			Interlocked.CompareExchange(ref s_owner, 0, lease);
		}

#if ANDROID
		/// <summary>
		/// Invokes a callback with the first draw pass of the popup window and removes itself afterwards.
		/// </summary>
		private sealed class PreDrawListener : Java.Lang.Object, Android.Views.ViewTreeObserver.IOnPreDrawListener
		{
			private readonly Android.Views.View _view;
			private readonly Action _callback;
			private bool _done;

			public PreDrawListener(Android.Views.View view, Action callback)
			{
				_view = view;
				_callback = callback;
			}

			public bool OnPreDraw()
			{
				if (!_done)
				{
					_done = true;
					_view.ViewTreeObserver?.RemoveOnPreDrawListener(this);
					_callback();
				}

				return true;
			}
		}
#endif
	}
}
