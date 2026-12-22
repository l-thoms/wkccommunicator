using WkcCommunicator.Utils.Ui;

namespace WkcCommunicator.Controls;

public partial class ColorPickerView : ContentView
{
	private bool _isShowing = false;
	private Page? _parentPage = null;
	private bool _closed = false;
	private bool _freezeSlider = false;
	private bool _freezeEntry = false;
	private bool _cancelled = true;
	private Color? _color;
	public Color? Color
	{
		get => _cancelled ? null : _color; private set
		{
			_color = value;
			if (!_closed)
			ColorViewerBorder.BackgroundColor = _color;
		}
	}

	public ColorPickerView()
	{
		InitializeComponent();
	}

	private async Task CloseAsync()
	{
		if (_closed) return;
		if (_cancelled) _color = null;
		_closed = true;
		await App.ClosePopupSafeAsync(_parentPage);
	}

	private async void CancelButton_Clicked(object sender, EventArgs e)
	{
		await CloseAsync();
	}

	private async void OkButton_Clicked(object sender, EventArgs e)
	{
		_cancelled = false;
		await CloseAsync();
	}

	private void Slider_ValueChanged(object sender, ValueChangedEventArgs e)
	{
		if (sender is Slider slider)
			slider.Value = Convert.ToInt32(slider.Value);
		if (_freezeSlider) return;
		_freezeEntry = true;
		Color = new YuvCorrectedHsl((float)(NormalizeHue(HueSlider.Value) / 360), (float)SaturationSlider.Value / 100, (float)BrightnessSlider.Value / 100).GetColor();
		ColorHexEntry.Text = _color?.ToArgbHex().Trim('#');
		_freezeEntry = false;
	}

	public async Task ShowAsync(Page parent, Color color)
	{
		if (_isShowing) return;
		Color = color;
		_isShowing = true;
		var hsl = color.GetYuvCorrectedHsl();
		try
		{
			_parentPage = parent;
			_closed = false;
			_freezeSlider = _freezeEntry = true;
			HueSlider.Value = NormalizeHue(hsl.Hue * 360);
			SaturationSlider.Value = hsl.Saturation * 100;
			BrightnessSlider.Value = hsl.Brightness * 100;
			ColorHexEntry.Text = color.ToArgbHex().Trim('#');
			_freezeSlider = _freezeEntry = false;
			await App.ShowCommonPopupAsync(parent, this);
		}
		finally
		{
			_isShowing = false;
		}
	}

	private const int HexDigits = 6;

	private void ColorHexEntry_TextChanged(object sender, TextChangedEventArgs e)
	{
		if (_freezeEntry) return;

		string previous = e.OldTextValue ?? string.Empty;
		string raw = e.NewTextValue ?? string.Empty;
		int caret = GetCaretPosition();

		// A colour of six digits is complete: typing or pasting characters after it changes neither the text
		// nor the caret (removing characters is still possible, so the field stays editable).
		if (IsValidHex(previous) && CountHexDigits(raw) > HexDigits)
		{
			SetHexText(previous, CommonPrefixLength(previous, raw));
			return;
		}

		string filtered = FilterHex(raw, caret, out int removedBeforeCaret);
		int newCaret = Math.Clamp(caret - removedBeforeCaret, 0, filtered.Length);

		// A pasted "#RRGGBB" keeps its six digits and drops the '#': only the filtered text is kept, and the
		// caret stays at the same place in that text as it was in the text that was typed or pasted.
		if (filtered != raw)
			SetHexText(filtered, newCaret);

		if (filtered.Length != HexDigits)
			return;

		_freezeSlider = true;
		try
		{
			Color newColor = Color.FromArgb("#" + filtered);
			Color = newColor;

			var hsl = newColor.GetYuvCorrectedHsl();
			HueSlider.Value = NormalizeHue(hsl.Hue * 360);
			SaturationSlider.Value = Convert.ToInt32(hsl.Saturation * 100);
			BrightnessSlider.Value = Convert.ToInt32(hsl.Brightness * 100);
		}
		finally
		{
			_freezeSlider = false;
		}
	}

	private static bool IsValidHex(string text)
	{
		if (text.Length != HexDigits)
			return false;

		foreach (char c in text)
		{
			if (!char.IsAsciiHexDigit(c))
				return false;
		}

		return true;
	}

	private static double NormalizeHue(double hue)
	{
		double normalized = hue % 360;
		return normalized < 0 ? normalized + 360 : normalized;
	}

	private static int CountHexDigits(string text)
	{
		int count = 0;

		foreach (char c in text)
		{
			if (char.IsAsciiHexDigit(c))
				count++;
		}

		return count;
	}

	private static int CommonPrefixLength(string a, string b)
	{
		int length = Math.Min(a.Length, b.Length);
		int index = 0;

		while (index < length && a[index] == b[index])
			index++;

		return index;
	}

	/// <summary>
	/// Keeps at most six hex digits of <paramref name="text"/> and counts the characters that were dropped
	/// before <paramref name="caret"/>, so the caret can stay at the same place in the filtered text.
	/// </summary>
	private static string FilterHex(string text, int caret, out int removedBeforeCaret)
	{
		System.Text.StringBuilder builder = new(HexDigits);
		removedBeforeCaret = 0;
		int limit = Math.Clamp(caret, 0, text.Length);

		for (int i = 0; i < text.Length; i++)
		{
			if (char.IsAsciiHexDigit(text[i]) && builder.Length < HexDigits)
				builder.Append(text[i]);
			else if (i < limit)
				removedBeforeCaret++;
		}

		return builder.ToString();
	}

	private int GetCaretPosition()
	{
#if ANDROID
		if (ColorHexEntry.Handler?.PlatformView is Android.Widget.EditText edit)
			return Math.Clamp(edit.SelectionEnd, 0, edit.Text?.Length ?? 0);
#endif
		return ColorHexEntry.CursorPosition;
	}

	private void SetCaretPosition(int position)
	{
#if ANDROID
		if (ColorHexEntry.Handler?.PlatformView is Android.Widget.EditText edit)
		{
			edit.SetSelection(Math.Clamp(position, 0, edit.Text?.Length ?? 0));
			return;
		}
#endif
		ColorHexEntry.CursorPosition = Math.Clamp(position, 0, ColorHexEntry.Text?.Length ?? 0);
	}

	/// <summary>Replaces the text with the filtered value and puts the caret back where it belongs.</summary>
	private void SetHexText(string text, int caret)
	{
		_freezeEntry = true;
		try
		{
			if (ColorHexEntry.Text != text)
				ColorHexEntry.Text = text;
			SetCaretPosition(caret);
		}
		finally
		{
			_freezeEntry = false;
		}
	}
}
