using Microsoft.Maui.Graphics;
using WkcCommunicator.Types;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>Where the colour scheme of the application comes from.</summary>
	public enum ThemeColorSource
	{
		/// <summary>The palette of Colors.xaml (the seed of the app icon, orange).</summary>
		Default = 0,

		/// <summary>The colours the platform derived from the wallpaper (Android 12 and later).</summary>
		Wallpaper = 1,

		/// <summary>A scheme generated from a colour that was picked by the user.</summary>
		Seed = 2,
	}

	/// <summary>
	/// The colour scheme of the application, chosen in code.
	///
	/// Calling one of the <c>Use…</c> methods rebuilds the complete Material 3 role set and writes it into two
	/// merged dictionaries of the application: the palette keys of Colors.xaml (both the light and the dark one,
	/// which is what the code that paints the chrome reads) and the <c>Theme…</c> keys, which hold the colour of
	/// the mode that is on screen and are what the views bind to with <c>DynamicResource</c>.
	///
	/// Nothing is recreated: the views follow the dictionary, and the new colours are faded in over a few hundred
	/// milliseconds, so a scheme can be changed often (a card of a connected device, for example) without the
	/// window blinking. The choice is stored so it survives a restart; the preference page will call the same
	/// methods once the settings exist.
	/// </summary>
	public static class AppColors
	{
		/// <summary>Length of the fade between two schemes, in milliseconds.</summary>
		public const uint TransitionMilliseconds = 260;

		// The chroma of each palette of a tonal spot scheme, in CAM16 chroma. These are the values of the tonal spot
		// variant Material uses, so a scheme here matches the one another Material 3 application generates.
		private const double PrimaryChroma = 36;
		private const double SecondaryChroma = 16;
		private const double TertiaryChroma = 24;
		private const double NeutralChroma = 6;
		private const double NeutralVariantChroma = 8;

		// The role and the two keys of the palette of Colors.xaml that carry it. The neutral shades stay out of it: they are the fixed ramp of the template.
		private static readonly (string Role, string LightKey, string DarkKey)[] PaletteRoles =
		[
			("Primary", "Primary", "PrimaryDark"),
			("OnPrimary", "OnPrimary", "OnPrimaryDark"),
			("PrimaryContainer", "PrimaryContainer", "PrimaryContainerDark"),
			("OnPrimaryContainer", "OnPrimaryContainer", "OnPrimaryContainerDark"),
			("Secondary", "Secondary", "SecondaryDark"),
			("OnSecondary", "OnSecondary", "OnSecondaryDark"),
			("SecondaryContainer", "SecondaryContainer", "SecondaryContainerDark"),
			("OnSecondaryContainer", "OnSecondaryContainer", "OnSecondaryContainerDark"),
			("Tertiary", "Tertiary", "TertiaryDark"),
			("OnTertiary", "OnTertiary", "OnTertiaryDark"),
			("TertiaryContainer", "TertiaryContainer", "TertiaryContainerDark"),
			("OnTertiaryContainer", "OnTertiaryContainer", "OnTertiaryContainerDark"),
			("Surface", "SurfaceLight", "SurfaceDark"),
			("SurfaceContainer", "SurfaceContainerLight", "SurfaceContainerDark"),
			("SurfaceVariant", "SurfaceVariantLight", "SurfaceVariantDark"),
			("OnSurface", "OnSurfaceLight", "OnSurfaceDark"),
			("OnSurfaceVariant", "OnSurfaceVariantLight", "OnSurfaceVariantDark"),
			("Outline", "OutlineLight", "OutlineDark"),
			("OutlineVariant", "OutlineVariantLight", "OutlineVariantDark"),
		];

		private static readonly Dictionary<string, Color> Defaults = new();

		private static ResourceDictionary? _palette;
		private static ResourceDictionary? _theme;
		private static MaterialScheme? _light;
		private static MaterialScheme? _dark;
		private static bool _installed;
		private static string? _animation;

		/// <summary>Where the colours in use come from.</summary>
		public static ThemeColorSource ColorSource { get; private set; } = ThemeColorSource.Default;

		/// <summary>The colour a <see cref="ThemeColorSource.Seed"/> scheme was generated from.</summary>
		public static Color? SeedColor { get; private set; }

		/// <summary>Raised while and after the colours changed, so the chrome repaints itself.</summary>
		public static event EventHandler? Changed;

		/// <summary>Whether the theme on screen is the dark one.</summary>
		public static bool IsDarkMode
		{
			get
			{
#if ANDROID
				try
				{
					if (Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is { } activity
						&& activity.Resources?.Configuration is { } configuration)
						return (configuration.UiMode & Android.Content.Res.UiMode.NightMask) == Android.Content.Res.UiMode.NightYes;
				}
				catch
				{
					// No activity yet: the platform theme is the answer below.
				}
#endif
				return Application.Current?.RequestedTheme == AppTheme.Dark;
			}
		}

		/// <summary>
		/// Applies the stored choice. Called once when the application is built, before the first window, so the
		/// views are created with the colours of the stored scheme.
		/// </summary>
		/// <summary>Whether the scheme of the app is the active one (and <see cref="Changed"/> fires).</summary>
		public static bool IsInstalled => _installed;

		public static void Install()
		{
			ThemeColorSource source = ThemeColorSource.Default;
			Color? seed = null;

			try
			{
				var stored = AppPreference.Current;
				source = stored.ThemeSource;

				if (!string.IsNullOrWhiteSpace(stored.ThemeSeed))
					seed = Color.FromArgb(stored.ThemeSeed);
			}
			catch
			{
				// A preference store that cannot be read leaves the default palette in place.
			}

			if (source == ThemeColorSource.Seed && seed is null)
				source = ThemeColorSource.Default;

			CreateSchemes(source, seed, out MaterialScheme? light, out MaterialScheme? dark, out bool resolved, out Color? resolvedSeed);
			if (source != ThemeColorSource.Default && !resolved)
				source = ThemeColorSource.Default;

			_light = light;
			_dark = dark;
			ColorSource = source;
			SeedColor = resolved ? resolvedSeed : null;

			CacheDefaults();
			EnsureDictionaries();
			WriteValues();

			_installed = true;

		}


		/// <summary>Returns to the palette of Colors.xaml.</summary>
		public static void UseDefault() => Apply(ThemeColorSource.Default, null, persist: true);

		/// <summary>
		/// Takes the hue of the wallpaper colours of the platform (Android 12 and later). Returns <c>false</c> and
		/// leaves the colours alone where the platform has none.
		/// </summary>
		public static bool UseWallpaper() => Apply(ThemeColorSource.Wallpaper, null, persist: true);

		/// <summary>Generates the scheme from <paramref name="seed"/> and applies it.</summary>
		public static void UseSeed(Color seed) => Apply(ThemeColorSource.Seed, seed, persist: true);

		/// <summary>
		/// Re-reads the colours of the theme that is on screen after the light/dark setting changed. The window is
		/// not recreated: the values are faded to the new mode.
		/// </summary>
		public static void RefreshForSystemTheme()
		{
			if (!_installed)
				return;

			EnsureDictionaries();
			Animate(TargetValues());
		}

		// The colours the application chrome paints itself with, resolved for the theme that is on screen.

		public static Color Surface(bool dark) => PaletteValue("Surface", dark);

		public static Color SurfaceContainer(bool dark) => PaletteValue("SurfaceContainer", dark);

		public static Color OnSurface(bool dark) => PaletteValue("OnSurface", dark);

		public static Color OnSurfaceVariant(bool dark) => PaletteValue("OnSurfaceVariant", dark);

		public static Color Primary(bool dark) => PaletteValue("Primary", dark);

		public static Color OnPrimary(bool dark) => PaletteValue("OnPrimary", dark);

		public static Color Outline(bool dark) => PaletteValue("Outline", dark);

		public static Color OutlineVariant(bool dark) => PaletteValue("OutlineVariant", dark);

		private static bool Apply(ThemeColorSource source, Color? seed, bool persist)
		{
			CreateSchemes(source, seed, out MaterialScheme? light, out MaterialScheme? dark, out bool resolved, out Color? resolvedSeed);

			if (source != ThemeColorSource.Default && !resolved)
				source = ThemeColorSource.Default;

			_light = light;
			_dark = dark;
			ColorSource = source;
			SeedColor = resolved ? resolvedSeed : null;

			EnsureDictionaries();
			Animate(TargetValues());

			if (persist)
			{
				try
				{
					var stored = AppPreference.Current;
					stored.ThemeSource = source;
					stored.ThemeSeed = SeedColor is { } color ? ToHex(color) : string.Empty;
					stored.Save();
				}
				catch
				{
					// A preference store that cannot be written only costs the choice at the next start.
				}
			}

			return resolved;
		}

		/// <summary>The schemes of a source, or <c>false</c> where the source cannot produce one.</summary>
		private static void CreateSchemes(ThemeColorSource source, Color? seed,
			out MaterialScheme? light, out MaterialScheme? dark, out bool resolved, out Color? resolvedSeed)
		{
			light = null;
			dark = null;
			resolved = source == ThemeColorSource.Default;
			resolvedSeed = source == ThemeColorSource.Seed ? seed : null;

			if (source == ThemeColorSource.Seed && seed is { } picked)
			{
				CreateSeedSchemes(picked, out light, out dark);
				return;
			}

			if (source == ThemeColorSource.Wallpaper)
			{
				resolved = TryCreateWallpaperSchemes(out light, out dark);

				if (!resolved)
					resolvedSeed = null;
			}
		}

		/// <summary>The hues of five palettes of a scheme: the accents, the tertiary, the neutrals and the variants.</summary>
		private static void CreateSeedSchemes(Color seed, out MaterialScheme light, out MaterialScheme dark)
		{
			double hue = Hct.FromColor(seed).Hue;

			TonalPalette primary = new(hue, PrimaryChroma);
			TonalPalette secondary = new(hue, SecondaryChroma);
			TonalPalette tertiary = new(hue + 60, TertiaryChroma);
			TonalPalette neutral = new(hue, NeutralChroma);
			TonalPalette neutralVariant = new(hue, NeutralVariantChroma);

			light = MaterialScheme.Create(primary, secondary, tertiary, neutral, neutralVariant, dark: false);
			dark = MaterialScheme.Create(primary, secondary, tertiary, neutral, neutralVariant, dark: true);
		}

		/// <summary>
		/// The scheme built from the wallpaper palettes of the platform, or <c>false</c> where the platform has none
		/// (below Android 12, or a launcher that does not derive colours from the wallpaper).
		/// </summary>
		private static bool TryCreateWallpaperSchemes(out MaterialScheme light, out MaterialScheme dark)
		{
			light = null!;
			dark = null!;

#if ANDROID
			// The platform derives five palettes from the wallpaper; the accents carry the hue of the wallpaper and
			// the two neutrals tint its surfaces. Their hue is taken as it is and the chroma of each role of this
			// application is applied on top, so the scheme keeps the depth relationships of the palette.
			if (OperatingSystem.IsAndroidVersionAtLeast(31)
				&& TryReadSystemColor("system_accent1_500", out Color accent)
				&& TryReadSystemColor("system_neutral1_500", out Color neutral))
			{
				bool hasTertiary = TryReadSystemColor("system_accent3_500", out Color accent3);
				bool hasVariant = TryReadSystemColor("system_neutral2_500", out Color neutralVariant);

				double accentHue = Hct.FromColor(accent).Hue;
				double tertiaryHue = hasTertiary ? Hct.FromColor(accent3).Hue : accentHue + 60;
				double neutralHue = Hct.FromColor(neutral).Hue;
				double variantHue = hasVariant ? Hct.FromColor(neutralVariant).Hue : neutralHue;

				TonalPalette primary = new(accentHue, PrimaryChroma);
				TonalPalette secondary = new(accentHue, SecondaryChroma);
				TonalPalette tertiary = new(tertiaryHue, TertiaryChroma);
				TonalPalette neutralPalette = new(neutralHue, NeutralChroma);
				TonalPalette neutralVariantPalette = new(variantHue, NeutralVariantChroma);

				light = MaterialScheme.Create(primary, secondary, tertiary, neutralPalette, neutralVariantPalette, dark: false);
				dark = MaterialScheme.Create(primary, secondary, tertiary, neutralPalette, neutralVariantPalette, dark: true);
				return true;
			}
#endif
			return false;
		}

#if ANDROID
		/// <summary>One of the wallpaper colours of the platform, for example <c>system_accent1_500</c>.</summary>
		private static bool TryReadSystemColor(string name, out Color color)
		{
			color = Colors.Transparent;

			try
			{
				var context = Android.App.Application.Context;
				int identifier = context.Resources?.GetIdentifier(name, "color", "android") ?? 0;

				if (identifier == 0)
					return false;

				int argb = AndroidX.Core.Content.ContextCompat.GetColor(context, identifier);
				color = Color.FromRgb(((argb >> 16) & 0xFF) / 255f, ((argb >> 8) & 0xFF) / 255f, (argb & 0xFF) / 255f);
				return true;
			}
			catch
			{
				return false;
			}
		}
#endif

		/// <summary>Remembers the palette of Colors.xaml, which is what the default source paints with.</summary>
		private static void CacheDefaults()
		{
			Defaults.Clear();

			if (Application.Current?.Resources is not { } resources)
				return;

			foreach (var role in PaletteRoles)
			{
				if (resources.TryGetValue(role.LightKey, out object? light) && light is Color lightColor)
					Defaults[role.LightKey] = lightColor;

				if (resources.TryGetValue(role.DarkKey, out object? dark) && dark is Color darkColor)
					Defaults[role.DarkKey] = darkColor;
			}
		}

		/// <summary>The dictionary that carries the generated palette, and the one the views bind to.</summary>
		private static void EnsureDictionaries()
		{
			if (Application.Current is not { } application)
				return;

			if (_palette is null)
			{
				_palette = new ResourceDictionary();
				application.Resources.MergedDictionaries.Add(_palette);
			}

			if (_theme is null)
			{
				_theme = new ResourceDictionary();
				application.Resources.MergedDictionaries.Add(_theme);
			}
		}

		/// <summary>The values of the palette for the mode on screen.</summary>
		private static Dictionary<string, Color> TargetValues()
		{
			bool dark = IsDarkMode;
			Dictionary<string, Color> values = new(PaletteRoles.Length * 2);

			foreach (var role in PaletteRoles)
			{
				values[role.LightKey] = Resolve(role.Role, dark: false);
				values[role.DarkKey] = Resolve(role.Role, dark: true);
				values["Theme" + role.Role] = dark ? values[role.DarkKey] : values[role.LightKey];
			}

			return values;
		}

		/// <summary>The values that are on screen right now, used as the starting point of a fade.</summary>
		private static Dictionary<string, Color> CurrentValues()
		{
			Dictionary<string, Color> values = new(PaletteRoles.Length * 2);

			foreach (var role in PaletteRoles)
			{
				values[role.LightKey] = PaletteValue(role.Role, dark: false);
				values[role.DarkKey] = PaletteValue(role.Role, dark: true);
				values["Theme" + role.Role] = ThemeValue(role.Role);
			}

			return values;
		}

		/// <summary>Fades the dictionary from what is on screen to <paramref name="target"/>.</summary>
		private static void Animate(Dictionary<string, Color> target)
		{
			if (_palette is null || _theme is null)
			{
				WriteValues(target);
				return;
			}

			Dictionary<string, Color> from = CurrentValues();
			var dispatcher = Application.Current?.Dispatcher;

			if (dispatcher is null)
			{
				WriteValues(target);
				return;
			}

			_animation = "theme";
			DateTime started = DateTime.UtcNow;

			void Step()
			{
				double progress = (DateTime.UtcNow - started).TotalMilliseconds / TransitionMilliseconds;

				if (progress >= 1)
				{
					_animation = null;
					WriteValues(target);
					return;
				}

				WriteBlend(from, target, progress);
				dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(16), Step);
			}

			// The first frame is written immediately, so a change that lands between two frames is not lost.
			WriteBlend(from, target, 0);
			dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(16), Step);
		}
		/// <summary>Writes one step of the fade: every entry is mixed by <paramref name="progress"/>.</summary>
		private static void WriteBlend(Dictionary<string, Color> from, Dictionary<string, Color> target, double progress)
		{
			if (_palette is null || _theme is null)
				return;

			foreach (var entry in target)
			{
				Color start = from.TryGetValue(entry.Key, out Color value) ? value : entry.Value;
				Color mixed = Mix(start, entry.Value, progress);

				if (entry.Key.StartsWith("Theme", StringComparison.Ordinal))
					_theme[entry.Key] = mixed;
				else
					_palette[entry.Key] = mixed;
			}

			RaiseChanged();
		}

		/// <summary>Writes the target values without a fade (the first window, or no host to animate on).</summary>
		private static void WriteValues(Dictionary<string, Color>? target = null)
		{
			if (_palette is null || _theme is null)
				return;

			foreach (var entry in target ?? TargetValues())
			{
				if (entry.Key.StartsWith("Theme", StringComparison.Ordinal))
					_theme[entry.Key] = entry.Value;
				else
					_palette[entry.Key] = entry.Value;
			}

			RaiseChanged();
		}

		private static void RaiseChanged() => Changed?.Invoke(null, EventArgs.Empty);

		/// <summary>The colour of a role for the mode on screen, from the scheme or from the palette of Colors.xaml.</summary>
		private static Color Resolve(string role, bool dark)
		{
			MaterialScheme? scheme = dark ? _dark : _light;

			if (scheme is null)
			{
				string key = KeyOf(role, dark);
				return Defaults.TryGetValue(key, out Color fallback) ? fallback : Colors.Transparent;
			}

			return role switch
			{
				"Primary" => scheme.Primary,
				"OnPrimary" => scheme.OnPrimary,
				"PrimaryContainer" => scheme.PrimaryContainer,
				"OnPrimaryContainer" => scheme.OnPrimaryContainer,
				"Secondary" => scheme.Secondary,
				"OnSecondary" => scheme.OnSecondary,
				"SecondaryContainer" => scheme.SecondaryContainer,
				"OnSecondaryContainer" => scheme.OnSecondaryContainer,
				"Tertiary" => scheme.Tertiary,
				"OnTertiary" => scheme.OnTertiary,
				"TertiaryContainer" => scheme.TertiaryContainer,
				"OnTertiaryContainer" => scheme.OnTertiaryContainer,
				"Surface" => scheme.Surface,
				"SurfaceContainer" => scheme.SurfaceContainer,
				"SurfaceVariant" => scheme.SurfaceVariant,
				"OnSurface" => scheme.OnSurface,
				"OnSurfaceVariant" => scheme.OnSurfaceVariant,
				"Outline" => scheme.Outline,
				"OutlineVariant" => scheme.OutlineVariant,
				_ => scheme.Neutral.Tone(30),
			};
		}

		/// <summary>The palette key of a role, or the role itself for the neutral shades.</summary>
		private static string KeyOf(string role, bool dark)
		{
			foreach (var entry in PaletteRoles)
			{
				if (entry.Role == role)
					return dark ? entry.DarkKey : entry.LightKey;
			}

			return role;
		}

		/// <summary>The value of a palette key that is on screen now.</summary>
		private static Color PaletteValue(string role, bool dark)
		{
			string key = KeyOf(role, dark);

			if (_palette is not null && _palette.TryGetValue(key, out object? current) && current is Color color)
				return color;

			return Defaults.TryGetValue(key, out Color fallback) ? fallback : Colors.Transparent;
		}

		/// <summary>The value of the role for the mode on screen, that the views bind to.</summary>
		private static Color ThemeValue(string role)
		{
			string key = "Theme" + role;

			if (_theme is not null && _theme.TryGetValue(key, out object? current) && current is Color color)
				return color;

			return PaletteValue(role, IsDarkMode);
		}

		private static Color Mix(Color from, Color to, double progress)
		{
			double t = Math.Clamp(progress, 0, 1);

			return Color.FromRgba(
				from.Red + (to.Red - from.Red) * t,
				from.Green + (to.Green - from.Green) * t,
				from.Blue + (to.Blue - from.Blue) * t,
				from.Alpha + (to.Alpha - from.Alpha) * t);
		}

		private static string ToHex(Color color) =>
			$"#{(int)Math.Round(color.Red * 255):X2}{(int)Math.Round(color.Green * 255):X2}{(int)Math.Round(color.Blue * 255):X2}";
	}
}
