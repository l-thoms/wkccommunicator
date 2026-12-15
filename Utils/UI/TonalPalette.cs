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

		/// <summary>
		/// The levels of the ramp this application publishes as resources, from 0 (white) to 1000 (black) in steps
		/// of ten, so a value a designer picks between two of the round steps (150, 70, 820) is available by name
		/// as well.
		/// </summary>
		public static readonly int[] RampLevels = CreateRampLevels();

		private static int[] CreateRampLevels()
		{
			int[] levels = new int[101];

			for (int index = 0; index < levels.Length; index++)
				levels[index] = index * 10;

			return levels;
		}

		// The steps the ramp is defined on, with the tone each one names: white, the ten design steps, black.
		private static readonly double[] AnchorLevels = [0, 100, 200, 300, 400, 500, 600, 700, 800, 900, 950, 1000];
		private static readonly double[] AnchorTones = [100, 95, 90, 80, 70, 60, 50, 40, 30, 20, 10, 0];

		/// <summary>
		/// The tone of a ramp level. The ramp names the steps the way a design system does (100 is the lightest
		/// step of the set, 950 the darkest) and the tone is the L* behind it, so 700 is the primary of the light
		/// theme and 200 the one of the dark theme, exactly like the roles the scheme uses. A level between two
		/// steps is interpolated, so <c>Neutral150</c> sits halfway between <c>Neutral100</c> and <c>Neutral200</c>.
		/// </summary>
		public static double ToneOfLevel(double level) => Interpolate(AnchorLevels, AnchorTones, level);

		// The grey ramp keeps the tones of the palette of the template (Gray600 is the dark step of light text,
		// Gray900 the background of the dark theme), so the hue follows the theme colour without changing the depth
		// the views were designed with.
		private static readonly double[] GrayAnchorLevels = [0, 100, 200, 300, 400, 500, 600, 900, 1000];
		private static readonly double[] GrayAnchorTones = [100, 95, 90, 80, 60, 50, 30, 10, 0];

		/// <summary>The tone of a grey level, the steps of the template included.</summary>
		public static double GrayToneOfLevel(double level) => Interpolate(GrayAnchorLevels, GrayAnchorTones, level);

		private static double Interpolate(double[] levels, double[] tones, double level)
		{
			double clamped = Math.Clamp(level, levels[0], levels[^1]);

			for (int index = 1; index < levels.Length; index++)
			{
				if (clamped > levels[index])
					continue;

				double span = levels[index] - levels[index - 1];
				double part = span <= 0 ? 0 : (clamped - levels[index - 1]) / span;

				return tones[index - 1] + (tones[index] - tones[index - 1]) * part;
			}

			return tones[^1];
		}

		/// <summary>The colour of the ramp at <paramref name="level"/>, for example <c>Error800</c> or <c>Neutral150</c>.</summary>
		public Color Ramp(double level) => Tone(ToneOfLevel(level));

		/// <summary>The grey of the neutral palette at a grey level, for example <c>Gray70</c>.</summary>
		public Color GrayRamp(double level) => Tone(GrayToneOfLevel(level));

	}
}
