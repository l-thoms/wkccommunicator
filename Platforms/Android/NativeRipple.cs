using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using AndroidX.Core.Content;
using WkcCommunicator.Utils.Ui;
using Microsoft.Maui.Platform;

namespace WkcCommunicator;

/// <summary>
/// The platform ripple of a rail item.
///
/// The rail is drawn by MAUI inside the shell flyout, so the item does not get a ripple for free. The pill
/// of an item is given a <see cref="RippleDrawable"/> as its foreground, clipped to the rounded shape of
/// the pill, and a tap runs it. The drawing itself stays with the platform, which is what gives the soft,
/// gradient edge of Android 12 and later instead of the hard edge of a scaled copy.
/// </summary>
internal static class NativeRipple
{
	// How long the pressed state is held, which is the part of the ripple that grows.
	private const int PressMilliseconds = 80;

	/// <summary>Gives the view a ripple that is clipped to a rounded rectangle.</summary>
	/// <param name="view">The platform view of the pill.</param>
	/// <param name="cornerRadius">Corner radius of the pill, in device independent units.</param>
	public static void Attach(Android.Views.View view, double cornerRadius)
	{
		var mask = new GradientDrawable();
		mask.SetShape(ShapeType.Rectangle);
		mask.SetColor(Android.Graphics.Color.White);
		mask.SetCornerRadius(Pixels(view, cornerRadius));

		view.Foreground = new RippleDrawable(Colors(view.Context), null, mask);
	}

	/// <summary>Runs the ripple at a point of the view.</summary>
	/// <param name="view">The platform view of the pill.</param>
	/// <param name="x">Horizontal position of the touch inside the view, in device independent units.</param>
	/// <param name="y">Vertical position of the touch inside the view, in device independent units.</param>
	public static void Play(Android.Views.View view, double x, double y)
	{
		view.Foreground?.SetHotspot(Pixels(view, x), Pixels(view, y));
		view.Pressed = true;
		view.PostDelayed(new Java.Lang.Runnable(() => view.Pressed = false), PressMilliseconds);
	}

	/// <summary>The colour the native tab bar ripples with: the theme's control highlight.</summary>
	private static ColorStateList Colors(Android.Content.Context? context)
	{
		if (context?.Theme is { } theme)
		{
			var value = new Android.Util.TypedValue();
			if (theme.ResolveAttribute(Android.Resource.Attribute.ColorControlHighlight, value, true)
				&& value.Type >= Android.Util.DataType.FirstColorInt
				&& value.Type <= Android.Util.DataType.LastColorInt)
			{
				return ColorStateList.ValueOf(new Android.Graphics.Color(value.Data));
			}
		}

		// The Material 3 default: the on-surface role at twelve percent.
		int fallback = Android.Graphics.Color.Argb(0x1F, 0x00, 0x00, 0x00);
		try
		{
			bool night = (context!.Resources?.Configuration?.UiMode & global::Android.Content.Res.UiMode.NightMask)
				== global::Android.Content.Res.UiMode.NightYes;
			var onSurface = AppColors.OnSurface(night).ToPlatform();
			fallback = Android.Graphics.Color.Argb(0x1F, onSurface.R, onSurface.G, onSurface.B);
		}
		catch
		{
			// The theme colour is unavailable; the neutral fallback stays.
		}

		return ColorStateList.ValueOf(new Android.Graphics.Color(fallback));
	}

	private static float Pixels(Android.Views.View view, double value)
	{
		float density = view.Context?.Resources?.DisplayMetrics?.Density ?? 1f;
		return (float)(value * density);
	}
}
