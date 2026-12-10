using Android.App;
using CommunityToolkit.Maui.Alerts;
using System.Diagnostics;
using WkcCommunicator.Controls;
using WkcCommunicator.Types;

namespace WkcCommunicator;

public partial class PreferencePage : ContentPage
{
	private bool Init { get; set; } = true;

	public event EventHandler? PreferenceChanged;

	public PreferencePage()
	{
		InitializeComponent();
		LoadPreference();
		Init = false;

		// The back button (and the system back key) close the page through the shell, so the slide of the
		// push is played in reverse instead of the platform transition.
		Shell.SetBackButtonBehavior(this, new BackButtonBehavior
		{
			Command = new Command(async () => await CloseAsync()),
		});
	}
		/// <summary>Hides the tab bar and the rail while the preferences cover the whole screen.</summary>
		protected override void OnAppearing()
		{
			base.OnAppearing();
			if (Shell.Current is AppShell shell)
				shell.HideChromeForFullScreen();

			// The shell lays itself out again after the page appears and can put the tab bar back; it is hidden
			// once more when the layout has settled.
			Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(200), () =>
			{
				if (Shell.Current is AppShell later)
					later.HideChromeForFullScreen();
			});
		}

		/// <summary>Puts the chrome back when the page goes away.</summary>
		protected override void OnDisappearing()
		{
			base.OnDisappearing();
			if (Shell.Current is AppShell shell)
				shell.RestoreChromeAfterFullScreen();
		}


	private static async Task CloseAsync()
	{
		if (Shell.Current is AppShell shell)
			await shell.ClosePreferenceAsync();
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
		action();
		PreferenceChanged?.Invoke(this, new EventArgs());
		AppPreference.Current.Save();
	}

	private void AppearanceChanged(object sender, CheckedChangedEventArgs e) =>
		CheckSave(() => AppPreference.Current.Appearance = (DeviceLabelAppearance)GetCheckIndex(sender as RadioButton, e.Value, (int)AppPreference.Current.Appearance));

	private void CardTitleChanged(object sender, CheckedChangedEventArgs e) =>
		CheckSave(()=> AppPreference.Current.CardTitle = (CardTitle)GetCheckIndex(sender as RadioButton, e.Value, (int)AppPreference.Current.CardTitle));

	private void CardStyleChanged(object sender, CheckedChangedEventArgs e) =>
		CheckSave(() => AppPreference.Current.CardStyle = (CardStyle)GetCheckIndex(sender as RadioButton, e.Value, (int)AppPreference.Current.CardStyle));

	private async void CardElementsChanged(object sender, CheckedChangedEventArgs e) =>
		CheckSave(async () =>
		{
			if (Init) return;
			var checkbox = sender as CheckBoxWithText;
			if (checkbox == null) return;
			var elements = AppPreference.Current.CardElements;
			elements.Distinct();
			CardElement checkIndex = (CardElement)GetCheckIndex(checkbox);
			if (e.Value)
			{
				if (elements.Count < 2)
				{
					if (!elements.Contains(checkIndex)) elements.Add(checkIndex);
				}
				else
				{
					checkbox.IsChecked = false;
					if (elements.Count > 2)
						elements.RemoveRange(2, elements.Count - 2);
					using var source = new CancellationTokenSource();
					await Toast.Make(AppResources.PreferencePage_CardInformationExceed).Show(source.Token);
				}
			}
			else if (elements.Contains(checkIndex)) elements.Remove(checkIndex);
		});

	private void LoadPreference()
	{
		List<RadioButton?> radioButtons = [GetControlFromIndex<RadioButton>(AppearanceLayout, (int)AppPreference.Current.Appearance),
		GetControlFromIndex<RadioButton>(CardTitleLayout, (int)AppPreference.Current.CardTitle),
		GetControlFromIndex<RadioButton>(CardStyleLayout, (int)AppPreference.Current.CardStyle)];
		foreach(var radioButton in radioButtons)
		{
			if (radioButton == null) continue;
			radioButton.IsChecked = true;
		}

		foreach (var element in AppPreference.Current.CardElements)
		{
			GetControlFromIndex<CheckBoxWithText>(CardElementsLayout, (int)element)?.IsChecked = true;
		}
	}

	public void ClearEvents()
	{
		PreferenceChanged = null;
	}
}
