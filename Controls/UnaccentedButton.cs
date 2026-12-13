using Microsoft.Maui.Handlers;

namespace WkcCommunicator.Controls;

public partial class UnaccentedButton : Button
{
	public UnaccentedButton()
	{
		// The events of the control, not the touch of the platform: MAUI listens to the touch of its own view to
		// raise Pressed and Released, and a listener set here would replace that one (the platform keeps a single
		// OnTouchListener), which is why the control never reported a press.
		Pressed += OnPressed;
		Released += OnReleased;
	}

	protected override void OnHandlerChanged()
	{
		base.OnHandlerChanged();
		if (this.Handler is not ButtonHandler handler)
			return;

#if ANDROID
		Android.Views.View platformView = handler.PlatformView;

		if (platformView.Background is Android.Graphics.Drawables.RippleDrawable ripple)
			ripple.SetColor(Android.Content.Res.ColorStateList.ValueOf(new Android.Graphics.Color(StateLayerColor())));

		// The state layer is the foreground: the layer the platform does not replace when it draws the background
		// of the button again, and the one that stays visible while a long press keeps the highlight.
		AttachStateLayer(platformView);
#endif
	}

#if ANDROID
	private Android.Graphics.Drawables.GradientDrawable? _stateLayer;
	private Android.Animation.ValueAnimator? _stateLayerAnimation;

	private void OnPressed(object? sender, EventArgs e)
	{
		ShowStateLayer();
	}

	private void OnReleased(object? sender, EventArgs e)
	{
		HideStateLayer();
	}

	private void ShowStateLayer()
	{
		if (Handler?.PlatformView is Android.Views.View platformView)
			FollowShape(platformView);

		AnimateStateLayer(1f, 1000);
	}

	private void HideStateLayer() => AnimateStateLayer(0f, 400);

	private void AttachStateLayer(Android.Views.View platformView)
	{
		var stateLayer = new Android.Graphics.Drawables.GradientDrawable();
		stateLayer.SetShape(Android.Graphics.Drawables.ShapeType.Rectangle);
		stateLayer.SetColor(StateLayerColor());
		stateLayer.Alpha = 0;

		_stateLayer = stateLayer;
		platformView.Foreground = stateLayer;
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
		{
			if (_stateLayer is null)
				return;

			_stateLayer.Alpha = (int)(255 * (float)(args.Animation.AnimatedValue ?? 0f));

			// Changing the alpha of a drawable does not repaint the view, so the layer would only appear on the
			// next layout pass: the frame of the animation asks for the redraw itself.
			if (Handler?.PlatformView is Android.Views.View platformView)
				platformView.Invalidate();
		};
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
