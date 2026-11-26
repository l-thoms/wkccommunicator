using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Android.Graphics;
using Microsoft.Maui.Graphics;
using Color = Microsoft.Maui.Graphics.Color;
using Path = System.IO.Path;
using AColor = Android.Graphics.Color;
using ABitmap = Android.Graphics.Bitmap;
using ABitmapConfig = Android.Graphics.Bitmap.Config;
using ACanvas = Android.Graphics.Canvas;
using APaint = Android.Graphics.Paint;
using ATypeface = Android.Graphics.Typeface;

namespace WkcCommunicator.Utils
{
	/// <summary>
	/// Renders icon glyphs from the bundled icon font
	/// (<c>Resources/Fonts/MaterialSymbolsOutlined.ttf</c>, a variable Material Symbols font) and returns
	/// them as an <see cref="ImageSource"/>, so a new icon never needs its own downloaded image file, and
	/// no <c>_dark</c> twin either, because the tint is applied while rendering.
	///
	/// The font ships as an app asset; the variable axes of the font (<c>FILL</c>, <c>GRAD</c>,
	/// <c>opsz</c>, <c>wght</c>) are applied through a typeface built for the requested combination, and the
	/// results are cached by the full request (name, size, colour, axes). Rendering happens on a plain
	/// bitmap, so the helper can be called from any thread.
	///
	/// Whether a name can be used is decided by the font file itself: a name is accepted only when the font
	/// lays it out as one single icon glyph (see <see cref="IsIconAvailable"/>).
	///
	/// Existing icon code is untouched: this is available for new icons and for later migrations.
	/// <code>
	/// // C#
	/// image.Source = IconsHelper.GetIcon("wifi", size: 24);
	/// image.Source = IconsHelper.GetIcon("battery_5_bar", size: 32, fill: true, weight: 600);
	///
	/// // XAML (xmlns:utils="clr-namespace:WkcCommunicator.Utils")
	/// &lt;Image WidthRequest="24" HeightRequest="24" Source="{utils:Icon Name=wifi, Size=24}"/&gt;
	/// &lt;Image Source="{utils:Icon Name=battery_full, Size=32, Color=#F3AC70, Fill=True}"/&gt;
	/// </code>
	/// </summary>
	public static class IconsHelper
	{
		/// <summary>File name of the icon font, which ships as an app asset from <c>Resources/Fonts</c>.</summary>
		public const string FontFileName = "MaterialSymbolsOutlined.ttf";

		/// <summary>Default icon size in device independent units.</summary>
		public const double DefaultSize = 24;

		/// <summary>Variable axis ranges of the font (<c>fvar</c> table).</summary>
		public const int WeightMin = 100, WeightMax = 700;
		public const int GradeMin = -50, GradeMax = 200;
		public const int OpticalSizeMin = 20, OpticalSizeMax = 48;

		// The glyph box is slightly smaller than the em box, so the text is drawn a bit larger than the
		// requested size and still fits the bitmap.
		private const double GlyphScale = 0.98;

		private static readonly ConcurrentDictionary<IconRequest, ImageSource> Cache = new();
		private static readonly ConcurrentDictionary<string, string?> LigatureCache = new();
		private static readonly ConcurrentDictionary<string, ATypeface> TypefaceCache = new();
		private static readonly object TypefaceLock = new();
		private static ATypeface? _defaultTypeface;
		private static string? _fontFilePath;

