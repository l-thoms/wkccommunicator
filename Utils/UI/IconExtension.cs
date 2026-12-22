using System.Runtime.CompilerServices;

namespace WkcCommunicator.Utils.Ui
{
	/// <summary>
	/// XAML support for the icons that are rendered at build time: <c>{utils:Icon Name=wifi, Size=24}</c>.
	/// The value is an ordinary image resource, so nothing is rendered while the app runs.
	/// </summary>
	[ContentProperty(nameof(Name))]
	public sealed class IconExtension : IMarkupExtension<ImageSource?>
	{
		/// <summary>Icon name, for example <c>wifi</c>.</summary>
		public string Name { get; set; } = string.Empty;

		/// <summary>Icon size in device independent units.</summary>
		public double Size { get; set; } = IconsHelper.DefaultSize;

		/// <summary>Tint of the glyph; the theme on-surface colour when omitted.</summary>
		public Color? Color { get; set; }

		/// <summary>Filled instead of outlined.</summary>
		public bool Fill { get; set; }

		public ImageSource? ProvideValue(IServiceProvider serviceProvider) =>
			IconsHelper.GetIcon(Name, Size, Color, Fill);

		object? IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
	}

	/// <summary>
	/// Attached properties that turn an <see cref="Image"/> into an icon:
	/// <c>&lt;Image utils:IconImage.Name="wifi" utils:IconImage.Size="24" /&gt;</c>. The icon follows the
	/// app theme, and <see cref="SetName"/> re-applies it, for example when a state changes.
	/// </summary>
	public static class IconImage
	{
		public static readonly BindableProperty NameProperty = BindableProperty.CreateAttached(
			"Name", typeof(string), typeof(IconImage), null, propertyChanged: OnIconPropertyChanged);

		public static readonly BindableProperty SizeProperty = BindableProperty.CreateAttached(
			"Size", typeof(double), typeof(IconImage), IconsHelper.DefaultSize, propertyChanged: OnIconPropertyChanged);

		public static readonly BindableProperty ColorProperty = BindableProperty.CreateAttached(
			"Color", typeof(Color), typeof(IconImage), null, propertyChanged: OnIconPropertyChanged);

		public static readonly BindableProperty FillProperty = BindableProperty.CreateAttached(
			"Fill", typeof(bool), typeof(IconImage), false, propertyChanged: OnIconPropertyChanged);

		// Images that have an icon attached, so a theme change can re-apply it.
		private static readonly ConditionalWeakTable<Image, object> Tracked = new();
		private static bool _themeSubscribed;

		public static string? GetName(BindableObject target) => (string?)target.GetValue(NameProperty);

		public static void SetName(BindableObject target, string? value) => target.SetValue(NameProperty, value);

		public static double GetSize(BindableObject target) => (double)target.GetValue(SizeProperty);

		public static void SetSize(BindableObject target, double value) => target.SetValue(SizeProperty, value);

		public static Color? GetColor(BindableObject target) => (Color?)target.GetValue(ColorProperty);

		public static void SetColor(BindableObject target, Color? value) => target.SetValue(ColorProperty, value);

		public static bool GetFill(BindableObject target) => (bool)target.GetValue(FillProperty);

		public static void SetFill(BindableObject target, bool value) => target.SetValue(FillProperty, value);

		private static void OnIconPropertyChanged(BindableObject bindable, object oldValue, object newValue)
		{
			if (bindable is not Image image)
				return;

			if (!Tracked.TryGetValue(image, out _))
			{
				Tracked.Add(image, image);

				// Every image of every page (the preference page is built again on every opening) passes here:
				// the handler of the application must be added once, not once per image, or a theme change
				// re-applies every icon once for every icon ever created.
				if (!_themeSubscribed && Application.Current is { } application)
				{
					_themeSubscribed = true;
					application.RequestedThemeChanged += OnRequestedThemeChanged;
				}
			}

			Apply(image);
		}

		private static void OnRequestedThemeChanged(object? sender, AppThemeChangedEventArgs e)
		{
			foreach ((Image image, _) in Tracked)
				Apply(image);
		}

		/// <summary>Draws the icon the attached properties describe onto the image.</summary>
		private static void Apply(Image image)
		{
			string? name = GetName(image);
			image.Source = string.IsNullOrWhiteSpace(name)
				? null
				: IconsHelper.GetIcon(name, GetSize(image), GetColor(image), GetFill(image));
		}
	}
}
