using WkcCommunicator.Resources;
using WkcCommunicator.Utils.UI;

namespace WkcCommunicator.Controls
{
	/// <summary>
	/// Material 3 navigation rail: the destinations of the shell as a vertical bar for a wide (landscape)
	/// window, where a bottom tab bar leaves the content almost no height.
	///
	/// The rail only shows the state and raises <see cref="SelectionRequested"/>; switching the shell is up
	/// to <see cref="AppShell"/>, which also keeps <see cref="SelectedIndex"/> in sync with the tabs.
	/// </summary>
	public sealed class NavigationRail : ContentView
	{
		/// <summary>Width of the rail in device independent units (MD3 navigation rail).</summary>
		public const double RailWidth = 80;

		private const double IconSize = 24;
		private const double IndicatorWidth = 56;
		private const double IndicatorHeight = 32;
		private const double ItemHeight = 72;

		private readonly VerticalStackLayout _bar = new()
		{
			Spacing = 0,
			Padding = new Thickness(0, 12),
			HorizontalOptions = LayoutOptions.Fill,
			VerticalOptions = LayoutOptions.Fill,
		};

		private readonly List<RailItem> _items = new();
		private int _selectedIndex = -1;

		/// <summary>Raised with the index of the destination the user tapped.</summary>
		public event EventHandler<int>? SelectionRequested;

		public NavigationRail()
		{
			WidthRequest = RailWidth;
			HorizontalOptions = LayoutOptions.Fill;
			VerticalOptions = LayoutOptions.Fill;
			Content = _bar;

			// The icon names are literals on purpose: the build step that renders the icons finds them in
			// the sources, and it renders every theme colour for a name it knows.
			AddItem(() => AppResources.AppShell_Discovery, (color, fill) => IconsHelper.GetIcon("search", size: 24, color: color, fill: fill));
			AddItem(() => AppResources.AppShell_Chat, (color, fill) => IconsHelper.GetIcon("chat", size: 24, color: color, fill: fill));
			AddItem(() => AppResources.AppShell_MyDevice, (color, fill) => IconsHelper.GetIcon("star", size: 24, color: color, fill: fill));
			AddItem(() => AppResources.AppShell_DeviceSettings, (color, fill) => IconsHelper.GetIcon("settings", size: 24, color: color, fill: fill));

			if (Application.Current is { } application)
				application.RequestedThemeChanged += (_, _) => ApplyTheme();

			ApplySelection();
		}

		/// <summary>Index of the destination the rail draws as selected.</summary>
		public int SelectedIndex
		{
			get => _selectedIndex;
			set
			{
				if (_selectedIndex == value)
					return;

				_selectedIndex = value;
				ApplySelection();
			}
		}

		private void AddItem(Func<string> label, Func<Color, bool, ImageSource?> renderIcon)
		{
			int index = _items.Count;

			Border indicator = new()
			{
				WidthRequest = IndicatorWidth,
				HeightRequest = IndicatorHeight,
				StrokeThickness = 0,
				HorizontalOptions = LayoutOptions.Center,
				StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = IndicatorHeight / 2 },
			};

			Image glyph = new()
			{
				WidthRequest = IconSize,
				HeightRequest = IconSize,
				HorizontalOptions = LayoutOptions.Center,
				VerticalOptions = LayoutOptions.Center,
			};

			// The pill hosts the glyph and the ripple of a tap, so the ripple stays inside the highlighted
			// range exactly like the one of the native tab bar inside its active indicator.
			Grid pill = new()
			{
				InputTransparent = true,
			};
			pill.Add(glyph);
			indicator.Content = pill;

			// The ripple is drawn by the platform (soft edge on Android 12 and later); it lives on the pill
			// so it stays inside the highlighted range.
			pill.HandlerChanged += (_, _) => AttachRipple(pill);

			Label text = new()
			{
				Text = label(),
				FontSize = 12,
				HorizontalTextAlignment = TextAlignment.Center,
				LineBreakMode = LineBreakMode.TailTruncation,
				MaxLines = 1,
			};

			VerticalStackLayout stack = new()
			{
				Spacing = 4,
				VerticalOptions = LayoutOptions.Center,
				HorizontalOptions = LayoutOptions.Fill,
				Padding = new Thickness(0, 6),
			};
			stack.Add(indicator);
			stack.Add(text);

