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

	public async Task ShowAsync(Page parent)
	{
		if (_isShowing) return;
		_isShowing = true;
		try
		{
			_parentPage = parent;
			await App.ShowCommonPopupAsync(parent, this);
		}
		finally
		{
			_isShowing = false;
		}
	}

	private async void BackButton_Clicked(object sender, EventArgs e)
	{
		await App.ClosePopupSafeAsync(_parentPage);
	}
}