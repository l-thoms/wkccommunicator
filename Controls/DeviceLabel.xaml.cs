using Android.App;
using CommunityToolkit.Maui.Alerts;
using Microsoft.Maui.Controls;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using WkcCommunicator.Types;
using WkcCommunicator.Utils;
using ABitmap = Android.Graphics.Bitmap;
using ABitmapFactory = Android.Graphics.BitmapFactory;
using ACanvas = Android.Graphics.Canvas;
using APorterDuff = Android.Graphics.PorterDuff;
using APorterDuffColorFilter = Android.Graphics.PorterDuffColorFilter;
using APaint = Android.Graphics.Paint;
using ARect = Android.Graphics.Rect;
using ARectF = Android.Graphics.RectF;
using PlatformCanvas = Microsoft.Maui.Graphics.Platform.PlatformCanvas;

namespace WkcCommunicator.Controls;

public delegate void DeviceSelectedEventHandler(object? sender, DeviceSelectedEventArgs e);

public class DeviceSelectedEventArgs : EventArgs
{
	private DeviceSelectedEventArgs(){ }
	public WkcDeviceInfo? DeviceInfo;
	public DeviceSelectedEventArgs(WkcDeviceInfo? deviceInfo)
	{
		DeviceInfo = deviceInfo;
	}
}

public static class ColorExtensions
{
	public static float GetLuma(this Color color)
	{
		return color.Red * 0.2126f + color.Green * 0.7152f + color.Blue * 0.0722f;
	}
}

public partial class DeviceLabel : ContentView
{
	public static readonly BindableProperty DeviceInfoProperty =
		BindableProperty.Create(nameof(DeviceInfo), typeof(WkcDeviceInfo), typeof(DeviceLabel), null);

	public static readonly BindableProperty IsConnectedProperty =
		BindableProperty.Create(nameof(IsConnected), typeof(bool), typeof(DeviceLabel), false);

	public static readonly BindableProperty IsClassicProperty =
		BindableProperty.Create(nameof(IsClassic), typeof(bool), typeof(DeviceLabel));

	public static readonly BindableProperty IsCardProperty =
		BindableProperty.Create(nameof(IsCard), typeof(bool), typeof(DeviceLabel));

	public event EventHandler? DeviceDelete;
	public event EventHandler? Disconnect;
	public event DeviceSelectedEventHandler? Reauthorize;
	public event DeviceSelectedEventHandler? Selected;
	private bool BypassClick{ get; set; } = false;
	public bool IsSaved { get; set; } = false;

	private ImageSource? _backgroundImage = null;
	private string? _backgroundImageUrl = null;
	private double? _backgroundImageLuma = null;
	private Color _cardColor = Colors.Transparent;
	private readonly CardBackgroundDrawable _backgroundDrawable = new();

	private const float CardShadowRadius = 4f;

	/// <summary>
	/// Draws the shadow silhouette. A canvas drawable has no layout size, so the shadow never changes the
	/// size of the card; the blur is a render effect on the view that hosts it.
	/// </summary>
	/// <summary>Re-renders the shadow as soon as the native content view has been laid out.</summary>
	private sealed class ContentLayoutListener : Java.Lang.Object, Android.Views.View.IOnLayoutChangeListener
	{
		private readonly DeviceLabel _owner;

		public ContentLayoutListener(DeviceLabel owner) => _owner = owner;

		public void OnLayoutChange(Android.Views.View? v, int left, int top, int right, int bottom, int oldLeft, int oldTop, int oldRight, int oldBottom)
		{
			if (right - left == oldRight - oldLeft && bottom - top == oldBottom - oldTop)
				return;
			_owner.RefreshCardShadow();
		}
	}

	private sealed class ShadowDrawable : IDrawable
	{
		public ABitmap? Image { get; set; }

		/// <summary>Device pixel offset of the captured content inside the shadow layer.</summary>
		public float OffsetX { get; set; }

		public float OffsetY { get; set; }

