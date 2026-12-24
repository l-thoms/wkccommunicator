#if ANDROID
using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Views.Accessibility;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using AColor = Android.Graphics.Color;

namespace WkcCommunicator.Controls
{
	/// <summary>The arguments of <see cref="ThemedSwitchView.CheckedChange"/>.</summary>
	public sealed class SwitchCheckedEventArgs(bool isChecked) : EventArgs
	{
		public bool IsChecked { get; } = isChecked;
	}

	/// <summary>
	/// A switch drawn to the specification of Material 3: a track of 52 by 32 dp with a thumb of 24 dp that grows from
	/// 16 dp, and a halo of the primary colour while it is pressed. The widget is drawn here instead of being tinted
	/// because the ripple of the platform widget comes from a theme attribute that cannot change while the app runs.
	/// </summary>
	public sealed class ThemedSwitchView : Android.Views.View
	{
		private const float TrackWidth = 50;
		private const float TrackHeight = 32;
		private const float ThumbCheckedSize = 24;
		private const float ThumbUncheckedSize = 16;
		private const float HaloSize = 40;

		private static readonly int TrackColor = AColor.Rgb(0, 0, 0);
		private static readonly int ThumbColor = AColor.Rgb(0, 0, 0);

		private readonly Android.Graphics.Paint _paint = new(PaintFlags.AntiAlias);
		private readonly float _density;
		private ValueAnimator? _animation;
		private float _progress;
		private bool _pressed;
		private bool _checked;
		private bool _subscribed;

		public ThemedSwitchView(Context context) : base(context)
		{
			_density = context.Resources?.DisplayMetrics?.Density ?? 1;

			Focusable = true;
			Clickable = true;
			SetWillNotDraw(false);
		}

		public event EventHandler<SwitchCheckedEventArgs>? CheckedChange;

		public bool IsChecked
		{
			get => _checked;
			set
			{
				// A property of the view can be written from the thread of a device callback, and the animator and the
				// canvas belong to the thread of the UI: the value is carried over before anything else happens.
				if (Looper.MainLooper?.IsCurrentThread != true)
				{
					Post(() => IsChecked = value);
					return;
				}

				if (_checked == value)
					return;

				_checked = value;

				if (IsAttachedToWindow)
					AnimateTo(value ? 1 : 0);
				else
					_progress = value ? 1 : 0;

				CheckedChange?.Invoke(this, new SwitchCheckedEventArgs(value));
				Invalidate();
			}
		}

		/// <summary>
		/// The size of Material 3, but never below the minimum size of the MAUI view (MinimumHeightRequest
		/// reaches this view through SetMinimumHeight). The extra height above the track is what the halo of
		/// a press needs; the track itself stays 30 dp high and is centred in the view.
		/// </summary>
		protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
		{
			int desiredWidth = Math.Max(
				(int)Math.Round((TrackWidth + 2) * _density),
				MinimumWidth);
			int desiredHeight = Math.Max(
				(int)Math.Round(TrackHeight * _density),
				MinimumHeight);

			SetMeasuredDimension(
				ResolveMeasure(desiredWidth, widthMeasureSpec),
				ResolveMeasure(desiredHeight, heightMeasureSpec));
		}

		private static int ResolveMeasure(int desiredSize, int measureSpec)
		{
			int specSize = MeasureSpec.GetSize(measureSpec);

			return MeasureSpec.GetMode(measureSpec) switch
			{
				MeasureSpecMode.Exactly => specSize,
				MeasureSpecMode.AtMost => Math.Min(desiredSize, specSize),
				_ => desiredSize,
			};
		}

