using CommunityToolkit.Maui.Alerts;
using WkcCommunicator.Controls;
using WkcCommunicator.Types;

namespace WkcCommunicator;

public partial class AboutPage : ContentPage
{
	private bool _isUpdateVisible = false;

	public AboutPage()
	{
		InitializeComponent();
		LoadAbout();
	}

	private void LoadAbout()
	{
		var preference = AppPreference.Current;

		AutoCheckForUpdateSwitch.IsToggled = preference.AutoCheckUpdate;
		AutoCheckForUpdateSwitch.Toggled += (_, _) =>
		{
			bool toggled = AutoCheckForUpdateSwitch.IsToggled;
			if (!toggled)
			{
				preference.SkipCheckUpdateTime = DateTime.MinValue;
				preference.SkipUpdateVersion = string.Empty;
				AutoCheckForUpdateDescriptionLabel.IsVisible = false;
			}
			preference.AutoCheckUpdate = toggled;
		};

		string skipUpdateDescription = string.Empty;
		if (UpdateChecker.CompareAppVersion(preference.SkipUpdateVersion))
			skipUpdateDescription += string.Format(AppResources.AboutPage_VersionSkipped, preference.SkipUpdateVersion);

		var checkSpan = DateTime.Now - preference.SkipCheckUpdateTime;
		if (checkSpan < TimeSpan.FromDays(7))
		{
			skipUpdateDescription += skipUpdateDescription.Length > 0 ? Environment.NewLine : string.Empty;
			skipUpdateDescription += string.Format(AppResources.AboutPage_NextCheckDate, checkSpan.Days + 1);
		}

		if (skipUpdateDescription.Length > 0)
		{
			AutoCheckForUpdateDescriptionLabel.IsVisible = true;
			AutoCheckForUpdateDescriptionLabel.Text = skipUpdateDescription;
		}

		if (UpdateChecker.CompareAppVersion(UpdateChecker.UpdatedVersion))
			ShowUpdateVersion();
	}

	private void ShowUpdateVersion()
	{
		CheckForUpdatesImmediatelyLabel.Text = string.Format(AppResources.UpdateView_NewVersionAvailable, UpdateChecker.UpdatedVersion);
		CheckForUpdatesImmediatelyLabel.IsVisible = true;
	}

	private Page? FindParentPage(IElement? element)
	{
		if (element == null) return null;
		if (element as Page is { } page)
			return page;
		return FindParentPage(element.Parent);
	}

	private async void CheckForUpdatesImmediatelyButton_Clicked(object sender, EventArgs e)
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
					ShowUpdateVersion();
					var updateView = new UpdateView();
					await updateView.ShowAsync(parent);
				}
			}
			else
			{
				await Toast.Make(AppResources.AboutPage_Latest).Show(source.Token);
			}
		}
		else
		{
			await Toast.Make(AppResources.AboutPage_FailedToGetUpdates).Show(source.Token);
		}
		_isUpdateVisible = false;
	}

	private async void ThisApplicationLicenseButton_Clicked(object sender, EventArgs e)
	{
		App.OpenLink("https://github.com/l-thoms/wkccommunicator/blob/main/LICENSE");
	}

	private void ProjectRepositoryButton_Clicked(object sender, EventArgs e)
	{
		App.OpenLink("https://github.com/l-thoms/wkccommunicator"); 
	}

	private void DocumentationButton_Clicked(object sender, EventArgs e)
	{
		App.OpenLink("https://github.com/l-thoms/wkc-develop-guide");
	}

	private void ReportButton_Clicked(object sender, EventArgs e)
	{
		App.OpenLink("https://github.com/l-thoms/wkccommunicator/issues");
	}

	private async void ThirdPartyButton_Clicked(object sender, EventArgs e)
	{
		var thirdPartyView = new ThirdPartyView();
		await thirdPartyView.ShowAsync(this);
	}
}