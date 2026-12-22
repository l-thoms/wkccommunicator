using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Views;

namespace WkcCommunicator.Controls;

public partial class AppInfoView : ContentView
{
	private bool _isUpdateVisible = false;
	public AppInfoView()
	{
		InitializeComponent();
		this.BindingContext = this;
	}

	private async void ButtonRepo_Clicked(object sender, EventArgs e)
	{
		try
		{
			Uri uri = new Uri("https://github.com/l-thoms/wkccommunicator");

			var options = new BrowserLaunchOptions()
			{
				LaunchMode = BrowserLaunchMode.External,
			};
			await Browser.Default.OpenAsync(uri, options);
		}
		catch {; }
	}

	private Page? FindParentPage(IElement? element)
	{
		if (element == null) return null;
		if (element as Page is { } page)
			return page;
		return FindParentPage(element.Parent);
	}

	private async void ButtonUpdate_Clicked(object sender, EventArgs e)
	{
		if (_isUpdateVisible) return;
		_isUpdateVisible = true;
		await UpdateChecker.CheckAsync(true);
		using var source = new CancellationTokenSource();
		if (UpdateChecker.IsChecked)
		{
			if (UpdateChecker.UpdateAvailable)
			{
				if (FindParentPage(this) is { } parent)
				{
					var updateView = new UpdateView();
					await updateView.ShowAsync(parent);
				}
			}
			else
			{
				//await Toast.Make(AppResources.AppInfoView_Latest).Show(source.Token);
			}
		}
		else
		{
			//await Toast.Make(AppResources.AppInfoView_FailedToGetUpdates).Show(source.Token);
		}
		_isUpdateVisible = false;
	}
}