		/// <summary>
		/// Returns the icon rendered from the font, or <c>null</c> when the name is empty or the font does not
		/// contain it.
		/// </summary>
		/// <param name="name">Icon name, which is a ligature of the font (for example <c>wifi</c>, <c>settings</c>).</param>
		/// <param name="weight">Stroke weight, <see cref="WeightMin"/> to <see cref="WeightMax"/>.</param>
		/// <param name="grade">Emphasis, <see cref="GradeMin"/> to <see cref="GradeMax"/>.</param>
		/// <param name="opticalSize">Optical size, <see cref="OpticalSizeMin"/> to <see cref="OpticalSizeMax"/>; follows <paramref name="size"/> when omitted.</param>
		/// <param name="fill">Filled instead of outlined.</param>
		/// <param name="size">Icon size in device independent units; the bitmap is rendered at display density.</param>
		/// <param name="color">Tint of the glyph, the theme on-surface colour when omitted.</param>
		public static ImageSource? GetIcon(string name, int weight = 400, int grade = 0, int opticalSize = 0,
			bool fill = false, double size = DefaultSize, Color? color = null)
		{
			if (string.IsNullOrWhiteSpace(name) || !IsIconAvailable(name))
				return null;

			IconRequest request = CreateRequest(name, weight, grade, opticalSize, fill, size, color);
			return Cache.GetOrAdd(request, static key =>
			{
				byte[] png = RenderPng(key);
				return ImageSource.FromStream(() => new MemoryStream(png));
			});
		}

		/// <summary>Renders the icon to PNG bytes; used by <see cref="GetIcon"/> and by tests.</summary>
		public static byte[]? RenderIcon(string name, int weight = 400, int grade = 0, int opticalSize = 0,
			bool fill = false, double size = DefaultSize, Color? color = null)
		{
			if (string.IsNullOrWhiteSpace(name) || !IsIconAvailable(name))
				return null;

			return RenderPng(CreateRequest(name, weight, grade, opticalSize, fill, size, color));
		}

		/// <summary>
		/// Colour used when no tint is given: the on-surface colour of the current theme, so an icon follows
		/// light and dark mode without a second image file.
		/// </summary>
		public static Color ThemeIconColor
		{
			get
			{
				bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
				return GetResourceColor(dark ? "OnSurfaceDark" : "OnSurfaceLight", dark ? Colors.White : Colors.Black);
			}
		}

		/// <summary>Drops every cached icon (for example after a theme switch by hand).</summary>
		public static void ClearCache() => Cache.Clear();

		/// <summary>True when the icon font can be read from the app package.</summary>
		public static bool IsFontAvailable
		{
			get
			{
				try
				{
					GetDefaultTypeface();
					return true;
				}
				catch (Exception ex)
				{
					Debug.WriteLine($"[icons] the icon font {FontFileName} is unavailable: {ex.Message}");
					return false;
				}
			}
		}

		/// <summary>
		/// True when the font file itself renders <paramref name="name"/> as an icon, which is what decides
		/// whether an icon can be used. Names are the ligatures of the font, not the file names of the images
		/// the app used before.
		/// </summary>
		public static bool IsIconAvailable(string name)
		{
			try
			{
				return ResolveLigature(name) != null;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[icons] cannot check \"{name}\": {ex.Message}");
				return false;
			}
		}

		/// <summary>Diagnostics for one name: the measured glyph width and the width the plain letters would need.</summary>
		public static (float Glyph, float Letters, float Em, bool IsLigature) DescribeGlyph(string name)
		{
			using APaint paint = CreateProbePaint(GetDefaultTypeface(), out float em);
			float glyph = paint.MeasureText(name);
			float letters = MeasureLetters(paint, name);
			return (glyph, letters, em, IsLigatureGlyph(glyph, letters, em));
		}

		private static IconRequest CreateRequest(string name, int weight, int grade, int opticalSize, bool fill,
			double size, Color? color)
		{
			int pixels = ToPixels(size);
			int optical = opticalSize > 0
				? Math.Clamp(opticalSize, OpticalSizeMin, OpticalSizeMax)
				: Math.Clamp((int)Math.Round(size), OpticalSizeMin, OpticalSizeMax);

			return new IconRequest(
				NormalizeIconName(name),
				pixels,
				(color ?? ThemeIconColor).ToArgbUint(),
				Math.Clamp(weight, WeightMin, WeightMax),
				Math.Clamp(grade, GradeMin, GradeMax),
				optical,
				fill);
		}

