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
		await CloseAsync();
    }

	private async void RemindButton_Clicked(object sender, EventArgs e)
	{
		Preference.SkipCheckUpdateTime = DateTime.Now;
		await CloseAsync();
	}

	private async void UpdateButton_Clicked(object sender, EventArgs e)
	{
		App.OpenLink("https://github.com/l-thoms/wkccommunicator/releases/latest"); 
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
			if (UpdateChecker.ChangeLog is { Length: > 0 })
			{
				ContentLabel.Text = UpdateChecker.ChangeLog;
			}
			else
			{
				ContentLabel.Text = AppResources.UpdateView_FailedToFetchChanglog;
			}
			if (!AppPreference.Current.AutoCheckUpdate)
				RemindButton.IsVisible = SkipButton.IsVisible = false;
			await App.ShowCommonPopupAsync(parent, this);
		}
		finally
		{
			Debug.WriteLine("Show update failed");
			_isShowing = false;
		}
	}
}