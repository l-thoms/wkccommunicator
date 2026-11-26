using System.Collections.Generic;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Xaml;
using Microsoft.Maui.Graphics;

namespace WkcCommunicator.Utils
{
	/// <summary>
	/// XAML entry point of <see cref="IconsHelper"/>:
	/// <code>
	/// xmlns:utils="clr-namespace:WkcCommunicator.Utils"
	/// &lt;Image Source="{utils:Icon Name=wifi, Size=24}"/&gt;
	/// &lt;Image Source="{utils:Icon Name=battery_5_bar, Size=32, Color=#F3AC70, Fill=True}"/&gt;
	/// </code>
	/// </summary>
	[ContentProperty(nameof(Name))]
	public sealed class IconExtension : IMarkupExtension<ImageSource?>
	{
		/// <summary>Icon name, which is the font ligature (for example <c>wifi</c>).</summary>
		public string Name { get; set; } = string.Empty;

		/// <summary>Icon size in device independent units.</summary>
		public double Size { get; set; } = IconsHelper.DefaultSize;

		/// <summary>Tint of the glyph; the theme on-surface colour when omitted.</summary>
		public Color? Color { get; set; }

		/// <summary>Stroke weight, 100 to 700 (variable font only).</summary>
		public int Weight { get; set; } = 400;

		/// <summary>Emphasis, -25 to 200 (variable font only).</summary>
		public int Grade { get; set; }

		/// <summary>Optical size, 20 to 48 (variable font only).</summary>
		public int OpticalSize { get; set; } = 24;

		/// <summary>Renders the filled variant instead of the outlined one (variable font only).</summary>
		public bool Fill { get; set; }

		public ImageSource? ProvideValue(IServiceProvider serviceProvider) =>
			IconsHelper.GetIcon(Name, Weight, Grade, OpticalSize, Fill, Size, Color);

		object? IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
	}

	/// <summary>
	/// Attached properties that turn an <see cref="Image"/> into an icon view, so a page does not need an
	/// image file per icon and does not need a <c>_dark</c> twin either: the glyph is re-rendered with the
	/// theme colour when light or dark mode changes.
	/// <code>
	/// &lt;Image WidthRequest="24" HeightRequest="24" utils:IconImage.Name="wifi" utils:IconImage.Size="24"/&gt;
	/// </code>
	/// </summary>
	public static class IconImage
	{
		/// <summary>Icon name (the font ligature). Setting it assigns <see cref="Image.Source"/>.</summary>
		public static readonly BindableProperty NameProperty = BindableProperty.CreateAttached(
			"Name", typeof(string), typeof(IconImage), null, propertyChanged: OnIconChanged);

		/// <summary>Icon size in device independent units.</summary>
		public static readonly BindableProperty SizeProperty = BindableProperty.CreateAttached(
			"Size", typeof(double), typeof(IconImage), IconsHelper.DefaultSize, propertyChanged: OnIconChanged);

		/// <summary>Explicit tint; the theme on-surface colour is used when it is not set.</summary>
		public static readonly BindableProperty ColorProperty = BindableProperty.CreateAttached(
			"Color", typeof(Color), typeof(IconImage), null, propertyChanged: OnIconChanged);

		/// <summary>Renders the filled variant instead of the outlined one.</summary>
		public static readonly BindableProperty FillProperty = BindableProperty.CreateAttached(
			"Fill", typeof(bool), typeof(IconImage), false, propertyChanged: OnIconChanged);

		private static readonly List<WeakReference<Image>> TrackedImages = new();
		private static bool _themeHooked;

		public static string? GetName(BindableObject target) => (string?)target.GetValue(NameProperty);

		public static void SetName(BindableObject target, string? value) => target.SetValue(NameProperty, value);

		public static double GetSize(BindableObject target) => (double)target.GetValue(SizeProperty);

		public static void SetSize(BindableObject target, double value) => target.SetValue(SizeProperty, value);

		public static Color? GetColor(BindableObject target) => (Color?)target.GetValue(ColorProperty);

		public static void SetColor(BindableObject target, Color? value) => target.SetValue(ColorProperty, value);

		public static bool GetFill(BindableObject target) => (bool)target.GetValue(FillProperty);

		public static void SetFill(BindableObject target, bool value) => target.SetValue(FillProperty, value);

		private static void OnIconChanged(BindableObject bindable, object oldValue, object newValue)
		{
			if (bindable is not Image image)
				return;

			ApplyIcon(image);
			Track(image);
		}

		private static void ApplyIcon(Image image)
		{
			string? name = GetName(image);
			image.Source = IconsHelper.GetIcon(name ?? string.Empty, size: GetSize(image), color: GetColor(image), fill: GetFill(image));
		}

		private static void Track(Image image)
		{
			TrackedImages.RemoveAll(reference => !reference.TryGetTarget(out _));
			if (!TrackedImages.Exists(reference => reference.TryGetTarget(out Image? tracked) && ReferenceEquals(tracked, image)))
				TrackedImages.Add(new WeakReference<Image>(image));

			if (_themeHooked || Application.Current == null)
				return;

			_themeHooked = true;
			Application.Current.RequestedThemeChanged += (_, _) =>
			{
				TrackedImages.RemoveAll(reference => !reference.TryGetTarget(out _));
				foreach (WeakReference<Image> reference in TrackedImages)
				{
					if (reference.TryGetTarget(out Image? tracked) && GetName(tracked) is { Length: > 0 })
						ApplyIcon(tracked);
				}
			};
		}
	}
}
