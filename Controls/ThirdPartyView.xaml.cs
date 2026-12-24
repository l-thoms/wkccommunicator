using Kotlin.Jvm;
using WkcCommunicator.Utils.Ui;

namespace WkcCommunicator.Controls;

public partial class ThirdPartyView : ContentView
{
	private bool _isShowing = false;
	private Page? _parentPage = null;

	public ThirdPartyView()
	{
		InitializeComponent();
		SizeChanged += (_, _) => ScheduleScrollHeightUpdate();
		AddItems([
			("Plugin.BLE", "Apache License 2.0", "https://github.com/dotnet-bluetooth-le/dotnet-bluetooth-le"),
			("Material Symbols", "Apache License 2.0", "https://github.com/google/material-design-icons"),
			("CommunityToolkit.Maui", "MIT License", "https://github.com/CommunityToolkit/Maui"),
			("SkiaSharp", "MIT License", "https://github.com/mono/SkiaSharp"),
			("PeachImage", "MIT License", "https://github.com/jhaygood86/PeachImage")
		]);
	}

	private void AddItem((string Name, string License, string Link) item)
	{
		var container = new Grid();
		var borderItems = new Border
		{
			Style = App.Current?.Resources["BorderItems"] as Style
		};
		container.Add(borderItems);

		var contentGrid = new Grid
		{
			ColumnSpacing = 8,
			ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)]
		};
		borderItems.Content = contentGrid;

		var tinted = new TintedImage
		{
			Style = App.Current?.Resources["ImageIconInset"] as Style
		};
		tinted.SetValue(Utils.Ui.IconImage.NameProperty, "grid_view");
		contentGrid.Add(tinted);
		Grid.SetColumn(tinted, 0);

		var innerStack = new VerticalStackLayout
		{
			Spacing = 2
		};
		contentGrid.Add(innerStack);
		Grid.SetColumn(innerStack, 1);

		var itemLabel = new Label
		{
			Text = item.Name,
			Style = App.Current?.Resources["LabelItems"] as Style
		};
		var descriptionLabel = new Label
		{
			Text = item.License,
			Style = App.Current?.Resources["LabelItemsDescription"] as Style
		};
		innerStack.Add(itemLabel);
		innerStack.Add(descriptionLabel);

		var openInNewTinted = new TintedImage
		{
			Style = App.Current?.Resources["ImageIconInset"] as Style
		};
		openInNewTinted.SetValue(Utils.Ui.IconImage.NameProperty, "open_in_new");
		contentGrid.Add(openInNewTinted);
		contentGrid.SetColumn(openInNewTinted, 2);

		var linkButton = new UnaccentedButton
		{
			Style = App.Current?.Resources["ButtonItemsClicker"] as Style
		};
		container.Add(linkButton);
		linkButton.Clicked += (_, _) =>
			App.OpenLink(item.Link);

		ThirdPartyStack.Add(container);
	}

	private void AddItems(IEnumerable<(string, string, string)> items)
	{
		foreach(var item in items)
			AddItem(item);
	}

	private void ScheduleScrollHeightUpdate()
	{
		// The host page's SizeChanged runs before the dialog window has its new frame.
		// Recalculate on the next dispatcher turn, once the new window height is visible.
		if (_isShowing)
			Dispatcher.Dispatch(UpdateScrollHeight);
	}

#if ANDROID
	private void UpdateScrollHeight()
	{
		if (!_isShowing
			|| TitleLabel.Height <= 0 || BackButton.Height <= 0
			|| WkcCommunicator.Platforms.Android.NativePopupDialog.Current?.Dialog?.Window?.DecorView is not { Height: > 0 } decor)
			return;

		double density = Microsoft.Maui.Devices.DeviceDisplay.MainDisplayInfo.Density;
		if (density <= 0)
			return;

		// PopupPresenter's 12dp surface margin and 12dp wrapper padding are on both sides.
		double availableHeight = decor.Height / density - 48;
		double chromeHeight = TitleLabel.Height + BodyGrid.RowSpacing
			+ BackButton.Height + BackButton.Margin.Top + BackButton.Margin.Bottom;
		double maxScrollHeight = Math.Max(0, availableHeight - chromeHeight);

		if (Math.Abs(ThirdPartyScroll.MaximumHeightRequest - maxScrollHeight) > 0.1)
			ThirdPartyScroll.MaximumHeightRequest = maxScrollHeight;
	}
#endif

	public async Task ShowAsync(Page parent)
	{
		if (_isShowing) return;
		_isShowing = true;
		_parentPage = parent;
#if ANDROID
		// The popup's own view keeps its content height when the window shrinks (and is clipped
		// by the window instead of being re-allocated). The page behind it does receive the new
		// window size, so use that as the resize signal and only constrain the middle list.
		parent.SizeChanged += OnParentPageSizeChanged;
#endif
		ScheduleScrollHeightUpdate();
		try
		{
			await App.ShowCommonPopupAsync(parent, this);
		}
		finally
		{
#if ANDROID
			parent.SizeChanged -= OnParentPageSizeChanged;
#endif
			_parentPage = null;
			_isShowing = false;
		}
	}

#if ANDROID
	private void OnParentPageSizeChanged(object? sender, EventArgs e) => ScheduleScrollHeightUpdate();
#endif

	private async void BackButton_Clicked(object sender, EventArgs e)
	{
		await App.ClosePopupSafeAsync(_parentPage);
	}
}
