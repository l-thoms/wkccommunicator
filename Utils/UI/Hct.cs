using Microsoft.Maui.Graphics;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// HCT: the colour space of the Material colour system. Hue and chroma come from CAM16, the tone is the CIE L*
	/// of the colour, so a palette entry is addressed by exactly the three numbers Material names: a primary of the
	/// light theme is HCT(hue of the seed, 36, 40), a surface is HCT(hue, 6, 98).
	///
	/// A colour is found from those three numbers by keeping the tone exact - it fixes the luminance - and solving
	/// for the CAM16 lightness that gives that luminance at the requested hue and chroma. When the request does not
	/// fit the sRGB gamut the chroma is lowered and the hue and the tone are kept, which is what Material does.
	/// </summary>
	public static class Hct
	{
		/// <summary>The hue (degrees), chroma and tone (L*) of a colour.</summary>
		public static (double Hue, double Chroma, double Tone) FromColor(Color color)
		{
			var (x, y, z) = ColorSpaces.XyzFromColor(color);
			var (hue, chroma) = Cam16.FromXyz(x, y, z);
			return (hue, chroma, ColorSpaces.LstarFromY(y / 100));
		}

		/// <summary>The colour of HCT, clamped into the sRGB gamut by lowering the chroma.</summary>
		public static Color ToColor(double hue, double chroma, double tone)
		{
			double targetY = ColorSpaces.YFromLstar(tone) * 100;

			if (chroma < 0.01)
				return Neutral(targetY);

			if (TrySolve(hue, chroma, targetY, out Color color))
				return color;

			// The chroma does not fit at this hue and tone: find the largest one that does, keeping both.
			double low = 0;
			double high = chroma;

			for (int step = 0; step < 24; step++)
			{
				double middle = (low + high) / 2;

				if (TrySolve(hue, middle, targetY, out _))
					low = middle;
				else
					high = middle;
			}

			return TrySolve(hue, low, targetY, out Color fitted) ? fitted : Neutral(targetY);
		}

		/// <summary>The largest chroma of a hue and tone that the sRGB gamut holds.</summary>
		public static double MaxChroma(double hue, double tone)
		{
			double targetY = ColorSpaces.YFromLstar(tone) * 100;
			double low = 0;
			double high = 180;

			for (int step = 0; step < 24; step++)
			{
				double middle = (low + high) / 2;

				if (TrySolve(hue, middle, targetY, out _))
					low = middle;
				else
					high = middle;
			}

			return low;
		}

		/// <summary>Solves the CAM16 lightness that gives <paramref name="targetY"/>, and reports whether it fits.</summary>
		private static bool TrySolve(double hue, double chroma, double targetY, out Color color)
		{
			color = Colors.Black;

			if (targetY <= 0)
				return true;

			double low = 0;
			double high = 100;
			(double X, double Y, double Z) xyz = default;

			for (int step = 0; step < 32; step++)
			{
				double middle = (low + high) / 2;
				xyz = Cam16.ToXyz(hue, middle, chroma);

				if (xyz.Y > targetY)
					high = middle;
				else
					low = middle;
			}

			if (!ColorSpaces.IsInGamut(xyz.X, xyz.Y, xyz.Z))
				return false;

			color = ColorSpaces.ColorFromXyz(xyz.X, xyz.Y, xyz.Z);
			return true;
		}

		/// <summary>A neutral of the given luminance (the D65 white point scaled to it).</summary>
		private static Color Neutral(double y) =>
			ColorSpaces.ColorFromXyz(95.047 * y, 100 * y, 108.883 * y);
	}
}
