using System.Diagnostics;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// The colours of the navigation chrome (the bottom tab bar and the rail). The values are read from the
	/// theme resources by default, but they are read through this class so that a different source can
	/// replace them without the shell knowing where a colour comes from: a dynamic colour scheme of the
	/// platform, a theme colour the user picked, or the colour of the device the app is connected to. A
	/// provider (for example one built on Maui.NativeStyles) only has to call <see cref="Set"/> and the
	/// shell repaints itself on <see cref="Changed"/>.
	/// </summary>
	public static class ThemePalette
	{
		/// <summary>Raised when a colour changed, so the chrome can be repainted.</summary>
		public static event EventHandler? Changed;

		private static Color? _tabBarSelected;
		private static Color? _tabBarUnselected;
		private static Color? _tabBarBackground;
		private static Color? _accent;

		/// <summary>
		/// <summary>The colour of the selected tab (its icon and title): the primary of the theme.</summary>
		/// <remarks>The orange of the app icon is the accent; the tab bar was always tinted with the primary.</remarks>
		/// </summary>
		/// <summary>The selected tab: a brown one step darker than the primary the rail uses (#88511D).</summary>
		public static Color TabBarSelected => _tabBarSelected ?? Themed("Primary", "PrimaryDark", new Color(0x88, 0x51, 0x1D));

		/// <summary>The colour of a tab that is not selected.</summary>
		public static Color TabBarUnselected =>
			_tabBarUnselected ?? Themed("OnSurfaceVariantLight", "OnSurfaceVariantDark", new Color(0x4C, 0x45, 0x41));

		/// <summary>The background of the tab bar.</summary>
		public static Color TabBarBackground =>
			_tabBarBackground ?? Themed("SurfaceContainerLight", "SurfaceContainerDark", new Color(0xF7, 0xEC, 0xE5));

		/// <summary>The pill behind the selected tab: the secondary-container role, the one the rail uses.</summary>
		public static Color TabBarIndicator =>
			Themed("SecondaryContainer", "SecondaryContainerDark", new Color(0xFF, 0xDC, 0xC2));

		/// <summary>The surface of the title bars, taken from the resource so a dynamic palette can replace it.</summary>
		public static Color Surface => Themed("SurfaceLight", "SurfaceDark", Colors.Transparent);

		/// <summary>The title of a bar: the on-surface role.</summary>
		public static Color TitleText => Themed("OnSurfaceLight", "OnSurfaceDark", Colors.Black);

		/// <summary>Icons of a bar: black on a light theme, white on a dark one.</summary>
		public static Color ToolbarIcon =>
			Application.Current?.RequestedTheme == AppTheme.Dark ? Colors.White : Colors.Black;

		/// <summary>The accent colour of the app (the tint of the rail and of the pill of a selected tab).</summary>
		public static Color Accent => _accent ?? TabBarSelected;
		/// <summary>
		/// Replaces the colours of the chrome. A <c>null</c> value falls back to the theme resource, so a
		/// provider only has to pass the colours it owns, and passing all <c>null</c> returns to the theme.
		/// </summary>
		public static void Set(Color? selected = null, Color? unselected = null, Color? background = null, Color? accent = null)
		{
			_tabBarSelected = selected;
			_tabBarUnselected = unselected;
			_tabBarBackground = background;
			_accent = accent;
			Changed?.Invoke(null, EventArgs.Empty);
		}

		/// <summary>Paints the chrome with the theme colours again, after a theme change for example.</summary>
		public static void Reset() => Set(null, null, null, null);

		/// <summary>
		/// One of the theme colours, by key, for the theme in use. The value is searched in the merged
		/// dictionaries as well, because the colours live in a dictionary of their own; a key that cannot be
		/// found falls back to <paramref name="fallback"/> instead of a transparent colour, which the tab bar
		/// would show as its own default (the Material purple).
		/// </summary>
		private static Color Themed(string lightKey, string darkKey, Color fallback)
		{
			try
			{
				if (Application.Current?.Resources is { } resources)
				{
					string key = Application.Current.RequestedTheme == AppTheme.Dark ? darkKey : lightKey;
					if (Find(resources, key) is { } color)
						return color;
				}
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Theme colour '{lightKey}' could not be read: {ex.Message}");
			}

			return fallback;
		}

		/// <summary>The colour with <paramref name="key"/>, in the dictionary or in one it merges.</summary>
		private static Color? Find(ResourceDictionary dictionary, string key)
		{
			if (dictionary.TryGetValue(key, out object? value) && value is Color color)
				return color;

			foreach (ResourceDictionary merged in dictionary.MergedDictionaries)
			{
				if (Find(merged, key) is { } found)
					return found;
			}

			return null;
		}
	}
}