		private static byte[] RenderPng(IconRequest request)
		{
			string ligature = ResolveLigature(request.Name)
				?? throw new ArgumentException($"The name \"{request.Name}\" is not a ligature of {FontFileName}.", nameof(request));
			ATypeface typeface = GetTypeface(request.VariationSettings);

			int size = request.SizePx;
			using var bitmap = ABitmap.CreateBitmap(size, size, ABitmapConfig.Argb8888!)!;
			bitmap.EraseColor(AColor.Transparent);

			using var canvas = new ACanvas(bitmap);
			using var paint = new APaint(Android.Graphics.PaintFlags.AntiAlias | Android.Graphics.PaintFlags.SubpixelText)
			{
				Color = new AColor(unchecked((int)request.Argb)),
				TextSize = (float)(size * GlyphScale),
				TextAlign = APaint.Align.Center,
			};
			paint.SetTypeface(typeface);

			APaint.FontMetrics metrics = paint.GetFontMetrics()!;
			float baseline = (float)(size / 2.0 - (metrics.Ascent + metrics.Descent) / 2.0);
			canvas.DrawText(ligature, size / 2f, baseline, paint);

			using var stream = new MemoryStream();
			bitmap.Compress(ABitmap.CompressFormat.Png!, 100, stream);
			return stream.ToArray();
		}

		/// <summary>Typeface for one variation axis combination; the font is variable, so axes are baked in here.</summary>
		private static ATypeface GetTypeface(string variationSettings)
		{
			if (TypefaceCache.TryGetValue(variationSettings, out ATypeface? cached))
				return cached;

			lock (TypefaceLock)
			{
				if (TypefaceCache.TryGetValue(variationSettings, out cached))
					return cached;

				ATypeface typeface = BuildTypeface(variationSettings);
				TypefaceCache[variationSettings] = typeface;
				return typeface;
			}
		}

		private static ATypeface BuildTypeface(string variationSettings)
		{
			var builder = new ATypeface.Builder(GetFontFilePath());
			if (OperatingSystem.IsAndroidVersionAtLeast(26))
				builder.SetFontVariationSettings(variationSettings);
			return builder.Build()!;
		}

		private static ATypeface GetDefaultTypeface()
		{
			if (_defaultTypeface != null)
				return _defaultTypeface;

			lock (TypefaceLock)
			{
				_defaultTypeface ??= BuildTypeface(IconRequest.DefaultVariationSettings);
				return _defaultTypeface;
			}
		}

		/// <summary>
		/// Path of the font file. The font is shipped as an app asset; Android's typeface builder needs a
		/// file path, so the asset is copied to the cache directory once. An embedded copy is used as a
		/// fallback if the asset is missing.
		/// </summary>
		private static string GetFontFilePath()
		{
			if (_fontFilePath != null && File.Exists(_fontFilePath))
				return _fontFilePath;

			lock (TypefaceLock)
			{
				if (_fontFilePath != null && File.Exists(_fontFilePath))
					return _fontFilePath;

				string path = Path.Combine(FileSystem.CacheDirectory, FontFileName);
				if (File.Exists(path) && new FileInfo(path).Length > 0)
					return _fontFilePath = path;

				using Stream? asset = TryOpenAsset()
					?? TryOpenEmbedded()
					?? throw new FileNotFoundException($"The icon font {FontFileName} is neither an app asset nor embedded.");

				using FileStream target = File.Create(path);
				asset.CopyTo(target);
				return _fontFilePath = path;
			}
		}

		private static Stream? TryOpenAsset()
		{
			try
			{
				return Android.App.Application.Context.Assets!.Open(FontFileName, Android.Content.Res.Access.Random);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[icons] the icon font asset is not readable: {ex.Message}");
				return null;
			}
		}

		private static Stream? TryOpenEmbedded()
		{
			string? resourceName = typeof(IconsHelper).Assembly.GetManifestResourceNames()
				.FirstOrDefault(name => name.EndsWith(FontFileName, StringComparison.OrdinalIgnoreCase));
			return resourceName == null ? null : typeof(IconsHelper).Assembly.GetManifestResourceStream(resourceName);
		}

		private static APaint CreateProbePaint(ATypeface typeface, out float em)
		{
			em = 64f;
			var paint = new APaint(Android.Graphics.PaintFlags.AntiAlias) { TextSize = em };
			paint.SetTypeface(typeface);
			return paint;
		}

