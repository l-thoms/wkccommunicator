using Microsoft.Maui.Graphics;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// A tonal palette: one hue at one chroma of the HCT colour space, sampled by tone. Tone 0 is black, tone 100
	/// is white, and the values in between are the L* of the colour, so a palette entry is the same number another
	/// Material 3 application would use (a primary sits at 40 in the light theme and 80 in the dark one, a surface
	/// at 98 and its container at 94).
	///
	/// The hue and the chroma come from a seed colour, so one colour turns into a complete palette, and the colour
	/// of a tone is solved by <see cref="Hct"/>: tone exact, chroma lowered only where the sRGB gamut cannot hold it.
	/// </summary>
	public sealed class TonalPalette
	{
		public TonalPalette(double hue, double chroma)
		{
			Hue = ((hue % 360) + 360) % 360;
			Chroma = Math.Max(0, chroma);
		}

		/// <summary>The hue in degrees of the CAM16 colour wheel.</summary>
		public double Hue { get; }

		/// <summary>The chroma of the palette (CAM16), around 36 is a strong accent.</summary>
		public double Chroma { get; }

		/// <summary>The hue of <paramref name="seed"/>, kept as it is, with the given chroma.</summary>
		public static TonalPalette FromSeed(Color seed, double chroma) =>
			new(Hct.FromColor(seed).Hue, chroma);

		/// <summary>The colour of this palette at <paramref name="tone"/>.</summary>
		public Color Tone(double tone) => Hct.ToColor(Hue, Chroma, tone);
	}
}