			// The container is the touch target of the whole item.
			Grid container = new()
			{
				HeightRequest = ItemHeight,
				HorizontalOptions = LayoutOptions.Fill,
				IsClippedToBounds = true,
			};
			container.Add(stack);

			SemanticProperties.SetDescription(container, label());
			TapGestureRecognizer tap = new();
			tap.Tapped += (_, args) =>
			{
				PlayRipple(pill, args);
				SelectionRequested?.Invoke(this, index);
			};
			container.GestureRecognizers.Add(tap);

			_bar.Add(container);
			_items.Add(new RailItem(container, indicator, glyph, text, label, renderIcon));
		}

		/// <summary>Gives the pill the platform ripple, which the platform clips to its rounded shape.</summary>
		private static void AttachRipple(Grid pill)
		{
#if ANDROID
			if (pill.Handler?.PlatformView is Android.Views.View view)
				NativeRipple.Attach(view, IndicatorHeight / 2);
#endif
		}

		/// <summary>Runs the platform ripple of the pill at the point that was tapped.</summary>
		private static void PlayRipple(Grid pill, TappedEventArgs args)
		{
#if ANDROID
			if (pill.Handler?.PlatformView is not Android.Views.View view)
				return;

			Microsoft.Maui.Graphics.Point? position = args.GetPosition(pill);
			NativeRipple.Play(
				view,
				position?.X ?? (pill.Width / 2),
				position?.Y ?? (pill.Height / 2));
#endif
		}


		/// <summary>Re-reads the labels, the colours and the icons; the theme or the language changed.</summary>
		public void Refresh()
		{
			foreach (RailItem item in _items)
			{
				item.Text.Text = item.Label();
				SemanticProperties.SetDescription(item.Container, item.Text.Text);
			}

			ApplyTheme();
		}

		private void ApplySelection()
		{
			for (int index = 0; index < _items.Count; index++)
				_items[index].Selected = index == _selectedIndex;

			ApplyTheme();
		}

		/// <summary>
		/// Applies the same colours the native Material 3 bottom tab bar uses: the primary role for the
		/// selected item (icon and label, with the label in bold) and the on-surface-variant role for the
		/// others, on the secondary-container active indicator.
		/// </summary>
		private void ApplyTheme()
		{
			bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
			Color surface = Themed("SurfaceContainer", dark ? "#241F1B" : "#F7ECE5");
			Color selectedIndicator = Themed("SecondaryContainer", dark ? "#5A422E" : "#FFDCC2");
			Color selected = Themed("Primary", dark ? "#FFB77B" : "#88511D");
			Color plain = Themed("OnSurfaceVariant", dark ? "#CFC4BE" : "#4C4541");

			BackgroundColor = surface;
			foreach (RailItem item in _items)
			{
				item.Indicator.BackgroundColor = item.Selected ? selectedIndicator : Colors.Transparent;
				item.Text.TextColor = item.Selected ? selected : plain;
				item.Text.FontAttributes = item.Selected ? FontAttributes.Bold : FontAttributes.None;
				// The indicator carries the selection, so only the icon flips between outlined and filled.
				item.Glyph.Source = item.Render(item.Selected ? selected : plain, item.Selected);
			}
		}

		/// <summary>
		/// Resolves a Material role for the current theme. The dark roles carry a "Dark" suffix; the light
		/// roles either carry "Light" or, for the container roles, no suffix at all.
		/// </summary>
		private static Color Themed(string role, string fallback)
		{
			bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
			Color color = IconsHelper.GetResourceColor(role + (dark ? "Dark" : "Light"), Colors.Transparent);
			if (color == Colors.Transparent && !dark)
				color = IconsHelper.GetResourceColor(role, Colors.Transparent);

			return color == Colors.Transparent ? Color.FromArgb(fallback) : color;
		}

		/// <summary>One destination: the indicator pill, the icon and the label.</summary>
		private sealed class RailItem(
			View container,
			Border indicator,
			Image glyph,
			Label text,
			Func<string> label,
			Func<Color, bool, ImageSource?> render)
		{
			public View Container { get; } = container;

			public Border Indicator { get; } = indicator;

			public Image Glyph { get; } = glyph;

			public Label Text { get; } = text;

			public Func<string> Label { get; } = label;

			public Func<Color, bool, ImageSource?> Render { get; } = render;

			public bool Selected { get; set; }
		}
	}
}
