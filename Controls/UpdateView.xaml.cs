using Android.Preferences;
using System.Diagnostics;
using WkcCommunicator.Types;

namespace WkcCommunicator.Controls;

public partial class UpdateView : ContentView
{
	private bool _isShowing = false;
	private Page? _parentPage = null;
	private bool _closed = false;
	private AppPreference Preference { get => AppPreference.Current; }

	public UpdateView()
	{
		InitializeComponent();
	}

	private async Task CloseAsync()
	{
		if (_closed) return;

		_closed = true;
		await App.ClosePopupSafeAsync(_parentPage);
	}

	private async void SkipButton_Clicked(object sender, EventArgs e)
	{
		Preference.SkipUpdateVersion = UpdateChecker.UpdatedVersion;
		Preference.Save();
		await CloseAsync();
    }

	private async void RemindButton_Clicked(object sender, EventArgs e)
	{
		Preference.SkipCheckUpdateTime = DateTime.Now;
		Preference.Save();
		await CloseAsync();
	}

	private async void UpdateButton_Clicked(object sender, EventArgs e)
	{
		try
		{
			Uri uri = new Uri("https://github.com/l-thoms/wkccommunicator/releases/latest");

			var options = new BrowserLaunchOptions()
			{
				LaunchMode = BrowserLaunchMode.External,
			};
			await Browser.Default.OpenAsync(uri, options);
		}
		catch {; }
		await CloseAsync();
	}

	public async Task ShowAsync(Page parent)
	{
		if (_isShowing) return;
		_isShowing = true;
		try
		{
			_parentPage = parent;
			_closed = false;
			VersionLabel.Text = string.Format(AppResources.UpdateView_NewVersionAvailable, UpdateChecker.UpdatedVersion);
			ContentLabel.Text = UpdateChecker.ChangeLog;
			await App.ShowCommonPopupAsync(parent, this);
		}
		finally
		{
			Debug.WriteLine("Show update failed");
			_isShowing = false;
		}
	}
}