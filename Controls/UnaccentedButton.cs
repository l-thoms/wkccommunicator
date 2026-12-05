using Microsoft.Maui.Handlers;

namespace WkcCommunicator.Controls;

public partial class UnaccentedButton : Button
{
	protected override void OnHandlerChanged()
	{
		base.OnHandlerChanged();
		if (this.Handler is not ButtonHandler handler)
			return;

#if ANDROID
		Android.Views.View platformView = handler.PlatformView;

		if (platformView.Background is Android.Graphics.Drawables.RippleDrawable ripple)
			ripple.SetColor(Android.Content.Res.ColorStateList.ValueOf(new Android.Graphics.Color(StateLayerColor())));

		// The foreground is the layer of the held press: it is empty while the button is idle and carries
		// the state layer of the theme once the button is touched, so a long press keeps the highlight after
		// the ripple of the platform has faded. It is an own drawable because the ripple of the platform
		// never reports the press (the framework drops it), and the foreground is the one layer the platform
		// does not replace when it draws the background of the button again.
		AttachStateLayer(platformView);

		platformView.Touch -= OnPlatformTouch;
		platformView.Touch += OnPlatformTouch;
#endif
	}

#if ANDROID
	private Android.Graphics.Drawables.GradientDrawable? _stateLayer;
	private Android.Animation.ValueAnimator? _stateLayerAnimation;

	private void AttachStateLayer(Android.Views.View platformView)
	{
		var stateLayer = new Android.Graphics.Drawables.GradientDrawable();
		stateLayer.SetShape(Android.Graphics.Drawables.ShapeType.Rectangle);
		stateLayer.SetColor(StateLayerColor());
		stateLayer.Alpha = 0;

		_stateLayer = stateLayer;
		platformView.Foreground = stateLayer;
	}

	private void OnPlatformTouch(object? sender, Android.Views.View.TouchEventArgs e)
	{
		if (sender is not Android.Views.View platformView || e.Event is not { } motion)
			return;

		switch (motion.ActionMasked)
		{
			case Android.Views.MotionEventActions.Down:
			case Android.Views.MotionEventActions.PointerDown:
				FollowShape(platformView);
				AnimateStateLayer(1f, 1000);
				break;

			case Android.Views.MotionEventActions.Up:
			case Android.Views.MotionEventActions.PointerUp:
			case Android.Views.MotionEventActions.Cancel:
			case Android.Views.MotionEventActions.Outside:
			case Android.Views.MotionEventActions.HoverExit:
				AnimateStateLayer(0f, 400);
				break;
		}

		// The button still handles the touch, so a click and the ripple it starts stay as they are.
		e.Handled = false;
	}

	/// <summary>Gives the state layer the shape of the button border it is drawn on.</summary>
	private void FollowShape(Android.Views.View platformView)
	{
		if (_stateLayer is null)
			return;

		float cornerRadius = 0f;

		if (CornerRadius > 0)
		{
			float density = platformView.Context?.Resources?.DisplayMetrics?.Density ?? 1f;
			cornerRadius = (float)CornerRadius * density;
		}

		// A button that is rounder than its own height is a pill; this keeps the layer inside the button.
		float limit = Math.Min(platformView.Width, platformView.Height) / 2f;
		if (limit > 0 && cornerRadius > limit)
			cornerRadius = limit;

		_stateLayer.SetCornerRadius(cornerRadius);
	}

	private void AnimateStateLayer(float target, int duration)
	{
		if (_stateLayer is null)
			return;

		_stateLayerAnimation?.Cancel();

		Android.Animation.ValueAnimator animator = Android.Animation.ValueAnimator.OfFloat(_stateLayer.Alpha / 255f, target);
		animator.SetDuration(duration);
		animator.Update += (_, args) =>
			_stateLayer.Alpha = (int)(255 * (float)(args.Animation.AnimatedValue ?? 0f));
		animator.Start();

		_stateLayerAnimation = animator;
	}

	/// <summary>The state layer colour of the theme: white on a dark theme, black on a light one.</summary>
	private static int StateLayerColor()
	{
		if (App.Current?.UserAppTheme == AppTheme.Dark)
			return Android.Graphics.Color.Argb(32, 255, 255, 255);

		return Android.Graphics.Color.Argb(32, 0, 0, 0);
	}
#endif
}
