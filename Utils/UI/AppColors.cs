using Microsoft.Maui.Graphics;
using WkcCommunicator.Types;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// The colour scheme of the application, chosen in code.
	///
	/// Calling one of the <c>Use闂?/c> methods rebuilds the complete Material 3 role set and writes it into two
	/// merged dictionaries of the application: the palette keys of Colors.xaml (both the light and the dark one,
	/// which is what the code that paints the chrome reads) and the <c>Theme闂?/c> keys, which hold the colour of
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
		private const uint AnimationFrameMilliseconds = 1;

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

			// The roles the palette of Colors.xaml does not carry. They are always generated from the scheme, so a
			// view can use the error tone or a finer surface step without a colour of its own.
			("Error", "Error", "ErrorDark"),
			("OnError", "OnError", "OnErrorDark"),
			("ErrorContainer", "ErrorContainer", "ErrorContainerDark"),
			("OnErrorContainer", "OnErrorContainer", "OnErrorContainerDark"),
			("SurfaceDim", "SurfaceDim", "SurfaceDimDark"),
			("SurfaceBright", "SurfaceBright", "SurfaceBrightDark"),
			("SurfaceContainerLowest", "SurfaceContainerLowest", "SurfaceContainerLowestDark"),
			("SurfaceContainerLow", "SurfaceContainerLow", "SurfaceContainerLowDark"),
			("SurfaceContainerHigh", "SurfaceContainerHigh", "SurfaceContainerHighDark"),
			("SurfaceContainerHighest", "SurfaceContainerHighest", "SurfaceContainerHighestDark"),
			("InverseSurface", "InverseSurface", "InverseSurfaceDark"),
			("InverseOnSurface", "InverseOnSurface", "InverseOnSurfaceDark"),
			("InversePrimary", "InversePrimary", "InversePrimaryDark"),
			("SurfaceTint", "SurfaceTint", "SurfaceTintDark"),
			("Scrim", "Scrim", "ScrimDark"),
			("Shadow", "Shadow", "ShadowDark"),
		];

		/// <summary>The tonal palettes whose ramp is published as resources, for example <c>Error100</c>.</summary>
		private static readonly (string Name, Func<MaterialScheme, TonalPalette> Palette)[] Ramps =
		[
			("Primary", scheme => scheme.Primary),
			("Secondary", scheme => scheme.Secondary),
			("Accent", scheme => scheme.Accent),
			("Tertiary", scheme => scheme.Tertiary),
			("Neutral", scheme => scheme.Neutral),
			("NeutralVariant", scheme => scheme.NeutralVariant),
			("Error", scheme => scheme.Error),
		];

		/// <summary>The resource keys of every ramp step, in the order <see cref="ComputeRamps"/> emits them.</summary>
		private static readonly string[] RampKeyNames = CreateRampKeyNames();

		private static string[] CreateRampKeyNames()
		{
			List<string> keys = new(808);

			foreach (var (name, _) in Ramps)
			{
				foreach (int level in TonalPalette.RampLevels)
					keys.Add($"{name}{level}");
			}

			foreach (int level in TonalPalette.RampLevels)
				keys.Add($"Gray{level}");

			return keys.ToArray();
		}

		// The view trees that are not in the window of the application (the preference page hosted by an
		// activity of its own) and therefore need the tone ramps copied to their own resources. Weak references:
		// a closed page is released without telling this class.
		private static readonly List<WeakReference<ResourceDictionary>> RampTargets = new();
		private static int _rampPublishVersion;

		// The ramp keys the views of the application actually follow (see Styles.xaml and the other views): they
		// are faded with the roles, over the same duration. The other levels of the ramps are kept published for
		// the rest of the palette (a view added later can name any level), but are written after the fade.
		private static readonly (string Key, string Palette, double Level)[] AnimatedRamps =
		[
			("Gray70", "Gray", 70),
			("Gray100", "Gray", 100),
			("Gray200", "Gray", 200),
			("Gray300", "Gray", 300),
			("Gray400", "Gray", 400),
			("Gray500", "Gray", 500),
			("Gray600", "Gray", 600),
			("Gray900", "Gray", 900),
			("Neutral150", "Neutral", 150),
			("Neutral800", "Neutral", 800),
		];

		private static readonly HashSet<string> AnimatedRampKeys =
			new(AnimatedRamps.Select(ramp => ramp.Key), StringComparer.Ordinal);

		private static Color AnimatedRampValue((string Key, string Palette, double Level) ramp)
		{
			MaterialScheme? scheme = _extraLight;
			return scheme is null ? Colors.Transparent : PaletteTone(scheme, ramp.Palette, ramp.Level);
		}


		private static readonly Dictionary<string, Color> Defaults = new();

		private static ResourceDictionary? _palette;
		private static ResourceDictionary? _theme;
		private static MaterialScheme? _light;
		private static MaterialScheme? _dark;
		private static MaterialScheme? _extraLight;
		private static MaterialScheme? _extraDark;
		private static bool _installed;
		private static string? _animation;

		// The fade that is running: its version lets a newer fade cancel it, and the target it heads for lets a
		// repeated announcement of the same scheme be ignored.
		private static int _animationVersion;
		private static Dictionary<string, Color>? _target;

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
				// Setting the theme of the app swaps the requested theme of the application without touching the
				// ui mode of the activity, so the requested theme is the answer; it follows the system mode by
				// itself where the user left the choice to the system.
				AppTheme theme = Application.Current?.RequestedTheme ?? AppTheme.Unspecified;

				if (theme == AppTheme.Dark)
					return true;

				if (theme == AppTheme.Light)
					return false;

