using Android.Content;
using AColor = Android.Graphics.Color;

namespace WkcCommunicator
{
	/// <summary>
	/// The band of the status bar, drawn by the platform on top of the window: the rail keeps its own colour
	/// down the left edge, the rest takes the surface colour. It is a plain container without an identifier,
	/// so it cannot clash with the identifiers the platform assigns to the views of the page.
	///
	/// The colour is applied through the background of two plain views on purpose: Paint.SetColor binds to the
	/// long overload of the platform method on this bindings version, which then reads the value as a colour
	/// space identifier and throws. SetBackgroundColor takes the plain integer, which is what we want here.
	/// </summary>
	internal sealed class StatusBarBandView : Android.Widget.FrameLayout
	{
		private readonly Android.Views.View _rail;
		private readonly Android.Views.View _rest;

		private int _railWidth;

		public StatusBarBandView(Context context)
			: base(context)
		{
			Clickable = false;
			Focusable = false;

			// The rail is added last so it stays above the surface colour of the rest of the band.
			_rest = new Android.Views.View(context);
			AddView(_rest, new LayoutParams(LayoutParams.MatchParent, LayoutParams.MatchParent));

			_rail = new Android.Views.View(context);
			AddView(_rail, new LayoutParams(0, LayoutParams.MatchParent));
		}

		/// <summary>The colours of the band; <paramref name="dim"/> darkens them the way a dialog does.</summary>
		public void SetBand(int railWidth, int rail, int rest, float dim)
		{
			_railWidth = System.Math.Max(0, railWidth);
			float factor = System.Math.Clamp(dim, 0f, 1f);

			_rail.SetBackgroundColor(new AColor(Dim(rail, factor)));
			_rest.SetBackgroundColor(new AColor(Dim(rest, factor)));

			ApplyWidths();
		}

		private static int Dim(int color, float factor)
		{
			int r = (int)System.Math.Round(((color >> 16) & 0xFF) * factor);
			int g = (int)System.Math.Round(((color >> 8) & 0xFF) * factor);
			int b = (int)System.Math.Round((color & 0xFF) * factor);

			return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
		}

		private void ApplyWidths()
		{
			if (_rail.LayoutParameters is { } parameters && parameters.Width != _railWidth)
			{
				parameters.Width = _railWidth;
				_rail.LayoutParameters = parameters;
			}
		}

		protected override void OnSizeChanged(int width, int height, int oldWidth, int oldHeight)
		{
			base.OnSizeChanged(width, height, oldWidth, oldHeight);

			ApplyWidths();
		}
	}
}
