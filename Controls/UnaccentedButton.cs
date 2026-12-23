using Microsoft.Maui.Handlers;
using System.Runtime.CompilerServices;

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

		// Let the theme handler write the colour again on every scheme change. The colour of the foreground
		// layer and of the ripple below cannot follow the palette by themselves.
		ThemedHandlers.MarkUnaccentedButton(platformView);
		ThemedHandlers.Track(platformView);
#endif
	}

	protected override void OnPropertyChanged([CallerMemberName] string? propertyName = null)
	{
		base.OnPropertyChanged(propertyName);

#if ANDROID
		// The state layer is a foreground drawable of its own: unlike the button background it is not
		// shaped by the button handler, so a CornerRadius change (for example the SegmentedControl press
		// animation) has to update its shape explicitly. FollowShape is otherwise only called on Pressed,
		// which leaves the highlight at the radius the button had when the press began.
		if (propertyName == nameof(CornerRadius)
			&& Handler?.PlatformView is Android.Views.View platformView)
		{
			FollowShape(platformView);
			platformView.Invalidate();
		}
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

	/// <summary>The neutral state layer colour of the theme: the on-surface role at twelve percent.</summary>
	private static int StateLayerColor() =>
		ThemedHandlers.NeutralStateLayerColor(Utils.Ui.AppColors.IsDarkMode);
#endif
}