		protected override void OnDraw(Canvas? canvas)
		{
			base.OnDraw(canvas);

			if (canvas is null)
				return;

			bool dark = Utils.Ui.AppColors.IsDarkMode;

			AColor primary = Utils.Ui.AppColors.Primary(dark).ToPlatform();
			AColor onPrimary = Utils.Ui.AppColors.OnPrimary(dark).ToPlatform();
			AColor outline = Utils.Ui.AppColors.Outline(dark).ToPlatform();
			AColor surfaceContainer = Utils.Ui.AppColors.SurfaceContainer(dark).ToPlatform();

			float width = Width;
			float height = Height;
			float trackWidth = Math.Min(width, (TrackWidth + 2) * _density);
			float trackLeft = (width - trackWidth) / 2;
			float trackRight = trackLeft + trackWidth;
			float trackHeight = Math.Min(height, TrackHeight * _density);
			float trackTop = (height - trackHeight) / 2;
			float trackBottom = trackTop + trackHeight;
			float radius = trackHeight / 2;

			// The track: the container colour when off, the primary colour when on, with the outline of the ring.
			_paint.SetStyle(Android.Graphics.Paint.Style.Fill);
			_paint.Color = Blend(surfaceContainer, primary, _progress);
			canvas.DrawRoundRect(new Android.Graphics.RectF(trackLeft, trackTop, trackRight, trackBottom), radius, radius, _paint);

			if (_progress < 1)
			{
				// A stroke is drawn centred on the path, so the rectangle is inset by half of its width: without that
				// the half of the ring that falls outside the bounds is clipped at the right and bottom edges.
				float stroke = 2 * _density;
				float inset = stroke / 2;

				_paint.SetStyle(Android.Graphics.Paint.Style.Stroke);
				_paint.StrokeWidth = stroke;
				_paint.Color = WithAlpha(outline, 1 - _progress);
				canvas.DrawRoundRect(
					new Android.Graphics.RectF(trackLeft + inset, trackTop + inset, trackRight - inset, trackBottom - inset),
					radius - inset,
					radius - inset,
					_paint);
			}

			float thumbSize = (float)Math.Round((ThumbUncheckedSize + (ThumbCheckedSize - ThumbUncheckedSize) * _progress) * _density);
			float thumbRadius = thumbSize / 2;
			float left = trackLeft + radius;
			float right = trackRight - radius;
			float centerX = left + (right - left) * _progress;
			float centerY = height / 2;

			// The halo of a press, which is the water drop the Material 3 switch shows around the thumb.
			if (_pressed)
			{
				_paint.SetStyle(Android.Graphics.Paint.Style.Fill);
				_paint.Color = WithAlpha(primary, 0.12f);
				canvas.DrawCircle(centerX, centerY, HaloSize / 2 * _density, _paint);
			}

			_paint.SetStyle(Android.Graphics.Paint.Style.Fill);
			_paint.Color = Blend(outline, onPrimary, _progress);
			canvas.DrawCircle(centerX, centerY, thumbRadius, _paint);
		}

		public override bool OnTouchEvent(MotionEvent? e)
		{

			if (e is null)
				return false;

			switch (e.ActionMasked)
			{
				case MotionEventActions.Down:
					_pressed = true;
					Invalidate();
					return true;

				case MotionEventActions.Move:
					bool inside = e.GetX() >= 0 && e.GetX() <= Width && e.GetY() >= 0 && e.GetY() <= Height;

					if (inside != _pressed)
					{
						_pressed = inside;
						Invalidate();
					}

					return true;

				case MotionEventActions.Up:
					if (_pressed)
					{
						_pressed = false;
						IsChecked = !IsChecked;
						PerformClick();
						Invalidate();
					}

					return true;

				case MotionEventActions.Cancel:
					_pressed = false;
					Invalidate();
					return true;
			}

			return base.OnTouchEvent(e);
		}

		public override void OnInitializeAccessibilityNodeInfo(AccessibilityNodeInfo? info)
		{
			base.OnInitializeAccessibilityNodeInfo(info);

			if (info is null)
				return;

			info.ClassName = "android.widget.Switch";
			info.Checkable = true;
			info.Checked = _checked;
		}

