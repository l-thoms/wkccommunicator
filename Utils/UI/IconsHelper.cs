using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// Icons of the app, drawn from the Material Symbols font <b>while building</b> (see tools/IconPack).
	///
	/// Nothing is rendered at run time: the build scans the sources for icon usages and packs one PNG per
	/// name, size, colour and fill into the app, and this helper only maps a request to that resource, for
	/// example <c>icon_wifi_24dp_ff201b17.png</c>. Because the images are ordinary resources the app
	/// resolves them synchronously, so icons are part of the frame that asks for them.
	/// </summary>
	public static class IconsHelper
	{
		/// <summary>Default icon size in device independent units.</summary>
		public const double DefaultSize = 24;

		/// <summary>
		/// Colour used when no tint is given: the on-surface colour of the current theme, so an icon follows
		/// light and dark mode without a second image file.
		/// </summary>
		public static Color ThemeIconColor
		{
			get
			{
				bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
				// Bars use a black icon on the light theme and a white one on the dark theme.
				return dark ? Colors.White : Colors.Black;
			}
		}

		/// <summary>
		/// Returns the icon rendered at build time, or <c>null</c> when the name is empty. The request must
		/// have been generated, which the build does automatically for every usage it finds.
		/// </summary>
		/// <param name="name">Icon name, for example <c>wifi</c> or <c>signal_disconnected</c>.</param>
		/// <param name="size">Icon size in device independent units.</param>
		/// <param name="color">Tint of the glyph, the theme on-surface colour when omitted.</param>
		/// <param name="fill">Filled instead of outlined.</param>
		public static ImageSource? GetIcon(string name, double size = DefaultSize, Color? color = null, bool fill = false)
		{
			if (string.IsNullOrWhiteSpace(name))
				return null;

			return ImageSource.FromFile(GetResourceName(name, size, color ?? ThemeIconColor, fill));
		}

		/// <summary>
		/// The glyph as a white mask, meant to be tinted at run time (see <c>TintedImage</c>): a colour that was
		/// never known while building still draws, and a theme change can be animated by moving the tint.
		/// </summary>
		public static ImageSource? GetBaseIcon(string name, double size = DefaultSize, bool fill = false) =>
			GetIcon(name, size, Colors.White, fill);
		/// <summary>
		/// Name of the packed resource for one request. <c>tools/IconPack</c> builds the same name while
		/// building the app.
		/// </summary>
		public static string GetResourceName(string name, double size, Color color, bool fill)
		{
			int pixelSize = (int)Math.Round(size);
			string suffix = fill ? "_f" : string.Empty;
			return $"icon_{name}_{pixelSize}dp_{ToArgb(color):x8}{suffix}.png";
		}

		/// <summary>Opaque ARGB of a colour, matching the hex that the generator writes into the file name.</summary>
		private static uint ToArgb(Color color) =>
			0xFF000000u |
			(uint)Math.Round(color.Red * 255) << 16 |
			(uint)Math.Round(color.Green * 255) << 8 |
			(uint)Math.Round(color.Blue * 255);

		/// <summary>Reads a colour resource, falling back to a literal colour.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static Color GetResourceColor(string key, Color fallback)
		{
			if (Application.Current?.Resources is { } resources && resources.TryGetValue(key, out object? value))
			{
				if (value is Color color)
					return color;

				if (value is string text && text.Length > 0 && TryParseColor(text, out Color parsed))
					return parsed;
			}

			return fallback;
		}

		private static bool TryParseColor(string text, out Color color)
		{
			color = Colors.Transparent;
			string hex = text.Trim().TrimStart('#');
			if (hex.Length is not (6 or 8) || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value))
				return false;

			color = hex.Length == 8
				? Color.FromRgba((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value)
				: Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
			return true;
		}
	}
}