		private static float MeasureLetters(APaint paint, string name)
		{
			float total = 0;
			foreach (char c in name)
				total += paint.MeasureText(c.ToString());
			return total;
		}

		/// <summary>
		/// A ligature collapses the whole name into one icon glyph. Material Symbols icons all share the same
		/// square advance, so a name is a ligature exactly when the font lays it out with that single advance;
		/// anything else is either the plain letters or a partially substituted string, and is rejected instead
		/// of being drawn as text.
		/// </summary>
		private static bool IsLigatureGlyph(float glyph, float letters, float em)
		{
			if (glyph <= 0 || letters <= 0)
				return false;

			return Math.Abs(glyph - GetIconAdvance(em)) <= em * 0.05f || Math.Abs(glyph - em) <= em * 0.05f;
		}

		/// <summary>Advance of an icon glyph, measured on a name that certainly is one.</summary>
		private static float GetIconAdvance(float em)
		{
			using APaint paint = CreateProbePaint(GetDefaultTypeface(), out _);
			float letters = MeasureLetters(paint, "wifi");
			float glyph = paint.MeasureText("wifi");
			return glyph > 0 && glyph < letters * 0.6f ? glyph : em;
		}

		private static string? ResolveLigature(string name)
		{
			string normalized = NormalizeIconName(name);
			if (normalized.Length == 0)
				return null;

			return LigatureCache.GetOrAdd(normalized, static key =>
			{
				ATypeface typeface = GetDefaultTypeface();
				using APaint paint = CreateProbePaint(typeface, out float em);

				foreach (string candidate in GetLigatureCandidates(key))
				{
					float glyph = paint.MeasureText(candidate);
					if (IsLigatureGlyph(glyph, MeasureLetters(paint, candidate), em))
						return candidate;
				}

				Debug.WriteLine($"[icons] \"{key}\" is not a ligature of {FontFileName}.");
				return null;
			});
		}

		/// <summary>The name itself, then the suffixes the font may add to a plain name.</summary>
		private static IEnumerable<string> GetLigatureCandidates(string name)
		{
			yield return name;
			yield return name + "_outline";
			yield return name + "_alt";
			yield return name + "_border";
		}

		private static string NormalizeIconName(string name)
		{
			if (string.IsNullOrWhiteSpace(name))
				return string.Empty;

			string normalized = name.Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_');
			if (normalized.EndsWith("_dark", StringComparison.Ordinal))
				normalized = normalized[..^"_dark".Length];
			return normalized;
		}

		private static int ToPixels(double sizeInUnits)
		{
			double density = DeviceDisplay.MainDisplayInfo.Density;
			if (density <= 0)
				density = 1;
			return Math.Max(1, (int)Math.Ceiling(sizeInUnits * density));
		}

		private static Color GetResourceColor(string key, Color fallback)
		{
			ResourceDictionary? resources = Application.Current?.Resources;
			if (resources != null && resources.TryGetValue(key, out object? value) && value is Color color)
				return color;

			return fallback;
		}

		/// <summary>Everything a rendered icon depends on; equal requests share one cached image.</summary>
		private readonly record struct IconRequest(string Name, int SizePx, uint Argb, int Weight, int Grade, int OpticalSize, bool Fill)
		{
			public const string DefaultVariationSettings = "'FILL' 0, 'GRAD' 0, 'opsz' 24, 'wght' 400";

			public string VariationSettings =>
				$"'FILL' {(Fill ? 1 : 0)}, 'GRAD' {Grade}, 'opsz' {OpticalSize}, 'wght' {Weight}";
		}

		private static uint ToArgbUint(this Color color) =>
			unchecked(((uint)(byte)Math.Round(color.Alpha * 255) << 24) |
				((uint)(byte)Math.Round(color.Red * 255) << 16) |
				((uint)(byte)Math.Round(color.Green * 255) << 8) |
				(uint)(byte)Math.Round(color.Blue * 255));
	}
}
