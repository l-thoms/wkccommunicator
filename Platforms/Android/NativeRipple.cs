using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using WkcCommunicator.Utils.Ui;
using WkcCommunicator.Controls;
using Microsoft.Maui.Platform;
using System.Runtime.CompilerServices;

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
	private static readonly object Gate = new();
	private static readonly List<WeakReference<Android.Views.View>> Views = new();
	private static readonly ConditionalWeakTable<Android.Views.View, RippleColorState> PaintStates = new();
	private static bool _colorsSubscribed;

	private sealed class RippleColorState
	{
		public RippleDrawable? Ripple;
		public int Color = -1;
	}

	/// <summary>Gives the view a ripple that is clipped to a rounded rectangle.</summary>
	/// <param name="view">The platform view of the pill.</param>
	/// <param name="cornerRadius">Corner radius of the pill, in device independent units.</param>
	public static void Attach(Android.Views.View view, double cornerRadius)
	{
		var mask = new GradientDrawable();
		mask.SetShape(ShapeType.Rectangle);
		mask.SetColor(Android.Graphics.Color.White);
		mask.SetCornerRadius(Pixels(view, cornerRadius));

		// The colour is written from the scheme, not resolved once from the theme: the rail and the tab
		// bar stay in the main window while the theme is changed in the preference window, and they have
		// to follow that change without a new activity.
		view.Foreground = new RippleDrawable(NeutralColors(), null, mask);
		Register(view);
		WriteColor(view, AppColors.IsDarkMode);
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

	private static ColorStateList NeutralColors() =>
		ColorStateList.ValueOf(new Android.Graphics.Color(ThemedHandlers.NeutralStateLayerColor(AppColors.IsDarkMode)));

	private static void Register(Android.Views.View view)
	{
		lock (Gate)
		{
			bool found = false;

			for (int i = Views.Count - 1; i >= 0; i--)
			{
				if (!Views[i].TryGetTarget(out var target))
				{
					Views.RemoveAt(i);
					continue;
				}

				if (ReferenceEquals(target, view))
					found = true;
			}

			if (!found)
				Views.Add(new WeakReference<Android.Views.View>(view));

			if (!_colorsSubscribed)
			{
				_colorsSubscribed = true;
				AppColors.Changed += OnColorsChanged;
			}
		}
	}

	private static void OnColorsChanged(object? sender, EventArgs e)
	{
		List<Android.Views.View> views = new();

		lock (Gate)
		{
			for (int i = Views.Count - 1; i >= 0; i--)
			{
				if (!Views[i].TryGetTarget(out var target))
				{
					Views.RemoveAt(i);
					continue;
				}

				if (target.IsAttachedToWindow)
					views.Add(target);
			}
		}

		foreach (Android.Views.View view in views)
		{
			if (!ThemedHandlers.IsInActiveActivity(view))
				continue;

			WriteColor(view, AppColors.IsDarkMode);
		}
	}

	private static void WriteColor(Android.Views.View view, bool dark)
	{
		if (view.Foreground is not RippleDrawable ripple)
			return;

		RippleColorState state = PaintStates.GetValue(view, static _ => new RippleColorState());
		int color = ThemedHandlers.NeutralStateLayerColor(dark);

		if (ReferenceEquals(state.Ripple, ripple) && state.Color == color)
			return;

		ripple.SetColor(ColorStateList.ValueOf(new Android.Graphics.Color(color)));
		ripple.InvalidateSelf();
		state.Ripple = ripple;
		state.Color = color;
	}

	private static float Pixels(Android.Views.View view, double value)
	{
		float density = view.Context?.Resources?.DisplayMetrics?.Density ?? 1f;
		return (float)(value * density);
	}
}
