using Android.App;
using CommunityToolkit.Maui.Alerts;
using System.Diagnostics;
using WkcCommunicator.Controls;
using WkcCommunicator.Types;
using WkcCommunicator.Utils.Ui;

namespace WkcCommunicator;

public partial class PreferencePage : ContentPage
{
	private bool Init { get; set; } = true;

	private static readonly CardElement[] CardElementOrder =
	[
		CardElement.DeviceName,
		CardElement.Owner,
		CardElement.Character,
		CardElement.Manufacturer,
		CardElement.PersonalSignature,
	];


	public PreferencePage()
	{
		InitializeComponent();
		LoadPreference();
		Init = false;

		// The back button (and the system back key) close the page through the shell, so the slide of the
		// push is played in reverse instead of the platform transition.
		Shell.SetBackButtonBehavior(this, new BackButtonBehavior
		{
			Command = new Command(async () =>
			{
				await CloseAsync();
			}),
		});
	}
	private static async Task CloseAsync()
	{
		PageNavigator.Close();
	}

	private int GetCheckIndex<T>(T sender, bool isChecked = true, int defaultValue = -1)
	{
		var view = sender as IView;
		if (!isChecked || view == null) return defaultValue;
		var layout = view.Parent as StackBase;
		if (layout == null) return defaultValue;
		int index = -1;
		for (int i = 0; i < layout.Count; i++)
		{
			if (layout[i] is T) index += 1;
			if (layout[i].Equals(sender)) break;
		}
		return index;
	}

	private static T? GetControlFromIndex<T>(StackBase parent, int index) where T : IView
	{
		int searchIndex = -1;
		foreach(var child in parent)
		{
			if (child is T) searchIndex += 1;
			if (index == searchIndex) return (T)child;
		}
		return default;
	}

	private void CheckSave(Action action)
	{
		if (Init) return;

		// The value itself stores and announces the change (see AppPreference): the page only sets it.
		action();
	}

	private void AppearanceChanged(object sender, CheckedChangedEventArgs e) =>
		CheckSave(() => AppPreference.Current.Appearance = (DeviceLabelAppearance)GetCheckIndex(sender as RadioButton, e.Value, (int)AppPreference.Current.Appearance));

	private void CardTitleChanged(object sender, CheckedChangedEventArgs e) =>
		CheckSave(()=> AppPreference.Current.CardTitle = (CardTitle)GetCheckIndex(sender as RadioButton, e.Value, (int)AppPreference.Current.CardTitle));

	private void CardStyleChanged(object sender, CheckedChangedEventArgs e) =>
		CheckSave(() => AppPreference.Current.CardStyle = (CardStyle)GetCheckIndex(sender as RadioButton, e.Value, (int)AppPreference.Current.CardStyle));

	private void CardElementsChanged(object? sender, EventArgs e)
	{
		CheckSave(() =>
		{
			List<CardElement> selected = [.. CardElementsSelector.Selections
				.Where(index => index >= 0 && index < CardElementOrder.Length)
				.Select(index => CardElementOrder[index])];
			var elements = AppPreference.Current.CardElements;

			if (elements.SequenceEqual(selected))
				return;

			elements.Clear();
			foreach (CardElement element in selected)
				elements.Add(element);
		});
	}

