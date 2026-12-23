using CommunityToolkit.Maui.Core.Platform;
using CommunityToolkit.Maui.Extensions;
using System.Diagnostics;
using WkcCommunicator.Types;
using WkcCommunicator.Utils.Protocol;

namespace WkcCommunicator.Controls;

public partial class DeleteView : ContentView
{
	private DeleteView()
	{
		InitializeComponent();
	}

	public DeleteView(Page parent)
	{
		InitializeComponent();
		_parentPage = parent;
	}

	public bool Confirmed { get; private set; } = false;
	private Page? _parentPage = null;

	private string? FormatNumber(string? number)
	{
		string result = "";
		if (number == null) return number;
		for (int i = 0; i < number.Length; i++)
			if (char.IsAsciiDigit(number[i]))
				result += number[i];
		return result;
	}

	private async Task Close()
	{
		if(_parentPage != null)
			await App.ClosePopupSafeAsync(_parentPage);
	}

	private async void CancelButton_Clicked(object sender, EventArgs e)
	{
		await Close();
	}

	private async void DeleteButton_Clicked(object sender, EventArgs e)
	{
		Confirmed = true;
		await Close();
	}

	public async Task ShowAsync(WkcDeviceInfo deviceInfo)
	{
		if (_parentPage == null) return;
		await App.ShowCommonPopupAsync(_parentPage, this);
		if (this.Confirmed) await AdapterManager.Current.DeleteDevice(deviceInfo);
	}
}
