using Microsoft.Maui.Handlers;
using System.Runtime.CompilerServices;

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

		// The press feedback is the single, Compose-drawn Material ripple attached by ComposeRipple. Hide the
		// platform ripple itself (not just its colour, which Android clamps to at least 50% alpha).
		ComposeRipple.SilencePlatformRipple(platformView);

		ComposeRipple.Attach(platformView, this, CornerRadius);

		// Let the theme handler update the Compose ripple's colour on every frame of a scheme change.
		ThemedHandlers.MarkUnaccentedButton(platformView);
		ThemedHandlers.Track(platformView);
#endif
	}

	protected override void OnPropertyChanged([CallerMemberName] string? propertyName = null)
	{
		base.OnPropertyChanged(propertyName);

#if ANDROID
		if ((propertyName == nameof(CornerRadius)
				|| propertyName == nameof(IsVisible)
				|| propertyName == nameof(Opacity))
			&& Handler?.PlatformView is Android.Views.View platformView)
		{
			ComposeRipple.Refresh(platformView, CornerRadius);
		}
#endif
	}
}