		public void Draw(ICanvas canvas, RectF dirtyRect)
		{
			if (Image is not { } image || image.Width <= 0 || image.Height <= 0)
				return;
			if (CardBackgroundDrawable.FindPlatformCanvas(canvas, out float pixelScale) is not { } nativeCanvas)
				return;

			// The bitmap is the rendering of the content view, so it is drawn one to one (no scaling) at
			// the exact offset the content has inside this layer.
			using var paint = new APaint { FilterBitmap = true };
			using var source = new ARect(0, 0, image.Width, image.Height);
			float x = dirtyRect.X * pixelScale + OffsetX;
			float y = dirtyRect.Y * pixelScale + OffsetY;
			using var destination = new ARectF(x, y, x + image.Width, y + image.Height);
			nativeCanvas.DrawBitmap(image, source, destination, paint);
		}
	}
	private const byte CardShadowAlpha = 230;
	private int _cardShadowGeneration;
	private Color? _cardShadowColor;
	private string? _cardShadowSignature;
	private readonly ShadowDrawable _shadowDrawable = new();
	private ContentLayoutListener? _contentLayoutListener;
	private CardStyle? _cardShadowStyle;

	/// <summary>
	/// Draws the card background image with fill fit mode and the card shadow underneath the colour
	/// gradient. A canvas drawable has no layout size, so neither changes the size of the card.
	///
	/// Both are computed from the layout whenever something changes, so no control has to be
	/// duplicated to render the shadow below the gradient: image, then the blurred silhouette of the
	/// card content (texts, avatar and the status icons), then the gradient, then the real content.
	/// </summary>
	private sealed class CardBackgroundDrawable : IDrawable
	{
		/// <summary>
		/// Fraction of the card width that stays free of the image, so the image starts further right
		/// (the half style) instead of covering the whole card.
		/// </summary>
		public float ImageStart { get; set; }

		public ABitmap? Image { get; set; }

		/// <summary>Blurred silhouette of the card content, already in device pixels.</summary>
		public ABitmap? Shadow { get; set; }

		/// <summary>Position of the shadow bitmap in the device independent units of the drawable.</summary>
		public RectF ShadowBounds { get; set; }

		public void Draw(ICanvas canvas, RectF dirtyRect)
		{
			if (dirtyRect.Width <= 0 || dirtyRect.Height <= 0)
				return;

			Android.Graphics.Canvas? nativeCanvas = FindPlatformCanvas(canvas, out float pixelScale);

			if (Image is { } image && image.Width > 0 && image.Height > 0)
			{
				canvas.SaveState();
				DrawImage(canvas, nativeCanvas, image, dirtyRect, pixelScale);
				canvas.RestoreState();
			}

			// The shadow is not clipped to the image area: it belongs to the whole card content.
			if (Shadow is { } shadow)
				DrawShadow(nativeCanvas, shadow, pixelScale);
		}

		private void DrawImage(ICanvas canvas, Android.Graphics.Canvas? nativeCanvas, ABitmap image, RectF dirtyRect, float pixelScale)
		{
			float start = Math.Clamp(ImageStart, 0f, 0.9f);
			float left = dirtyRect.X + dirtyRect.Width * start;
			float areaWidth = dirtyRect.Width * (1f - start);
			if (areaWidth <= 0)
				return;

			float scale = Math.Max(areaWidth / image.Width, dirtyRect.Height / image.Height);
			float width = image.Width * scale;
			float height = image.Height * scale;
			float x = left + (areaWidth - width) / 2f;
			float y = dirtyRect.Y + (dirtyRect.Height - height) / 2f;

			canvas.ClipRectangle(left, dirtyRect.Y, areaWidth, dirtyRect.Height);

			// The GraphicsView canvas scales bitmaps with nearest neighbour sampling, which makes a
			// scaled card background look blocky; draw it through the native canvas with bitmap
			// filtering (bilinear) enabled instead.
			if (nativeCanvas != null)
			{
				using var paint = new APaint { FilterBitmap = true, AntiAlias = true };
				using var source = new ARect(0, 0, image.Width, image.Height);
				using var destination = new ARectF(x * pixelScale, y * pixelScale, (x + width) * pixelScale, (y + height) * pixelScale);
				nativeCanvas.DrawBitmap(image, source, destination, paint);
			}
		}

		private void DrawShadow(Android.Graphics.Canvas? nativeCanvas, ABitmap shadow, float pixelScale)
		{
			if (nativeCanvas == null || shadow.Width <= 0 || shadow.Height <= 0)
				return;

			using var source = new ARect(0, 0, shadow.Width, shadow.Height);
			using var destination = new ARectF(
				ShadowBounds.X * pixelScale,
				ShadowBounds.Y * pixelScale,
				(ShadowBounds.X + ShadowBounds.Width) * pixelScale,
				(ShadowBounds.Y + ShadowBounds.Height) * pixelScale);
			using var paint = new APaint { FilterBitmap = true };
			nativeCanvas.DrawBitmap(shadow, source, destination, paint);
		}