		protected override void OnAttachedToWindow()
		{
			base.OnAttachedToWindow();

			// The state can be set before the view is attached (a preference read at construction): the thumb
			// belongs at the end position of that state, not at the unchecked one until the first press.
			if (_animation is null)
			{
				float target = _checked ? 1 : 0;

				if (Math.Abs(_progress - target) > 0.001f)
				{
					_progress = target;
					Invalidate();
				}
			}

			// The colours are read from the scheme on every frame, so a change repaints the switch. The subscription
			// belongs to the window: a view of a table is detached and attached again when the table reloads, and a
			// handler of the scheme that outlives the window would paint a view that is no longer alive.
			if (!_subscribed && Utils.Ui.AppColors.IsInstalled)
			{
				Utils.Ui.AppColors.Changed += OnColorsChanged;
				_subscribed = true;
			}
		}

		protected override void OnDetachedFromWindow()
		{
			if (_subscribed)
			{
				Utils.Ui.AppColors.Changed -= OnColorsChanged;
				_subscribed = false;
			}

			_animation?.Cancel();
			_animation?.Dispose();
			_animation = null;
			_pressed = false;
			_progress = _checked ? 1 : 0;

			// The paint is kept: a view can be attached again, and drawing with a disposed paint is a native crash.
			base.OnDetachedFromWindow();
		}

		private void OnColorsChanged(object? sender, EventArgs e)
		{
			if (!ThemedHandlers.IsInActiveActivity(this))
				return;

			Invalidate();
		}

		private void AnimateTo(float target)
		{
			_animation?.Cancel();
			_animation?.Dispose();
			_animation = null;

			ValueAnimator animation = ValueAnimator.OfFloat(_progress, target);
			animation.SetDuration(200);
			animation.Update += (_, args) =>
			{
				_progress = (float)(args.Animation?.AnimatedValue ?? 0);
				Invalidate();
			};
			animation.Start();
			_animation = animation;
		}

		private static AColor WithAlpha(AColor color, float alpha) =>
			AColor.Argb((byte)Math.Round(Math.Clamp(alpha, 0f, 1f) * 255), color.R, color.G, color.B);

		private static AColor Blend(AColor from, AColor to, float amount) => AColor.Argb(
			255,
			(byte)Math.Round(from.R + (to.R - from.R) * amount),
			(byte)Math.Round(from.G + (to.G - from.G) * amount),
			(byte)Math.Round(from.B + (to.B - from.B) * amount));
	}

	/// <summary>The handler of the switch drawn by <see cref="ThemedSwitchView"/>.</summary>
	public sealed class ThemedSwitchHandler : ViewHandler<Microsoft.Maui.Controls.Switch, ThemedSwitchView>
	{
		public static readonly IPropertyMapper<Microsoft.Maui.Controls.Switch, ThemedSwitchHandler> Mapper =
			new PropertyMapper<Microsoft.Maui.Controls.Switch, ThemedSwitchHandler>(ViewMapper)
			{
				[nameof(Microsoft.Maui.Controls.Switch.IsToggled)] = MapIsToggled,
			};

		public ThemedSwitchHandler() : base(Mapper)
		{
		}

		protected override ThemedSwitchView CreatePlatformView() => new(Context!);

		protected override void ConnectHandler(ThemedSwitchView platformView)
		{
			base.ConnectHandler(platformView);
			platformView.CheckedChange += OnCheckedChange;
		}

		protected override void DisconnectHandler(ThemedSwitchView platformView)
		{
			platformView.CheckedChange -= OnCheckedChange;
			base.DisconnectHandler(platformView);
		}

		public static void MapIsToggled(ThemedSwitchHandler handler, Microsoft.Maui.Controls.Switch view)
		{
			if (handler.PlatformView.IsChecked != view.IsToggled)
				handler.PlatformView.IsChecked = view.IsToggled;
		}

		private void OnCheckedChange(object? sender, SwitchCheckedEventArgs e)
		{
			if (VirtualView is { } view && view.IsToggled != e.IsChecked)
				view.IsToggled = e.IsChecked;
		}
	}
}
#endif