#if ANDROID
				try
				{
					if (Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is { } activity
						&& activity.Resources?.Configuration is { } configuration)
						return (configuration.UiMode & Android.Content.Res.UiMode.NightMask) == Android.Content.Res.UiMode.NightYes;
				}
				catch
				{
					// No activity yet and no requested theme: the light one is the answer.
				}
#endif
				return false;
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

				if (stored.ThemeSeed >> 24 == 0xFF)
					seed = Color.FromUint(stored.ThemeSeed);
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
			RefreshExtraSchemes();
			ColorSource = source;
			SeedColor = resolved ? resolvedSeed : null;

			CacheDefaults();
			RefreshExtraSchemes();
			EnsureDictionaries();
			WriteRampValues();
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

		/// <summary>
		/// Copies the colours of the roles for the mode that is on screen into the resources of a view tree that is
		/// not part of the window of the application (a page that an activity of its own hosts). Such a tree does not
		/// receive the change notifications of the resources of the application, so its own dictionary is kept in
		/// step here; every key exists in the dictionary first, so the views that follow it with
		/// <c>DynamicResource</c> are told about every new value.
		/// </summary>
		public static void ApplyThemeTo(ResourceDictionary resources)
		{
			if (_theme is null)
				return;

			foreach (var role in PaletteRoles)
			{
				string key = "Theme" + role.Role;

				if (_theme.TryGetValue(key, out object? value) && value is Color color)
					resources[key] = color;
			}

			// The ramp steps the views follow (the styles of the page) fade with the roles: they are copied on
			// every frame as well, not only when the fade is over.
			if (_palette is not null)
			{
				foreach (var ramp in AnimatedRamps)
				{
					if (_palette.TryGetValue(ramp.Key, out object? value) && value is Color color)
						resources[ramp.Key] = color;
				}
			}
		}

		public static Color Surface(bool dark) => PaletteValue("Surface", dark);

		public static Color SurfaceContainer(bool dark) => PaletteValue("SurfaceContainer", dark);

		public static Color OnSurface(bool dark) => PaletteValue("OnSurface", dark);

		public static Color OnSurfaceVariant(bool dark) => PaletteValue("OnSurfaceVariant", dark);

		public static Color Primary(bool dark) => PaletteValue("Primary", dark);

		public static Color OnPrimary(bool dark) => PaletteValue("OnPrimary", dark);

		public static Color Outline(bool dark) => PaletteValue("Outline", dark);

		public static Color OutlineVariant(bool dark) => PaletteValue("OutlineVariant", dark);

		public static Color SecondaryContainer(bool dark) => PaletteValue("SecondaryContainer", dark);

		public static Color Error(bool dark) => PaletteValue("Error", dark);

		public static Color OnError(bool dark) => PaletteValue("OnError", dark);

		public static Color ErrorContainer(bool dark) => PaletteValue("ErrorContainer", dark);

		public static Color OnErrorContainer(bool dark) => PaletteValue("OnErrorContainer", dark);

		public static Color SurfaceDim(bool dark) => PaletteValue("SurfaceDim", dark);

		public static Color SurfaceBright(bool dark) => PaletteValue("SurfaceBright", dark);

		public static Color SurfaceContainerLowest(bool dark) => PaletteValue("SurfaceContainerLowest", dark);

		public static Color SurfaceContainerLow(bool dark) => PaletteValue("SurfaceContainerLow", dark);

		public static Color SurfaceContainerHigh(bool dark) => PaletteValue("SurfaceContainerHigh", dark);

		public static Color SurfaceContainerHighest(bool dark) => PaletteValue("SurfaceContainerHighest", dark);

		public static Color InverseSurface(bool dark) => PaletteValue("InverseSurface", dark);

		public static Color InverseOnSurface(bool dark) => PaletteValue("InverseOnSurface", dark);

		public static Color InversePrimary(bool dark) => PaletteValue("InversePrimary", dark);

		public static Color SurfaceTint(bool dark) => PaletteValue("SurfaceTint", dark);

		public static Color Scrim(bool dark) => PaletteValue("Scrim", dark);

		public static Color Shadow(bool dark) => PaletteValue("Shadow", dark);

		/// <summary>The colour of one step of a ramp, for example <c>Error</c> at 800.</summary>
		public static Color Ramp(string palette, double level, bool dark)
		{
			MaterialScheme? scheme = dark ? _extraDark : _extraLight;

			return scheme is null ? Colors.Transparent : PaletteTone(scheme, palette, level);
		}

		/// <summary>One step of a palette of a scheme; <c>Gray</c> is the grey ramp of the neutral palette.</summary>
		private static Color PaletteTone(MaterialScheme scheme, string palette, double level)
		{
			if (palette.Equals("Gray", StringComparison.Ordinal))
				return scheme.Neutral.GrayRamp(level);

			foreach (var entry in Ramps)
			{
				if (entry.Name == palette)
					return entry.Palette(scheme).Ramp(level);
			}

			return Colors.Transparent;
		}

		private static bool Apply(ThemeColorSource source, Color? seed, bool persist)
		{
			// The same source and seed as the scheme on screen need no new scheme, fade or ramp update: nothing
			// would change. The stored choice is still written when the caller asked for it (a custom colour is
			// also stored by the preference page itself before it applies it).
			if (_installed && source != ThemeColorSource.Wallpaper && source == ColorSource && SameSeed(seed, SeedColor))
			{
				if (persist)
					PersistChoice(source, seed);

				return true;
			}

			CreateSchemes(source, seed, out MaterialScheme? light, out MaterialScheme? dark, out bool resolved, out Color? resolvedSeed);

			if (source != ThemeColorSource.Default && !resolved)
				source = ThemeColorSource.Default;

			_light = light;
			_dark = dark;
			RefreshExtraSchemes();
			ColorSource = source;
			SeedColor = resolved ? resolvedSeed : null;

			EnsureDictionaries();
			StartRampPublication();
			Animate(TargetValues());

			if (persist)
				PersistChoice(source, resolved ? resolvedSeed : null);

			return resolved;
		}

		private static bool SameSeed(Color? first, Color? second) =>
			first is null ? second is null : first.Equals(second);

		/// <summary>
		/// Stores where the colours come from. The seed belongs to the custom source: switching to the default
		/// palette or to the wallpaper keeps the colour the user picked, so going back to the custom source uses
		/// it again.
		/// </summary>
		private static void PersistChoice(ThemeColorSource source, Color? seed)
		{
			try
			{
				var stored = AppPreference.Current;
				stored.ThemeSource = source;

				if (source == ThemeColorSource.Seed && seed is { } chosen)
					stored.ThemeSeed = chosen.ToUint();
			}
			catch
			{
				// A preference store that cannot be written only costs the choice at the next start.
			}
		}

		/// <summary>Follows the card colour of a device; the stored theme of the preferences is left alone.</summary>
		public static void UseDevice(Color seed) => Apply(ThemeColorSource.Seed, seed, persist: false);

		/// <summary>Returns to the theme the preferences select, after a device colour followed a device.</summary>
		public static void UseConfigured()
		{
			ThemeColorSource source = ThemeColorSource.Default;
			Color? seed = null;

			try
			{
				AppPreference stored = AppPreference.Current;
				source = stored.ThemeSource;

				if (source == ThemeColorSource.Seed)
				{
					if (stored.ThemeSeed >> 24 == 0xFF)
						seed = Color.FromUint(stored.ThemeSeed);
					else
						source = ThemeColorSource.Default;
				}
			}
			catch
			{
				source = ThemeColorSource.Default;
			}

			Apply(source, seed, persist: false);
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
				resolved = true;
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

		/// <summary>
		/// Builds the scheme the roles that palette of Colors.xaml does not carry are read from: the error roles, the
		/// finer surface steps and the tone ramps. The default source keeps its exact palette for the roles it has,
		/// so these are generated from that primary instead of replacing the palette.
		/// </summary>
		private static void RefreshExtraSchemes()
		{
			if (_light is not null && _dark is not null)
			{
				_extraLight = _light;
				_extraDark = _dark;
				return;
			}

			Color primary = Defaults.TryGetValue("Primary", out Color stored) ? stored : Color.FromArgb("#F3AC70");
			CreateSeedSchemes(primary, out MaterialScheme light, out MaterialScheme dark);
			_extraLight = light;
			_extraDark = dark;
		}

		/// <summary>
		/// The dictionary that carries the generated palette, and the one the views bind to. The values are written
		/// into the dictionary of the application itself rather than into a merged one: a change in a dictionary
		/// that was merely added to <see cref="ResourceDictionary.MergedDictionaries"/> from code is not passed on
		/// to the views that follow a key with <c>DynamicResource</c>, while a change of the application dictionary
		/// is.
		/// </summary>
		private static void EnsureDictionaries()
		{
			if (Application.Current is not { } application)
				return;

			if (!ReferenceEquals(_palette, application.Resources))
			{
				_palette = application.Resources;
				_theme = application.Resources;
			}
		}

		/// <summary>The values of the palette for the mode on screen.</summary>
		private static Dictionary<string, Color> TargetValues()
		{
			bool dark = IsDarkMode;
			Dictionary<string, Color> values = new(PaletteRoles.Length * 3 + AnimatedRamps.Length);

			foreach (var role in PaletteRoles)
			{
				values[role.LightKey] = Resolve(role.Role, dark: false);
				values[role.DarkKey] = Resolve(role.Role, dark: true);
				values["Theme" + role.Role] = dark ? values[role.DarkKey] : values[role.LightKey];
			}

			foreach (var ramp in AnimatedRamps)
				values[ramp.Key] = AnimatedRampValue(ramp);

			return values;
		}

		/// <summary>
		/// Writes the tone ramps of every palette: Primary100 -> Error950 in steps of ten, so a level between two round
		/// steps (150, 70, 820) is a resource as well. The ramps are the same in both modes and do not take part in the
		/// fade of a scheme change - a fade would rewrite hundreds of resources on every frame.
		/// </summary>
		/// <summary>Writes the ramps synchronously; used while installing, before any view exists.</summary>
		private static void WriteRampValues()
		{
			if (_palette is null || _extraLight is not { } scheme)
				return;

			foreach (var entry in ComputeRamps(scheme))
				_palette[entry.Key] = entry.Value;

			RampVersion++;
		}

		/// <summary>
		/// Computes the ramps of the scheme on a background thread and writes them into the resources in small
		/// batches over the next frames. Writing all 808 keys at once (the colour maths and one resource change
		/// notification per key) took long enough to freeze the interface at the start of a theme change, while
		/// the fade itself stayed smooth; the fade now runs from the first frame and the ramps arrive in step
		/// with it.
		/// </summary>
		private static void StartRampPublication()
		{
			int version = ++_rampPublishVersion;

			if (_extraLight is not { } scheme)
				return;

			var dispatcher = Application.Current?.Dispatcher;

			if (dispatcher is null)
			{
				WriteRampValues();
				return;
			}

			_ = Task.Run(() =>
			{
				List<KeyValuePair<string, Color>> ramps;

				try
				{
					ramps = ComputeRamps(scheme);
				}
				catch
				{
					return;
				}

				dispatcher.Dispatch(() => PublishRampsWhenIdle(ramps, version));
			});
		}

		/// <summary>
		/// Writes the ramps that are not part of the fade once the fade on screen is over: the views that follow
		/// the animated ramp keys have reached their target by then, so these writes cannot pull any view out of
		/// step with the animation and they no longer slow its frames down.
		/// </summary>
		private static void PublishRampsWhenIdle(List<KeyValuePair<string, Color>> ramps, int version)
		{
			if (version != _rampPublishVersion)
				return;

			if (_animation is not null)
			{
				Application.Current?.Dispatcher?.DispatchDelayed(
					TimeSpan.FromMilliseconds(AnimationFrameMilliseconds),
					() => PublishRampsWhenIdle(ramps, version));
				return;
			}

			PublishRamps(ramps, version);
		}

		private static void PublishRamps(List<KeyValuePair<string, Color>> ramps, int version)
		{
			const int Chunk = 48;
			int index = 0;

			void PublishChunk()
			{
				if (version != _rampPublishVersion)
					return;

				int end = Math.Min(index + Chunk, ramps.Count);

				for (; index < end; index++)
				{
					KeyValuePair<string, Color> entry = ramps[index];

					if (AnimatedRampKeys.Contains(entry.Key))
						continue;

					if (_palette is not null)
						_palette[entry.Key] = entry.Value;

					PublishRampToTargets(entry.Key, entry.Value);
				}

				if (index < ramps.Count)
				{
					Application.Current?.Dispatcher?.DispatchDelayed(TimeSpan.FromMilliseconds(AnimationFrameMilliseconds), PublishChunk);
					return;
				}

				RampVersion++;
			}

			PublishChunk();
		}

		private static List<KeyValuePair<string, Color>> ComputeRamps(MaterialScheme scheme)
		{
			List<KeyValuePair<string, Color>> ramps = new(808);

			foreach (var (name, palette) in Ramps)
			{
				TonalPalette tones = palette(scheme);

				foreach (int level in TonalPalette.RampLevels)
					ramps.Add(new($"{name}{level}", tones.Ramp(level)));
			}

			// The grey ramp is the neutral palette, so it keeps the tint of the theme colour; its tones are the steps
			// of the template (Gray100 .. Gray950), so every key of the template follows the theme as well.
			TonalPalette neutral = scheme.Neutral;

			foreach (int level in TonalPalette.RampLevels)
				ramps.Add(new($"Gray{level}", neutral.GrayRamp(level)));

			return ramps;
		}

		private static void PublishRampToTargets(string key, Color color)
		{
			for (int i = RampTargets.Count - 1; i >= 0; i--)
			{
				if (!RampTargets[i].TryGetTarget(out ResourceDictionary? resources))
				{
					RampTargets.RemoveAt(i);
					continue;
				}

				resources[key] = color;
			}
		}

		/// <summary>Changes whenever the tone ramps were rewritten, so a caller can tell whether it has to sync them.</summary>
		public static int RampVersion { get; private set; }

		/// <summary>
		/// Lets a view tree that is not in the window of the application (a page hosted by an activity of its
		/// own) follow the tone ramps. It receives the ramps that are in use now, and every later change is copied
		/// into its resources together with the application's own (see <see cref="StartRampPublication"/>).
		/// </summary>
		public static void AttachRampTarget(ResourceDictionary resources)
		{
			if (_palette is not null)
			{
				foreach (string key in RampKeyNames)
				{
					if (_palette.TryGetValue(key, out object? value) && value is Color color)
						resources[key] = color;
				}
			}

			for (int i = RampTargets.Count - 1; i >= 0; i--)
			{
				if (!RampTargets[i].TryGetTarget(out ResourceDictionary? target))
				{
					RampTargets.RemoveAt(i);
					continue;
				}

				if (ReferenceEquals(target, resources))
					return;
			}

			RampTargets.Add(new WeakReference<ResourceDictionary>(resources));
		}
		/// <summary>The values that are on screen right now, used as the starting point of a fade.</summary>
		private static Dictionary<string, Color> CurrentValues()
		{
			Dictionary<string, Color> values = new(PaletteRoles.Length * 3 + AnimatedRamps.Length);

			foreach (var role in PaletteRoles)
			{
				values[role.LightKey] = PaletteValue(role.Role, dark: false);
				values[role.DarkKey] = PaletteValue(role.Role, dark: true);
				values["Theme" + role.Role] = ThemeValue(role.Role);
			}

			foreach (var ramp in AnimatedRamps)
			{
				values[ramp.Key] = _palette is not null
					&& _palette.TryGetValue(ramp.Key, out object? current)
					&& current is Color color
						? color
						: AnimatedRampValue(ramp);
			}

			return values;
		}

		/// <summary>Fades the dictionary from what is on screen to <paramref name="target"/>.</summary>
		private static void Animate(Dictionary<string, Color> target)
		{
			// A theme change is announced from more than one place (the requested theme of the application and the
			// configuration change of the window), and a fade that is already on its way to the same scheme must not
			// start over: two fades running at once write two different values for every frame, which shows as the
			// whole interface flashing back and forth. Only one fade runs at a time, and a new target cancels it.
			if (IsTarget(target))
				return;

			_target = target;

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
			int version = ++_animationVersion;
			DateTime started = DateTime.UtcNow;

			void Step()
			{
				if (version != _animationVersion)
					return;

				double progress = (DateTime.UtcNow - started).TotalMilliseconds / TransitionMilliseconds;

				if (progress >= 1)
				{
					_animation = null;
					WriteValues(target);
					return;
				}

				WriteBlend(from, target, progress);
				dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(AnimationFrameMilliseconds), Step);
			}

			// The first step is scheduled for the next frame instead of writing a blend of progress 0 right away:
			// that write changed nothing (every entry was its current value) and only cost a frame at the start
			// of the fade, which showed as a small freeze while the animation itself was smooth.
			dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(AnimationFrameMilliseconds), Step);
		}

		/// <summary>The target of the running (or the last) fade is the same scheme as <paramref name="target"/>.</summary>
		private static bool IsTarget(Dictionary<string, Color> target)
		{
			if (_target is null || _target.Count != target.Count)
				return false;

			foreach (var entry in target)
			{
				if (!_target.TryGetValue(entry.Key, out Color value) || !value.Equals(entry.Value))
					return false;
			}

			return true;
		}
		/// <summary>Writes one step of the fade: every entry is mixed by <paramref name="progress"/>.</summary>
		private static void WriteBlend(Dictionary<string, Color> from, Dictionary<string, Color> target, double progress)
		{
			if (_palette is null || _theme is null)
				return;

			foreach (var entry in target)
			{
				Color start = from.TryGetValue(entry.Key, out Color value) ? value : entry.Value;

				// An entry that does not change in this fade (the palette keys of both modes keep their colours
				// when only the mode changes, for example) is left alone: writing it every frame would only cost
				// a resource change notification and a repaint.
				if (start.Equals(entry.Value))
					continue;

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

			// A value written directly ends any fade that was still running.
			_animationVersion++;
			_animation = null;
			_target = target;

			foreach (var entry in target ?? TargetValues())
			{
				ResourceDictionary dictionary = entry.Key.StartsWith("Theme", StringComparison.Ordinal) ? _theme : _palette;

				if (dictionary.TryGetValue(entry.Key, out object? current) && current is Color color && color.Equals(entry.Value))
					continue;

				dictionary[entry.Key] = entry.Value;
			}

			RaiseChanged();
		}

		private static void RaiseChanged() => Changed?.Invoke(null, EventArgs.Empty);

		/// <summary>The colour of a role for the mode on screen, from the scheme or from the palette of Colors.xaml.</summary>
		private static Color Resolve(string role, bool dark)
		{
			MaterialScheme? scheme = dark ? _dark : _light;

			// The roles the palette of Colors.xaml does not carry come from a scheme that is always available: the
			// one of the source, or one built from the primary of the palette when the source is the palette itself.
			MaterialScheme? extra = scheme ?? (dark ? _extraDark : _extraLight);

			if (extra is null)
			{
				string key = KeyOf(role, dark);
				return Defaults.TryGetValue(key, out Color fallback) ? fallback : Colors.Transparent;
			}

			Color Pick(Func<MaterialScheme, Color> value)
			{
				if (scheme is not null)
					return value(scheme);

				// The palette of Colors.xaml wins for the roles it carries, so the default source keeps exactly the
				// colours it had; the roles it does not carry fall through to the generated scheme.
				string key = KeyOf(role, dark);

				if (Defaults.TryGetValue(key, out Color stored))
					return stored;

				return extra is not null ? value(extra) : Colors.Transparent;
			}

			return role switch
			{
				"Primary" => Pick(s => s.PrimaryRole),
				"OnPrimary" => Pick(s => s.OnPrimary),
				"PrimaryContainer" => Pick(s => s.PrimaryContainer),
				"OnPrimaryContainer" => Pick(s => s.OnPrimaryContainer),
				"Secondary" => Pick(s => s.SecondaryRole),
				"OnSecondary" => Pick(s => s.OnSecondary),
				"SecondaryContainer" => Pick(s => s.SecondaryContainer),
				"OnSecondaryContainer" => Pick(s => s.OnSecondaryContainer),
				"Tertiary" => Pick(s => s.TertiaryRole),
				"OnTertiary" => Pick(s => s.OnTertiary),
				"TertiaryContainer" => Pick(s => s.TertiaryContainer),
				"OnTertiaryContainer" => Pick(s => s.OnTertiaryContainer),
				"Surface" => Pick(s => s.Surface),
				"SurfaceContainer" => Pick(s => s.SurfaceContainer),
				"SurfaceVariant" => Pick(s => s.SurfaceVariant),
				"OnSurface" => Pick(s => s.OnSurface),
				"OnSurfaceVariant" => Pick(s => s.OnSurfaceVariant),
				"Outline" => Pick(s => s.Outline),
				"OutlineVariant" => Pick(s => s.OutlineVariant),

				"Error" => Pick(s => s.ErrorRole),
				"OnError" => Pick(s => s.OnError),
				"ErrorContainer" => Pick(s => s.ErrorContainer),
				"OnErrorContainer" => Pick(s => s.OnErrorContainer),
				"SurfaceDim" => Pick(s => s.SurfaceDim),
				"SurfaceBright" => Pick(s => s.SurfaceBright),
				"SurfaceContainerLowest" => Pick(s => s.SurfaceContainerLowest),
				"SurfaceContainerLow" => Pick(s => s.SurfaceContainerLow),
				"SurfaceContainerHigh" => Pick(s => s.SurfaceContainerHigh),
				"SurfaceContainerHighest" => Pick(s => s.SurfaceContainerHighest),
				"InverseSurface" => Pick(s => s.InverseSurface),
				"InverseOnSurface" => Pick(s => s.InverseOnSurface),
				"InversePrimary" => Pick(s => s.InversePrimary),
				"SurfaceTint" => Pick(s => s.SurfaceTint),
				"Scrim" => Pick(s => s.Scrim),
				"Shadow" => Pick(s => s.Shadow),

				_ => extra.Neutral.Tone(30),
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

		public static void ResetColorState()
		{
			switch(AppPreference.Current.ThemeSource)
			{
				case ThemeColorSource.Default: UseDefault(); break;
				case ThemeColorSource.Wallpaper: UseWallpaper(); break;
				case ThemeColorSource.Seed: UseSeed(Color.FromUint(AppPreference.Current.ThemeSeed)); break;
			}
		}
	}
}
