using Microsoft.Maui.Graphics;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// A complete Material 3 role set for one theme (light or dark), built from five tonal palettes: the accents
	/// carry the hue of the seed, the neutrals tint the surfaces, the variants the outlines.
	///
	/// The tones below are the ones the palette of this application was generated with, so a scheme built here
	/// keeps the same depth relationships: the light theme puts the surface at tone 98 and its container at 94,
	/// the dark theme at 6 and 12, and both put a primary at 40 and 80.
	/// </summary>
	public sealed class MaterialScheme
	{
		private MaterialScheme(bool dark, Color primary, Color onPrimary, Color primaryContainer, Color onPrimaryContainer,
			Color secondary, Color onSecondary, Color secondaryContainer, Color onSecondaryContainer,
			Color tertiary, Color onTertiary, Color tertiaryContainer, Color onTertiaryContainer,
			Color surface, Color surfaceContainer, Color surfaceVariant,
			Color onSurface, Color onSurfaceVariant, Color outline, Color outlineVariant,
			TonalPalette neutral)
		{
			Dark = dark;
			Primary = primary;
			OnPrimary = onPrimary;
			PrimaryContainer = primaryContainer;
			OnPrimaryContainer = onPrimaryContainer;
			Secondary = secondary;
			OnSecondary = onSecondary;
			SecondaryContainer = secondaryContainer;
			OnSecondaryContainer = onSecondaryContainer;
			Tertiary = tertiary;
			OnTertiary = onTertiary;
			TertiaryContainer = tertiaryContainer;
			OnTertiaryContainer = onTertiaryContainer;
			Surface = surface;
			SurfaceContainer = surfaceContainer;
			SurfaceVariant = surfaceVariant;
			OnSurface = onSurface;
			OnSurfaceVariant = onSurfaceVariant;
			Outline = outline;
			OutlineVariant = outlineVariant;
			Neutral = neutral;
		}

		public bool Dark { get; }

		public Color Primary { get; }
		public Color OnPrimary { get; }
		public Color PrimaryContainer { get; }
		public Color OnPrimaryContainer { get; }

		public Color Secondary { get; }
		public Color OnSecondary { get; }
		public Color SecondaryContainer { get; }
		public Color OnSecondaryContainer { get; }

		public Color Tertiary { get; }
		public Color OnTertiary { get; }
		public Color TertiaryContainer { get; }
		public Color OnTertiaryContainer { get; }

		public Color Surface { get; }
		public Color SurfaceContainer { get; }
		public Color SurfaceVariant { get; }
		public Color OnSurface { get; }
		public Color OnSurfaceVariant { get; }
		public Color Outline { get; }
		public Color OutlineVariant { get; }

		/// <summary>The neutral palette, for the shades the rest of the palette does not name.</summary>
		public TonalPalette Neutral { get; }

		/// <summary>Builds the light or the dark role set of the five palettes.</summary>
		public static MaterialScheme Create(TonalPalette primary, TonalPalette secondary, TonalPalette tertiary,
			TonalPalette neutral, TonalPalette neutralVariant, bool dark)
		{
			if (!dark)
			{
				return new MaterialScheme(false,
					primary.Tone(40), primary.Tone(100), primary.Tone(90), primary.Tone(10),
					secondary.Tone(40), secondary.Tone(100), secondary.Tone(90), secondary.Tone(10),
					tertiary.Tone(40), tertiary.Tone(100), tertiary.Tone(90), tertiary.Tone(10),
					neutral.Tone(98), neutral.Tone(94), neutralVariant.Tone(90),
					neutral.Tone(10), neutralVariant.Tone(30), neutralVariant.Tone(50), neutralVariant.Tone(80),
					neutral);
			}

			return new MaterialScheme(true,
				primary.Tone(80), primary.Tone(20), primary.Tone(30), primary.Tone(90),
				secondary.Tone(80), secondary.Tone(20), secondary.Tone(30), secondary.Tone(90),
				tertiary.Tone(80), tertiary.Tone(20), tertiary.Tone(30), tertiary.Tone(90),
				neutral.Tone(6), neutral.Tone(12), neutralVariant.Tone(30),
				neutral.Tone(90), neutralVariant.Tone(80), neutralVariant.Tone(60), neutralVariant.Tone(30),
				neutral);
		}

		/// <summary>
		/// The entries of the theme resource dictionary of this application for two schemes: the keys without a
		/// suffix carry the light value, the keys with "Dark" carry the dark one, which is what Colors.xaml does and
		/// what the AppThemeBinding of the views expects.
		/// </summary>
		public static Dictionary<string, Color> ToResourceEntries(MaterialScheme light, MaterialScheme dark)
		{
			return new Dictionary<string, Color>
			{
				["Primary"] = light.Primary,
				["OnPrimary"] = light.OnPrimary,
				["PrimaryContainer"] = light.PrimaryContainer,
				["OnPrimaryContainer"] = light.OnPrimaryContainer,
				["PrimaryDark"] = dark.Primary,
				["OnPrimaryDark"] = dark.OnPrimary,
				["PrimaryContainerDark"] = dark.PrimaryContainer,
				["OnPrimaryContainerDark"] = dark.OnPrimaryContainer,
				["PrimaryDarkText"] = dark.OnPrimary,

				["Secondary"] = light.Secondary,
				["OnSecondary"] = light.OnSecondary,
				["SecondaryContainer"] = light.SecondaryContainer,
				["OnSecondaryContainer"] = light.OnSecondaryContainer,
				["SecondaryDark"] = dark.Secondary,
				["OnSecondaryDark"] = dark.OnSecondary,
				["SecondaryContainerDark"] = dark.SecondaryContainer,
				["OnSecondaryContainerDark"] = dark.OnSecondaryContainer,
				["SecondaryDarkText"] = dark.OnSecondary,

				["Tertiary"] = light.Tertiary,
				["OnTertiary"] = light.OnTertiary,
				["TertiaryContainer"] = light.TertiaryContainer,
				["OnTertiaryContainer"] = light.OnTertiaryContainer,
				["TertiaryDark"] = dark.Tertiary,
				["OnTertiaryDark"] = dark.OnTertiary,
				["TertiaryContainerDark"] = dark.TertiaryContainer,
				["OnTertiaryContainerDark"] = dark.OnTertiaryContainer,

				["SurfaceLight"] = light.Surface,
				["SurfaceContainerLight"] = light.SurfaceContainer,
				["SurfaceVariantLight"] = light.SurfaceVariant,
				["OnSurfaceLight"] = light.OnSurface,
				["OnSurfaceVariantLight"] = light.OnSurfaceVariant,
				["OutlineLight"] = light.Outline,
				["OutlineVariantLight"] = light.OutlineVariant,

				["SurfaceDark"] = dark.Surface,
				["SurfaceContainerDark"] = dark.SurfaceContainer,
				["SurfaceVariantDark"] = dark.SurfaceVariant,
				["OnSurfaceDark"] = dark.OnSurface,
				["OnSurfaceVariantDark"] = dark.OnSurfaceVariant,
				["OutlineDark"] = dark.Outline,
				["OutlineVariantDark"] = dark.OutlineVariant,

				// The neutral shades the styles of the application use for text that is one or two steps lighter.
				["Gray100"] = light.Neutral.Tone(96),
				["Gray200"] = light.Neutral.Tone(90),
				["Gray300"] = light.Neutral.Tone(80),
				["Gray400"] = light.Neutral.Tone(60),
				["Gray500"] = light.Neutral.Tone(50),
				["Gray600"] = light.Neutral.Tone(30),
				["Gray900"] = light.Neutral.Tone(10),
				["Gray950"] = light.Neutral.Tone(6),
			};
		}
	}
}
