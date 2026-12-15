using Microsoft.Maui.Graphics;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// A complete Material 3 role set for one theme (light or dark), built from the tonal palettes of the scheme:
	/// the accents carry the hue of the seed, the neutrals tint the surfaces, the variants the outlines, and the
	/// error palette is the fixed red of the specification.
	///
	/// The tones below are the ones the palette of this application was generated with, so a scheme built here
	/// keeps the same depth relationships: the light theme puts the surface at tone 98 and its container at 94,
	/// the dark theme at 6 and 12, and both put a primary at 40 and 80.
	/// </summary>
	public sealed class MaterialScheme
	{
		private MaterialScheme(bool dark, TonalPalette primary, TonalPalette secondary, TonalPalette tertiary,
			TonalPalette neutral, TonalPalette neutralVariant, TonalPalette error)
		{
			Dark = dark;

			Primary = primary;
			Secondary = secondary;
			Tertiary = tertiary;
			Neutral = neutral;
			NeutralVariant = neutralVariant;
			Error = error;

			if (!dark)
			{
				PrimaryRole = primary.Tone(40);
				OnPrimary = primary.Tone(100);
				PrimaryContainer = primary.Tone(90);
				OnPrimaryContainer = primary.Tone(10);

				SecondaryRole = secondary.Tone(40);
				OnSecondary = secondary.Tone(100);
				SecondaryContainer = secondary.Tone(90);
				OnSecondaryContainer = secondary.Tone(10);

				TertiaryRole = tertiary.Tone(40);
				OnTertiary = tertiary.Tone(100);
				TertiaryContainer = tertiary.Tone(90);
				OnTertiaryContainer = tertiary.Tone(10);

				ErrorRole = error.Tone(40);
				OnError = error.Tone(100);
				ErrorContainer = error.Tone(90);
				OnErrorContainer = error.Tone(10);

				Surface = neutral.Tone(98);
				SurfaceDim = neutral.Tone(87);
				SurfaceBright = neutral.Tone(98);
				SurfaceContainerLowest = neutral.Tone(100);
				SurfaceContainerLow = neutral.Tone(96);
				SurfaceContainer = neutral.Tone(94);
				SurfaceContainerHigh = neutral.Tone(92);
				SurfaceContainerHighest = neutral.Tone(90);

				SurfaceVariant = neutralVariant.Tone(90);
				OnSurface = neutral.Tone(10);
				OnSurfaceVariant = neutralVariant.Tone(30);
				Outline = neutralVariant.Tone(50);
				OutlineVariant = neutralVariant.Tone(80);

				InverseSurface = neutral.Tone(20);
				InverseOnSurface = neutral.Tone(95);
				InversePrimary = primary.Tone(80);

				SurfaceTint = primary.Tone(40);
			}
			else
			{
				PrimaryRole = primary.Tone(80);
				OnPrimary = primary.Tone(20);
				PrimaryContainer = primary.Tone(30);
				OnPrimaryContainer = primary.Tone(90);

				SecondaryRole = secondary.Tone(80);
				OnSecondary = secondary.Tone(20);
				SecondaryContainer = secondary.Tone(30);
				OnSecondaryContainer = secondary.Tone(90);

				TertiaryRole = tertiary.Tone(80);
				OnTertiary = tertiary.Tone(20);
				TertiaryContainer = tertiary.Tone(30);
				OnTertiaryContainer = tertiary.Tone(90);

				ErrorRole = error.Tone(80);
				OnError = error.Tone(20);
				ErrorContainer = error.Tone(30);
				OnErrorContainer = error.Tone(90);

				Surface = neutral.Tone(6);
				SurfaceDim = neutral.Tone(6);
				SurfaceBright = neutral.Tone(24);
				SurfaceContainerLowest = neutral.Tone(4);
				SurfaceContainerLow = neutral.Tone(10);
				SurfaceContainer = neutral.Tone(12);
				SurfaceContainerHigh = neutral.Tone(17);
				SurfaceContainerHighest = neutral.Tone(22);

				SurfaceVariant = neutralVariant.Tone(30);
				OnSurface = neutral.Tone(90);
				OnSurfaceVariant = neutralVariant.Tone(80);
				Outline = neutralVariant.Tone(60);
				OutlineVariant = neutralVariant.Tone(30);

				InverseSurface = neutral.Tone(90);
				InverseOnSurface = neutral.Tone(20);
				InversePrimary = primary.Tone(40);

				SurfaceTint = primary.Tone(80);
			}

			Scrim = neutral.Tone(0);
			Shadow = neutral.Tone(0);
		}

		public bool Dark { get; }

		/// <summary>The tonal palettes the scheme was built from, for the shades no role names.</summary>
		public TonalPalette Primary { get; }
		public TonalPalette Secondary { get; }
		public TonalPalette Tertiary { get; }
		public TonalPalette Neutral { get; }
		public TonalPalette NeutralVariant { get; }
		public TonalPalette Error { get; }

		/// <summary>The accent palette of the scheme, the one the rail and the tab bar are drawn with.</summary>
		public TonalPalette Accent => Secondary;

		public Color PrimaryRole { get; }
		public Color OnPrimary { get; }
		public Color PrimaryContainer { get; }
		public Color OnPrimaryContainer { get; }

		public Color SecondaryRole { get; }
		public Color OnSecondary { get; }
		public Color SecondaryContainer { get; }
		public Color OnSecondaryContainer { get; }

		public Color TertiaryRole { get; }
		public Color OnTertiary { get; }
		public Color TertiaryContainer { get; }
		public Color OnTertiaryContainer { get; }

		public Color ErrorRole { get; }
		public Color OnError { get; }
		public Color ErrorContainer { get; }
		public Color OnErrorContainer { get; }

		public Color Surface { get; }
		public Color SurfaceDim { get; }
		public Color SurfaceBright { get; }
		public Color SurfaceContainerLowest { get; }
		public Color SurfaceContainerLow { get; }
		public Color SurfaceContainer { get; }
		public Color SurfaceContainerHigh { get; }
		public Color SurfaceContainerHighest { get; }

		public Color SurfaceVariant { get; }
		public Color OnSurface { get; }
		public Color OnSurfaceVariant { get; }
		public Color Outline { get; }
		public Color OutlineVariant { get; }

		public Color InverseSurface { get; }
		public Color InverseOnSurface { get; }
		public Color InversePrimary { get; }

		public Color SurfaceTint { get; }
		public Color Scrim { get; }
		public Color Shadow { get; }

		/// <summary>Builds the light or the dark role set of the palettes of a scheme.</summary>
		public static MaterialScheme Create(TonalPalette primary, TonalPalette secondary, TonalPalette tertiary,
			TonalPalette neutral, TonalPalette neutralVariant, bool dark) =>
			new(dark, primary, secondary, tertiary, neutral, neutralVariant, ErrorPalette());

		/// <summary>The error palette of Material 3: the fixed red, at the chroma of the specification.</summary>
		public static TonalPalette ErrorPalette() => new(ErrorHue, ErrorChroma);

		/// <summary>The hue of the error red of Material 3, in degrees.</summary>
		public const double ErrorHue = 25;

		/// <summary>The chroma of the error red of Material 3.</summary>
		public const double ErrorChroma = 84;
	}
}