	private void LoadPreference()
	{
		/*
		List<RadioButton?> radioButtons = [GetControlFromIndex<RadioButton>(AppearanceLayout, (int)AppPreference.Current.Appearance),
		GetControlFromIndex<RadioButton>(CardTitleLayout, (int)AppPreference.Current.CardTitle),
		GetControlFromIndex<RadioButton>(CardStyleLayout, (int)AppPreference.Current.CardStyle)];
		foreach(var radioButton in radioButtons)
		{
			if (radioButton == null) continue;
			radioButton.IsChecked = true;
		}
		*/

		DeviceAppearanceSwitch.IsToggled = AppPreference.Current.Appearance == DeviceLabelAppearance.Card;
		DeviceAppearanceSwitch.Toggled += (_, e) => 
			AppPreference.Current.Appearance = e.Value ? DeviceLabelAppearance.Card : DeviceLabelAppearance.Classic;

		CardTitleSegmentedControl.AddRange([
			AppResources.DeviceLabel_DeviceName,
			AppResources.DeviceLabel_OwnerCn,
			AppResources.DeviceLabel_Character
		]);

		CardImageStyleSegmentedControl.AddRange([
			AppResources.PreferencePage_Half,
			AppResources.PreferencePage_Full,
			AppResources.PreferencePage_ImageOnly,
			AppResources.PreferencePage_Head
		]);

		CardTitleSegmentedControl.SelectedIndex = (int)AppPreference.Current.CardTitle;
		CardImageStyleSegmentedControl.SelectedIndex = (int)AppPreference.Current.CardStyle;

		CardTitleSegmentedControl.SelectedIndexChanged += (_, _) =>
		{
			AppPreference.Current.CardTitle = (CardTitle)CardTitleSegmentedControl.SelectedIndex;
		};

		CardImageStyleSegmentedControl.SelectedIndexChanged += (_, _) =>
		{
			AppPreference.Current.CardStyle = (CardStyle)CardImageStyleSegmentedControl.SelectedIndex;
		};

		CardElementsSelector.Items =
		[
			AppResources.DeviceLabel_DeviceName,
			AppResources.DeviceLabel_OwnerCn,
			AppResources.DeviceLabel_Character,
			AppResources.DeviceLabel_Manufacturer,
			AppResources.DeviceLabel_PersonalSignature,
		];
		CardElementsSelector.MaxSelections = CardElementsList.MaxCardElements;
		CardElementsSelector.Selections = [.. AppPreference.Current.CardElements
			.Select(element => Array.IndexOf(CardElementOrder, element))
			.Where(index => index >= 0)];

		ThemeSegmentedControl.AddRange([
			AppResources.PreferencePage_FollowSystem,
			AppResources.PreferencePage_Light,
			AppResources.PreferencePage_Dark,
		]);
		ThemeSegmentedControl.SelectedIndex = (int)AppPreference.Current.Theme;
		ThemeSegmentedControl.SelectedIndexChanged += (_, _) =>
		{
			AppPreference.Current.Theme = (AppTheme)ThemeSegmentedControl.SelectedIndex;
			App.Current?.UserAppTheme = AppPreference.Current.Theme;
		};

		ThemeColorSegmentedControl.AddRange([
			AppResources.PreferencePage_DefaultColor,
			AppResources.PreferencePage_FromWallpaper,
			AppResources.PreferencePage_Custom
		]);
		ThemeColorSegmentedControl.SelectedIndex = (int)AppPreference.Current.ThemeSource;
		ColorCustomizationBorder.IsVisible = AppPreference.Current.ThemeSource == ThemeColorSource.Seed;
		ThemeColorSegmentedControl.SelectedIndexChanged += (_, _) =>
		{
			switch (ThemeColorSegmentedControl.SelectedIndex)
			{
				case 0: AppColors.UseDefault(); break;
				case 1: AppColors.UseWallpaper(); break;
				case 2: AppColors.UseSeed(Color.FromUint(AppPreference.Current.ThemeSeed)); break;
			}
			AppPreference.Current.ThemeSource = (ThemeColorSource)ThemeColorSegmentedControl.SelectedIndex;
			ColorCustomizationBorder.IsVisible = AppPreference.Current.ThemeSource == ThemeColorSource.Seed;
		};

		var colorPresets = ColorSpaces.ColorPresets;
		bool presetsContains = false;

		for (int i = 0; i < ColorPresetsGrid.Count; i++)
		{
			if (ColorPresetsGrid[i] is not Border border) continue;
			border.StrokeThickness = 0;
			var button = border.Content as Button;
			button?.BackgroundColor = colorPresets[i];
			if (i < 5)
			{
				if (colorPresets[i].ToUint() == AppPreference.Current.ThemeSeed)
				{
					border.StrokeThickness = 2;
					presetsContains = true;
				}
			}
			else
			{
				if (!presetsContains)
				{
					border.StrokeThickness = 2;
					if (AppPreference.Current.ThemeSeed >> 24 != 0xFF)
						AppPreference.Current.ThemeSeed = colorPresets[i].ToUint();
				}
			}
		}

		SetCustomColorSign();

		FollowDeviceColorSwitch.IsToggled = AppPreference.Current.ThemeFollowDevices;
		FollowDeviceColorSwitch.Toggled += FollowDeviceColorSwitch_Toggled;
	}

	private void FollowDeviceColorSwitch_Toggled(object? sender, ToggledEventArgs e)
	{
		AppPreference.Current.ThemeFollowDevices = e.Value;
		DeviceThemeFollow.Refresh();
	}

	private void SetCustomColorSign()
	{
		var color = Color.FromUint(AppPreference.Current.CustomColorSeed);
		var seedColor = Color.FromUint(AppPreference.Current.ThemeSeed);
		CustomColorButton.BackgroundColor = color;
		CustomColorAddSign.SetValue(TintedImage.TintColorProperty, color.GetLuma() > 0.5 ? Colors.Black : Colors.White);
		ColorWarningBorder.IsVisible = seedColor.GetLuma() is > 0.8f or < 0.2f || seedColor.GetSaturation() < 0.2;
	}

	private void ColorPresetsSelectorButton_Clicked(object sender, EventArgs e)
	{
		if (sender is not Button button ||
			button.Parent is not Border border ||
			border.Parent is not Grid grid) return;

		foreach(var control in grid)
		{
			if (control is Border itemBorder)
			{
				itemBorder.StrokeThickness = 0;
				if (ReferenceEquals(itemBorder, border))
				{
					var selectedColor = ColorSpaces.ColorPresets[grid.IndexOf(border)];
					AppPreference.Current.ThemeSeed = selectedColor.ToUint();
					AppColors.UseSeed(selectedColor);
				}
			}
		}
		border.StrokeThickness = 2;
		ColorWarningBorder.IsVisible = false;
	}

	private async void CustomColorButton_Clicked(object sender, EventArgs e)
	{
		var colorPicker = new ColorPickerView();
		await colorPicker.ShowAsync(this, Color.FromUint(AppPreference.Current.CustomColorSeed));
		if (colorPicker.Color != null)
		{
			CustomColorButton.BackgroundColor = colorPicker.Color;
			AppPreference.Current.ThemeSeed = AppPreference.Current.CustomColorSeed = colorPicker.Color.ToUint();
			AppColors.UseSeed(colorPicker.Color);
			foreach(var control in ColorPresetsGrid)
			{
				if (control is Border border)
					border.StrokeThickness = 0;
			}
			CustomColorBorder.StrokeThickness = 2;
			SetCustomColorSign();
		}
		colorPicker.DisconnectHandlers();
	}

	private void AboutItem_Clicked(object sender, EventArgs e)
	{
		AboutPage aboutPage = new AboutPage();
		PageNavigator.Open(aboutPage);
    }
}
