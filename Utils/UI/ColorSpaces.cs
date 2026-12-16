using CommunityToolkit.Maui.Core.Extensions;
using Microsoft.Maui.Graphics;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// Conversions between the colour spaces the Material colour system is built on: sRGB, linear sRGB, CIE XYZ
	/// (D65) and the CIE L* tone scale.
	///
	/// Everything here is relative: XYZ is normalised so that the white point has Y = 1, and a tone is the L* of
	/// the colour, which is the number Material calls the tone of a palette entry (0 is black, 100 is white, a
	/// primary sits at 40 and 80).
	/// </summary>
	public static class ColorSpaces
	{
		private static Color[] _colorPresets = [
			Color.FromUint(0xFFDD1100), 
			Color.FromUint(0xFF008F40), 
			Color.FromUint(0xFF00878D), 
			Color.FromUint(0xFF465FFF), 
			Color.FromUint(0xFFB700D5),
			Color.FromUint(0xFFAE6100)
		];
		public static IReadOnlyList<Color> ColorPresets => _colorPresets.AsReadOnly();

		/// <summary>sRGB to CIE XYZ (D65), on the 0..100 scale Material uses (white is (95.047, 100, 108.883)).</summary>
		public static (double X, double Y, double Z) XyzFromColor(Color color)
		{
			double red = Linearize(color.Red);
			double green = Linearize(color.Green);
			double blue = Linearize(color.Blue);

			return (
				100 * (0.41233895 * red + 0.35762064 * green + 0.18051042 * blue),
				100 * (0.2126 * red + 0.7152 * green + 0.0722 * blue),
				100 * (0.01932141 * red + 0.11916382 * green + 0.95034478 * blue));
		}

		/// <summary>CIE XYZ (D65, 0..100) to sRGB, clamped into the gamut.</summary>
		public static Color ColorFromXyz(double x, double y, double z)
		{
			double xr = x / 100, yr = y / 100, zr = z / 100;
			double red = 3.2413774792388685 * xr - 1.5376652402851851 * yr - 0.49885366846268053 * zr;
			double green = -0.9691452513005321 * xr + 1.8758853451067872 * yr + 0.04156585616912061 * zr;
			double blue = 0.05562093689691305 * xr - 0.20395524564742123 * yr + 1.0571799111220335 * zr;

			return Color.FromRgb(Encode(red), Encode(green), Encode(blue));
		}

		/// <summary>Whether XYZ maps into the sRGB gamut without clamping.</summary>
		public static bool IsInGamut(double x, double y, double z)
		{
			const double tolerance = 0.0001;

			double xr = x / 100, yr = y / 100, zr = z / 100;
			double red = 3.2413774792388685 * xr - 1.5376652402851851 * yr - 0.49885366846268053 * zr;
			double green = -0.9691452513005321 * xr + 1.8758853451067872 * yr + 0.04156585616912061 * zr;
			double blue = 0.05562093689691305 * xr - 0.20395524564742123 * yr + 1.0571799111220335 * zr;

			return red >= -tolerance && red <= 1 + tolerance
				&& green >= -tolerance && green <= 1 + tolerance
				&& blue >= -tolerance && blue <= 1 + tolerance;
		}

		/// <summary>The L* (tone) of a relative luminance.</summary>
		public static double LstarFromY(double y) => 116 * PivotY(y) - 16;

		/// <summary>The relative luminance of an L* (tone).</summary>
		public static double YFromLstar(double lstar)
		{
			const double epsilon = 216.0 / 24389.0;
			const double kappa = 24389.0 / 27.0;

			double ft = (lstar + 16) / 116.0;
			double ft3 = ft * ft * ft;
			double y = ft3 > epsilon ? ft3 : lstar / kappa;
			return Math.Clamp(y, 0, 1);
		}

		private static double PivotY(double y)
		{
			const double epsilon = 216.0 / 24389.0;
			const double kappa = 24389.0 / 27.0;
			return y > epsilon ? Math.Cbrt(y) : (kappa * y + 16) / 116.0;
		}

		private static double Linearize(double channel) =>
			channel <= 0.040449936 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);

		private static float Encode(double channel)
		{
			double clamped = Math.Clamp(channel, 0, 1);
			return (float)(clamped <= 0.0031308 ? 12.92 * clamped : 1.055 * Math.Pow(clamped, 1 / 2.4) - 0.055);
		}

		public static float GetLuma(this Color color)
		{
			return color.Red * 0.2126f + color.Green * 0.7152f + color.Blue * 0.0722f;
		}

		public static YuvCorrectedHsl GetYuvCorrectedHsl(this Color color)
		{
			return new YuvCorrectedHsl(color.GetHue(), color.GetSaturation(), color.GetLuma());
		}

		public static Color GetColor(this YuvCorrectedHsl yuvCorrected)
		{
			var middleColor = Color.FromHsla(yuvCorrected.Hue, yuvCorrected.Saturation, 0.5f);
			var middleLuma = middleColor.GetLuma();
			float brightness;
			if (yuvCorrected.Brightness < middleLuma)
				brightness = yuvCorrected.Brightness / middleLuma / 2;
			else
				brightness = 0.5f + (yuvCorrected.Brightness - middleLuma) / (1 - middleLuma) / 2;
			return Color.FromHsla(yuvCorrected.Hue, yuvCorrected.Saturation, brightness);
		}
	}

	/// <summary>
	/// Use YUV-Based brightness to better handle the readability.
	/// </summary>
	/// <param name="Hue">
	/// Same as HSL hue, ranges from 0 to 1
	/// </param>
	/// <param name="Saturation">
	/// Same as HSL saturation, ranges from 0 to 1
	/// </param>
	/// <param name="Brightness">
	/// YUV brightness
	/// </param>
	public record struct YuvCorrectedHsl(float Hue, float Saturation, float Brightness);
}
