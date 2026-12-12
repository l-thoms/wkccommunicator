using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform;

namespace WkcCommunicator.Controls
{
	/// <summary>
	/// An image whose glyph is tinted at run time instead of while building.
	///
	/// The icons are packed as white glyphs (see IconsHelper), so the tint decides the colour: a colour that was
	/// never known while building still draws, and a change of the colour scheme can be played frame by frame by
	/// moving the tint, which is what the fade of a theme change needs.
	/// </summary>
	public sealed class TintedImage : Image
	{
		/// <summary>The colour painted over the glyph; transparent leaves it as it is.</summary>
		public static readonly BindableProperty TintColorProperty = BindableProperty.Create(
			nameof(TintColor), typeof(Color), typeof(TintedImage), Colors.Transparent,
			propertyChanged: (bindable, _, _) => ((TintedImage)bindable).ApplyTint());

		public Color TintColor
		{
			get => (Color)GetValue(TintColorProperty);
			set => SetValue(TintColorProperty, value);
		}

		protected override void OnHandlerChanged()
		{
			base.OnHandlerChanged();
			ApplyTint();
		}

		private void ApplyTint()
		{
#if ANDROID
			if (Handler?.PlatformView is not Android.Widget.ImageView view)
				return;

			// SrcIn keeps the shape of the glyph (its alpha) and replaces what it is painted with.
			view.SetColorFilter(TintColor.ToPlatform(), Android.Graphics.PorterDuff.Mode.SrcIn);
#endif
		}
	}
}