		/// <summary>
		/// Unwraps the canvas that the drawable receives down to the native Android canvas and returns
		/// the scale factor between its device independent coordinates and device pixels.
		/// </summary>
		internal static Android.Graphics.Canvas? FindPlatformCanvas(ICanvas canvas, out float scale)
		{
			scale = 1f;
			ICanvas? current = canvas;
			while (current != null)
			{
				switch (current)
				{
					case PlatformCanvas platformCanvas:
						return platformCanvas.Canvas;
					case ScalingCanvas scalingCanvas:
						scale *= scalingCanvas.DisplayScale;
						current = scalingCanvas.Wrapped as ICanvas ?? scalingCanvas.ParentCanvas;
						break;
					default:
						return null;
				}
			}
			return null;
		}
	}

	private ImageSource? BackgroundImage
	{
		get => _backgroundImage;
		set
		{
			_backgroundImage = value;
			ApplyCardImage();
		}
	}

	/// <summary>
	/// Loads the background image advertised by the device (through <see cref="ImageResourcesManager"/>,
	/// which also caches it) and applies it to the card.
	/// </summary>
	private async void UpdateBackgroundImage()
	{
		string? url = DeviceInfo?.BackgroundImageUrl;
		if (url == _backgroundImageUrl)
		{
			// Same image as last time, only the rest of the card changed.
			ApplyCardImage();
			return;
		}

		_backgroundImageUrl = url;

		ImageSource? image = null;
		ABitmap? bitmap = null;
		double? luma = null;
		if (!string.IsNullOrWhiteSpace(url))
		{
			var images = ImageResourcesManager.Current;
			image = await images.GetImageAsync(url);
			byte[] hash = ImageResourcesManager.Hash(url);
			bitmap = images.GetCanvasBitmap(hash);
			luma = images.GetImageLuma(url);
		}

		// A newer device info superseded this request while the image was loading.
		if (url != _backgroundImageUrl)
			return;

		_backgroundImageLuma = luma;
		_backgroundDrawable.Image = bitmap;
		BackgroundImage = image;
	}

