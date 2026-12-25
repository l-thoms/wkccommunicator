using Android.Preferences;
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

	private void UpdateAutoCheckDescription()
	{
		var preference = AppPreference.Current;
		if (preference.AutoCheckUpdate)
		{
			string skipUpdateDescription = string.Empty;
			if (UpdateChecker.CompareAppVersion(preference.SkipUpdateVersion))
				skipUpdateDescription += string.Format(AppResources.AboutPage_VersionSkipped, preference.SkipUpdateVersion);

			var checkSpan = DateTime.Now - preference.SkipCheckUpdateTime;
			if (checkSpan < TimeSpan.FromDays(7))
			{
				skipUpdateDescription += skipUpdateDescription.Length > 0 ? Environment.NewLine : string.Empty;
				skipUpdateDescription += string.Format(AppResources.AboutPage_NextCheckDate, 7 - checkSpan.Days);
			}

			if (skipUpdateDescription.Length > 0)
			{
				AutoCheckForUpdateDescriptionLabel.IsVisible = true;
				AutoCheckForUpdateDescriptionLabel.Text = skipUpdateDescription;
			}
			else AutoCheckForUpdateDescriptionLabel.IsVisible = false;
		}
	}

	private void LoadAbout()
	{
		var preference = AppPreference.Current;

		AutoCheckForUpdateSwitch.IsToggled = preference.AutoCheckUpdate;
		AutoCheckForUpdateSwitch.Toggled += (_, _) =>
		{
			preference.SkipCheckUpdateTime = DateTime.MinValue;
			preference.SkipUpdateVersion = null;
			AutoCheckForUpdateDescriptionLabel.IsVisible = false;
			preference.AutoCheckUpdate = AutoCheckForUpdateSwitch.IsToggled;
		};

		UpdateAutoCheckDescription();

		if (UpdateChecker.CompareAppVersion(UpdateChecker.UpdatedVersion))
			ShowUpdateVersion();
	}

	private void ShowUpdateVersion()
	{
		if (UpdateChecker.UpdatedVersion != null)
		{
			CheckForUpdatesImmediatelyLabel.Text = string.Format(AppResources.UpdateView_NewVersionAvailable, UpdateChecker.UpdatedVersion);
			CheckForUpdatesImmediatelyLabel.IsVisible = true;
		}
		else CheckForUpdatesImmediatelyLabel.IsVisible = false;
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
		using var source = new CancellationTokenSource();
		if (_isUpdateVisible) return;
		_isUpdateVisible = true;

		try
		{
			if (!UpdateChecker.IsChecked && UpdateChecker.CheckWait())
			{
				await Toast.Make(AppResources.AboutPage_PleaseCheckAgainLater).Show(source.Token);
				return;
			}
			await UpdateChecker.CheckAsync(true);
			if (UpdateChecker.IsChecked)
			{
				if (UpdateChecker.UpdateAvailable && UpdateChecker.UpdatedVersion != null)
				{
					if (FindParentPage(this) is { } parent)
					{
						ShowUpdateVersion();
						var updateView = new UpdateView();
						await updateView.ShowAsync(parent);
						UpdateAutoCheckDescription();
					}
				}
				else if (UpdateChecker.UpdatedVersion != null)
				{
					await Toast.Make(AppResources.AboutPage_Latest).Show(source.Token);
				}
				else
				{
					await Toast.Make(AppResources.AboutPage_PleaseCheckAgainLater).Show(source.Token);
				}
			}
			else
			{
				await Toast.Make(AppResources.AboutPage_FailedToGetUpdates).Show(source.Token);
			}
		}
		finally
		{
			_isUpdateVisible = false;
		}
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