	/// <summary>
	/// Applies the card style to the background image: half and full keep the card colour as a
	/// gradient over the image, image only hides the colour and picks the font colour from the image
	/// brightness, head shows the image as an avatar next to the texts.
	///
	/// The card background is drawn by a <see cref="GraphicsView"/> (see
	/// <see cref="CardBackgroundDrawable"/>) so the image fills the card without changing its size.
	/// </summary>
	private async void ApplyCardImage()
	{
		var preference = AppPreference.Current;
		bool hasImage = _backgroundImage != null;
		bool usesCardBackground = hasImage && preference.CardStyle is CardStyle.Half or CardStyle.Full or CardStyle.ImageOnly;

		// The half style keeps the left 30% free of the image (the image starts at 30%), the other
		// styles let it cover the whole card.
		_backgroundDrawable.ImageStart = preference.CardStyle == CardStyle.Half ? 0.3f : 0f;

		// Use fill fit mode for all styles.
		CardImage.IsVisible = usesCardBackground;
		CardImage.Invalidate();
		HeadImage.Source = _backgroundImage;

		// If setting null value, hide HeadBorder when using head style.
		HeadBorder.IsVisible = hasImage && preference.CardStyle == CardStyle.Head;

		switch (preference.CardStyle)
		{
			case CardStyle.Half:
				// The image starts horizontally from 30%, and the gradient runs from 30% to 70%,
				// so the texts on the left stay on the solid card colour.
				CardImageOverlay.Background = new LinearGradientBrush(
					new GradientStopCollection
					{
						new GradientStop(_cardColor, 0f),
						new GradientStop(_cardColor, 0.3f),
						new GradientStop(_cardColor.WithAlpha(0f), 0.7f),
					},
					new Point(0, 0.5), new Point(1, 0.5));
				CardImageOverlay.IsVisible = usesCardBackground;
				break;

			case CardStyle.Full:
				// The image fits the card, and the gradient runs horizontally from 0% to 60%.
				CardImageOverlay.Background = new LinearGradientBrush(
					new GradientStopCollection
					{
						new GradientStop(_cardColor, 0f),
						new GradientStop(_cardColor.WithAlpha(0f), 0.6f),
					},
					new Point(0, 0.5), new Point(1, 0.5));
				CardImageOverlay.IsVisible = usesCardBackground;
				break;

			case CardStyle.ImageOnly:
				// Background colour is hidden, and the font colour follows the image brightness.
				CardImageOverlay.IsVisible = false;
				if (usesCardBackground && _backgroundImageLuma is { } luma)
					CardTitleLabel.TextColor = luma > 0.5 ? Colors.Black : Colors.White;
				break;

			case CardStyle.Head:
			default:
				CardImageOverlay.IsVisible = false;
				break;
		}

		// The texts and the status icons follow the same foreground theme, which for the image only
		// style depends on the brightness of the now loaded image.
		UpdateIconTheme(GetCardThemeColor(_cardColor));
		RefreshCardShadow();
		// The native layout of the new style follows this call; rebuild the silhouette right after it.
		Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(32), InvalidateCardShadow);
	}

	/// <summary>
	/// Gives the card content a halo so it stays readable on any background: black text gets a white
	/// shadow, bright text gets a black one. The shadow covers the texts, the avatar and the status
	/// icons of the card.
	///
	/// The silhouette of the card content is a screenshot whose alpha is kept and whose pixels are
	/// painted in the shadow colour. It is drawn by a <see cref="GraphicsView"/>, which has no layout
	/// size, so it can never grow the card; the blur is a render effect on that view. Layer order:
	/// card info, colour gradient, shadow, image.
	///
	/// The silhouette is rendered synchronously from the native view content, so a card that appears or
	/// changes is drawn with its finished shadow in the same frame, without any fade in and without
	/// hiding the card while the shadow is being prepared.
	/// </summary>
	private void RefreshCardShadow()
	{
		if (!UsesCardBackground)
		{
			_cardShadowColor = null;
			_cardShadowSignature = null;
			_shadowDrawable.Image = null;
			CardShadowView.IsVisible = false;
			return;
		}

		Color textColor = CardTitleLabel.TextColor ?? Colors.White;
		bool colorChanged = _cardShadowColor != (textColor.GetLuma() <= 0.5f ? Colors.White : Colors.Black);
		_cardShadowColor = textColor.GetLuma() <= 0.5f ? Colors.White : Colors.Black;
		if (colorChanged)
			_cardShadowSignature = null;   // the silhouette colour changed, it has to be rebuilt

		RenderCardShadowNow();
	}

	/// <summary>
	/// Blurs the shadow layer with the platform blur effect. MAUI's own <c>Image.Shadow</c> is not
	/// rendered on Android (verified: a red silhouette with a shadow produced no glow at all), while the
	/// render effect is a hardware accelerated blur of the view content, so it is cheap enough to apply
	/// on every change.
	/// </summary>
	private void ApplyShadowBlur()
	{
		if (CardShadowView.Handler?.PlatformView is not Android.Views.View view)
			return;
		if (Android.OS.Build.VERSION.SdkInt < Android.OS.BuildVersionCodes.S)
			return;

		float radius = (float)(CardShadowRadius * Microsoft.Maui.Devices.DeviceDisplay.MainDisplayInfo.Density);
		using var blur = Android.Graphics.RenderEffect.CreateBlurEffect(radius, radius, Android.Graphics.Shader.TileMode.Clamp!);
		view.SetRenderEffect(blur);
	}

	/// <summary>
	/// <summary>
	/// Listens for layout changes of the card content and of every child: switching the avatar style moves
	/// the texts without changing the size of the content itself, so the listener has to sit on the
	/// children as well to rebuild the silhouette in the same pass.
	/// </summary>
	private void AttachCardLayoutListeners()
	{
		if (CardContent.Handler?.PlatformView is not Android.Views.View root)
			return;

		_contentLayoutListener ??= new ContentLayoutListener(this);
		Attach(root);

		void Attach(Android.Views.View target)
		{
			target.RemoveOnLayoutChangeListener(_contentLayoutListener);
			target.AddOnLayoutChangeListener(_contentLayoutListener);
			if (target is not Android.Views.ViewGroup group)
				return;
			for (int i = 0; i < group.ChildCount; i++)
			{
				if (group.GetChildAt(i) is { } child)
					Attach(child);
			}
		}
	}
	/// <summary>Forces the next <see cref="RefreshCardShadow"/> to rebuild the silhouette.</summary>
	internal void InvalidateCardShadow()
	{
		_cardShadowSignature = null;
		RefreshCardShadow();
	}

	/// <summary>
	/// Renders the shadow silhouette from the current native content of the card. Everything happens on
	/// the calling (UI) thread: the native views already hold the new texts and icons, so the canvas
	/// layer is complete before the frame that shows them is drawn.
	/// </summary>
	private void RenderCardShadowNow()
	{
		if (_cardShadowColor is not { } shadowColor)
			return;
		if (CardShadowView.Handler == null)
			return;
		if (CardContent.Handler?.PlatformView is not Android.Views.View contentView)
			return;
		if (contentView.Width <= 0 || contentView.Height <= 0)
			return;

		string signature = ComputeCardShadowSignature(contentView.Width, contentView.Height, shadowColor);
		if (signature == _cardShadowSignature)
			return;   // the drawn silhouette still matches the content
		_cardShadowSignature = signature;

		try
		{
			using var capture = ABitmap.CreateBitmap(contentView.Width, contentView.Height, ABitmap.Config.Argb8888!)!;
			using (var captureCanvas = new ACanvas(capture))
				contentView.Draw(captureCanvas);

			// Keep the alpha of the screenshot, paint everything in the shadow colour, nothing else:
			// the blurring is the render effect of the shadow layer.
			var androidColor = Android.Graphics.Color.Argb(255,
				(int)Math.Round(shadowColor.Red * 255), (int)Math.Round(shadowColor.Green * 255), (int)Math.Round(shadowColor.Blue * 255));
			using var silhouette = ABitmap.CreateBitmap(capture.Width, capture.Height, ABitmap.Config.Argb8888!)!;
			using (var canvas = new ACanvas(silhouette))
			using (var paint = new APaint())
			{
				paint.SetColorFilter(new APorterDuffColorFilter(androidColor, APorterDuff.Mode.SrcIn!));
				canvas.DrawBitmap(capture, 0, 0, paint);
			}

			// The layer and the content do not necessarily start at the same pixel: align the silhouette with
			// the content it was captured from.
			if (CardShadowView.Handler?.PlatformView is Android.Views.View shadowView)
			{
				var contentLocation = new int[2];
				var shadowLocation = new int[2];
				contentView.GetLocationOnScreen(contentLocation);
				shadowView.GetLocationOnScreen(shadowLocation);
				_shadowDrawable.OffsetX = contentLocation[0] - shadowLocation[0];
				_shadowDrawable.OffsetY = contentLocation[1] - shadowLocation[1];
			}

			_shadowDrawable.Image?.Dispose();
			_shadowDrawable.Image = silhouette.Copy(ABitmap.Config.Argb8888!, false);
			CardShadowView.Opacity = CardShadowAlpha / 255f;
			CardShadowView.IsVisible = true;
			CardShadowView.Invalidate();
			ApplyShadowBlur();
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"Failed to render the card shadow: {ex.Message}");
		}
	}

	/// <summary>
	/// Cheap fingerprint of everything the shadow silhouette depends on. A matching fingerprint means the
	/// already drawn shadow is still correct, so a state update that does not change the visuals does not
	/// rebuild it.
	/// </summary>
	private bool UsesCardBackground => _backgroundImage != null && AppPreference.Current.CardStyle is CardStyle.Half or CardStyle.Full or CardStyle.ImageOnly;

	private string ComputeCardShadowSignature(int width, int height, Color shadowColor)
	{
		// The silhouette is a rendering of the card content, so it has to be rebuilt whenever anything it
		// contains moves: the texts, their positions (the avatar shifts them in the head style), the icons,
		// the colours and the background image itself.
		var builder = new StringBuilder();
		builder.Append(width).Append('x').Append(height)
			.Append('|').Append(shadowColor.ToHex())
			.Append('|').Append(AppPreference.Current.CardStyle)
			.Append('|').Append(HeadBorder.IsVisible).Append(',').Append(HeadBorder.X).Append(',').Append(HeadBorder.Y)
			.Append('|').Append(DeviceInfo?.BackgroundImageUrl)
			.Append('|').Append(CardTitleLabel.Text).Append('@').Append(CardTitleLabel.X).Append(',').Append(CardTitleLabel.Y).Append(',').Append(CardTitleLabel.Width)
			.Append('|').Append(CardElementsLabel1.Text).Append('@').Append(CardElementsLabel1.X).Append(',').Append(CardElementsLabel1.Y).Append(',').Append(CardElementsLabel1.Width)
			.Append('|').Append(CardElementsLabel2.Text).Append('@').Append(CardElementsLabel2.X).Append(',').Append(CardElementsLabel2.Y).Append(',').Append(CardElementsLabel2.Width)
			.Append('|').Append(CardAddressLabel.Text).Append('@').Append(CardAddressLabel.X).Append(',').Append(CardAddressLabel.Y)
			.Append('|').Append(CardSignalIndicator.Source).Append(',').Append(CardSignalBackground.Source).Append(',').Append(CardChatStatusIndicator.Source)
			.Append('|').Append(CardTitleLabel.FontSize).Append('|').Append(CardTitleLabel.Opacity)
			.Append('|').Append(DeviceInfo?.Signal).Append('|').Append(DeviceInfo?.ChatStatus).Append('|').Append(IsConnected);
		return builder.ToString();
	}

	public WkcDeviceInfo? DeviceInfo
	{
		get => (WkcDeviceInfo)GetValue(DeviceInfoProperty); 
		set
		{
			SetValue(DeviceInfoProperty, value);
			Update();
		}
	}

	public bool IsConnected
	{
		get => (bool)GetValue(IsConnectedProperty);
		set
		{
			SetValue(IsConnectedProperty, value);
			Update();
		}
	}

	public bool IsClassic
	{
		get => (bool)GetValue(IsClassicProperty);
	}

	public bool IsCard
	{
		get => (bool)GetValue(IsCardProperty);
	}

	private void Init(WkcDeviceInfo? info)
	{
		InitializeComponent();
		CardImage.Drawable = _backgroundDrawable;
		CardShadowView.Drawable = _shadowDrawable;
		// The shadow is drawn from the content layout, so it has to follow size changes of the card
		// (window resizes, font scale changes, texts of a different length).
		CardContent.SizeChanged += (_, _) => RefreshCardShadow();
		// The MAUI size is known before the native view is laid out; the layout listener re-renders the
		// shadow on the first native layout pass, so the first frame that shows the card has it.
		CardContent.HandlerChanged += (_, _) => AttachCardLayoutListeners();
		this.DeviceInfo = info;
		Update();
	}

	public DeviceLabel()
	{
		Init(null);
	}

	public DeviceLabel(WkcDeviceInfo? info)
	{
		Init(info);
	}

	string FormatInfo(string? info)
	{
		if (info == null || info == "")
			return ": " + AppResources.DeviceLabel_Unknown;
		return ": " + info;
	}

	private void SetThemeByBackground(Color color, View view, BindableProperty property, object lightValue, object darkValue)
	{
		bool isColorLight = color.GetLuma() > 0.5;
		if (color == Colors.Transparent)
		{
			view.SetAppTheme(property, lightValue, darkValue);
		}
		else
		{
			view.SetValue(property, isColorLight ? lightValue : darkValue);
		}
	}

	public void Update()
	{
		var preference = AppPreference.Current;
		SetValue(IsClassicProperty, preference.Appearance == DeviceLabelAppearance.Classic);
		SetValue(IsCardProperty, preference.Appearance == DeviceLabelAppearance.Card);
		if (DeviceInfo == null) return;
		if (DeviceInfo.Name == null || DeviceInfo.Name == "")
			NameLabel.Text = AppResources.DeviceLabel_UnnamedDevice;
		else NameLabel.Text = DeviceInfo.Name;
		LabelOwner.Text = FormatInfo(DeviceInfo.Owner);
		LabelCharacter.Text = FormatInfo(DeviceInfo.Character);
		LabelManufacturer.Text = FormatInfo(DeviceInfo.Manufacturer);
		LabelModel.Text = FormatInfo(DeviceInfo.Model);

		LabelProtocolVersion.Text = ": " + AppResources.DeviceLabel_Unknown;
		if (DeviceInfo.ProtocolVersion != null)
		{
			LabelProtocolVersion.Text = ": ";
			for (int i = 0; i < DeviceInfo.ProtocolVersion.Length; i++)
				LabelProtocolVersion.Text += $"{(i == 0 ? "" : ".")}{Convert.ToString(DeviceInfo.ProtocolVersion[i])}";
		}

		if (DeviceInfo.Address != null)
		{
			LabelAddress.Text = "";
			for (int i = 0; i < DeviceInfo.Address.Length; i++)
			{
				LabelAddress.Text += DeviceInfo.Address[i].ToString("X2");
				if (i < DeviceInfo.Address.Length - 1)
					LabelAddress.Text += ":";
			}
		}
		else LabelAddress.Text = AppResources.DeviceLabel_Unknown;
		CardAddressLabel.Text = LabelAddress.Text;

		Debug.WriteLine($"Signal: {DeviceInfo.Signal}");

		byte[] calculatedColorBytes = Array.Empty<byte>();
		Color calculatedColor = Colors.Transparent;
		if (DeviceInfo.BackgroundColor == null || DeviceInfo.BackgroundColor.Length < 3)
		{
			if (DeviceInfo.Address != null)
			{
				calculatedColorBytes = SHA256.HashData(DeviceInfo.Address).Take(3).ToArray();
			}
		}
		else
		{
			calculatedColorBytes = DeviceInfo.BackgroundColor.Take(3).ToArray();
		}

		if (calculatedColorBytes.Length >= 3)
		{
			calculatedColor = new Color(calculatedColorBytes[0], calculatedColorBytes[1], calculatedColorBytes[2]);
		}
		CardBorder.BackgroundColor = calculatedColor;

		UpdateIconTheme(GetCardThemeColor(calculatedColor));

		// The card texts and the status icons share the foreground theme: the colour of the card, or
		// the brightness of the background image when the card only shows the image.
		if (AppPreference.Current.CardStyle == CardStyle.ImageOnly && _backgroundImageLuma is { } cardLuma)
			SetThemeByBackground(cardLuma > 0.5 ? Colors.White : Colors.Black, CardTitleLabel, Label.TextColorProperty, Colors.Black, Colors.White);
		else
			SetThemeByBackground(calculatedColor, CardTitleLabel, Label.TextColorProperty, Colors.Black, Colors.White);

		CardTitleLabel.Text = preference.CardTitle switch
		{
			CardTitle.Owner => DeviceInfo.Owner,
			CardTitle.Character => DeviceInfo.Character,
			_ => DeviceInfo.Name
		};
		CardTitleLabel.Opacity = DeviceInfo.Signal < 0 && !IsConnected ? 0.4 : 1;

		var elementsLabel = new Label[] { CardElementsLabel1, CardElementsLabel2 };
		for (int i = 0; i < 2; i++)
		{
			if (i >= preference.CardElements.Count)
			{
				elementsLabel[i].Text = null;
			}
			else
			{
				elementsLabel[i].Text = preference.CardElements[i] switch
				{
					CardElement.DeviceName => DeviceInfo.Name,
					CardElement.Owner => DeviceInfo.Owner,
					CardElement.Character => DeviceInfo.Character,
					CardElement.Manufacturer => DeviceInfo.Manufacturer,
					CardElement.PersonalSignature => DeviceInfo.PersonalSignature,
					_ => null
				};
				elementsLabel[i].MaxLines = preference.CardElements[i] == CardElement.PersonalSignature ? 2 : 1;
			}
			elementsLabel[i].IsVisible = elementsLabel[i].Text != null;
		}

		_cardColor = calculatedColor;
		RefreshCardShadow();
		UpdateBackgroundImage();
	}

	/// <summary>
	/// Foreground theme colour of the card: the card colour, or the background image brightness when
	/// the card only shows the image (the texts and the status icons then follow the image).
	/// </summary>
	private Color GetCardThemeColor(Color calculatedColor)
	{
		if (AppPreference.Current.CardStyle == CardStyle.ImageOnly && _backgroundImageLuma is { } luma)
			return luma > 0.5 ? Colors.White : Colors.Black;
		return calculatedColor;
	}

	/// <summary>Applies the signal and chat status icons for the given card background.</summary>
	private void UpdateIconTheme(Color themeColor)
	{
		if (DeviceInfo == null) return;
		if (IsConnected)
		{
			SignalIndicator.IsVisible = CardSignalIndicator.IsVisible = true;
			SignalIndicator.SetAppTheme(Image.SourceProperty, "check_large.svg", "check_large_dark.svg");
			SignalBackground.SetAppTheme(Image.SourceProperty, "check_large.svg", "check_large_dark.svg");
			SetThemeByBackground(themeColor, CardSignalIndicator, Image.SourceProperty, "check.svg", "check_dark.svg");
			SetThemeByBackground(themeColor, CardSignalBackground, Image.SourceProperty, "check.svg", "check_dark.svg");
		}
		else if (DeviceInfo.Signal < 0)
		{
			SignalIndicator.IsVisible = CardSignalIndicator.IsVisible = false;
			SignalBackground.SetAppTheme(Image.SourceProperty, "signal_disconnected_large.png", "signal_disconnected_large_dark.png");
			SetThemeByBackground(themeColor, CardSignalBackground, Image.SourceProperty, "signal_disconnected.png", "signal_disconnected_dark.png");
		}
		else
		{
			SignalIndicator.IsVisible = CardSignalIndicator.IsVisible = true;
			SignalBackground.SetAppTheme(Image.SourceProperty, "signal_cellular_alt.png", "signal_cellular_alt_dark.png");
			SetThemeByBackground(themeColor, CardSignalBackground, Image.SourceProperty, "signal_cellular_alt.png", "signal_cellular_alt_dark.png");
			if (DeviceInfo.Signal < 10)
			{
				SignalIndicator.Source = CardSignalIndicator.Source = null;
			}
			else if (DeviceInfo.Signal < 25)
			{
				SignalIndicator.SetAppTheme(Image.SourceProperty, "signal_cellular_alt_1.png", "signal_cellular_alt_1_dark.png");
				SetThemeByBackground(themeColor, CardSignalIndicator, Image.SourceProperty, "signal_cellular_alt_1.png", "signal_cellular_alt_1_dark.png");
			}
			else if (DeviceInfo.Signal < 40)
			{
				SignalIndicator.SetAppTheme(Image.SourceProperty, "signal_cellular_alt_2.png", "signal_cellular_alt_2_dark.png");
				SetThemeByBackground(themeColor, CardSignalIndicator, Image.SourceProperty, "signal_cellular_alt_2.png", "signal_cellular_alt_2_dark.png");
			}
			else
			{
				SignalIndicator.SetAppTheme(Image.SourceProperty, "signal_cellular_alt.png", "signal_cellular_alt_dark.png");
				CardSignalIndicator.SetAppTheme(Image.SourceProperty, "signal_cellular_alt.png", "signal_cellular_alt_dark.png");
				SetThemeByBackground(themeColor, CardSignalIndicator, Image.SourceProperty, "signal_cellular_alt.png", "signal_cellular_alt_dark.png");
			}
		}

		CardChatStatusIndicator.Opacity = DeviceInfo.ChatStatus == null || DeviceInfo.ChatStatus == ChatStatus.Disabled ? 0.5 : 1;
		switch (DeviceInfo.ChatStatus)
		{
			case null:
			case ChatStatus.Disabled:
				SetThemeByBackground(themeColor, CardChatStatusIndicator, Image.SourceProperty, "chat_error.png", "chat_error_dark.png");
				break;
			case ChatStatus.Limited:
				SetThemeByBackground(themeColor, CardChatStatusIndicator, Image.SourceProperty, "chat_bubble.png", "chat_bubble_dark.png");
				break;
			case ChatStatus.Open:
				SetThemeByBackground(themeColor, CardChatStatusIndicator, Image.SourceProperty, "chat_ok.png", "chat_ok_dark.png");
				break;
		}
	}

	private Page? GetParentPage()
	{
		Element? parent = this.Parent;
		while (parent != null && parent is not Page)
		{
			parent = parent.Parent;
		}
		return parent as Page;
	}

	private async void TouchBehavior_LongPressCompleted(object sender, CommunityToolkit.Maui.Core.LongPressCompletedEventArgs e)
	{
		BypassClick = true;
		string? action = null;
		var page = this.GetParentPage();
		string cancel = AppResources.DeviceLabel_Cancel;
		string deleteDevice = AppResources.DeviceLabel_DeleteDevice;
		string disconnect = AppResources.DeviceLabel_Disconnect;
		string reauthorize = AppResources.DeviceLabel_Reverify;
		List<string> options = new List<string>();
		if (IsConnected) options.Add(disconnect);
		if (!IsConnected && IsSaved) options.Add(reauthorize);
		if (IsSaved) options.Add(deleteDevice);
		if (page != null && DeviceInfo?.Key != null)
		{
			if (options.Count > 0)
				action = await page.DisplayActionSheetAsync(null, cancel, null, options.ToArray());
			if (IsEnabled)
			{
				if (action == deleteDevice)
					DeviceDelete?.Invoke(this, new EventArgs());
				else if (action == disconnect)
					Disconnect?.Invoke(this, new EventArgs());
				else if (action == reauthorize)
					Reauthorize?.Invoke(this, new DeviceSelectedEventArgs(this.DeviceInfo));
			}
			else
			{
				using var source = new CancellationTokenSource();
				await Toast.Make(AppResources.DeviceLabel_TryAgain).Show(source.Token);
			}
		}
		BypassClick = false;
	}

	private void UnaccentedButton_Clicked(object sender, EventArgs e)
	{
		if (BypassClick || IsConnected) return;
		Selected?.Invoke(this, new DeviceSelectedEventArgs(this.DeviceInfo));
	}
}

