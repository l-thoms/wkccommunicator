using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WkcCommunicator.Utils.Protocol;
using WkcCommunicator.Types;
using Xamarin.Google.Crypto.Tink.Internal;

namespace WkcCommunicator.Controls
{
	internal class TableItemControl : ContentView
	{
		TableItem? Item{ get; set; }
		private AdapterManager Manager { get => AdapterManager.Current; }
		public TableGroupType GroupType{ get; private set; }
		public string? Name { get => Item == null ? null : Item.Name; }
		IView? CurrentControl{ get; set; }
		bool FreezeUpdate{ get; set; }
		bool OnTransmit { get; set; }
		int IntValue { get; set; }
		double DoubleValue{ get; set; }
		ConcurrentQueue<JsonNode?> TransmissionQueue { get; set; } = new ConcurrentQueue<JsonNode?>();

		byte[]? GenerateCommit(JsonNode? data)
		{
			if (Item == null || Item.Name == null) return null;
			JsonObject commandObject = new JsonObject();
			commandObject.Add(Item.Name, data);
			List<byte> optionCommand = new List<byte>();
			optionCommand.Add(Convert.ToByte(GroupType == TableGroupType.Shortcut ? CommandType.WriteShortcut : CommandType.WriteSettings));
			optionCommand.AddRange(Encoding.UTF8.GetBytes(commandObject.ToJsonString()));
			return optionCommand.ToArray();
		}

		async Task Commit(JsonNode? data)
		{
			if (Item == null || Item.Name == null || Manager == null || FreezeUpdate) return;
			if (Manager.ConnectedDevice is not { } currentDevice) return;
			bool isQueued = OnTransmit;
			OnTransmit = true;
			if (isQueued)
			{
				TransmissionQueue.Enqueue(data);
				return;
			}

			await currentDevice.RequestQueue();
			try
			{
				await SendCommitAsync(data);
				while (TransmissionQueue.Count != 0)
				{
					JsonNode? queued = null;
					int count = TransmissionQueue.Count;
					for (int i = 0; i < count; i++)
						TransmissionQueue.TryDequeue(out queued);
					await SendCommitAsync(queued);
				}
			}
			finally
			{
				currentDevice.ReleaseQueue();
				OnTransmit = false;
			}
		}

		/// <summary>
		/// Writes one value. The device answers a write with a status byte, and a write it does not accept is
		/// reported instead of being dropped, so a row that keeps its old value can be diagnosed.
		/// </summary>
		async Task SendCommitAsync(JsonNode? data)
		{
			byte[]? generated = GenerateCommit(data);
			if (generated == null)
				return;

			byte[]? writeResult = await Manager.SendCustomCommandAsync(generated);
			if (writeResult == null || writeResult.Length < 1 || writeResult[0] != 0)
				Debug.WriteLine($"Writing {Item?.Name} failed: {(writeResult == null ? "no response" : Convert.ToHexString(writeResult))}");
		}

		void UpdateActions()
		{
			var actionStackLayout = CurrentControl as HorizontalStackLayout;
			if (Item == null || Item.Options == null || actionStackLayout == null) return;

			// Rebuilding the buttons on every notification would make them flicker; only do it when the
			// options the device reports actually differ from the ones that are shown.
			if (actionStackLayout.Children.Count == Item.Options.Length)
			{
				bool isUnchanged = true;
				for (int i = 0; i < Item.Options.Length; i++)
				{
					if ((actionStackLayout.Children[i] as Button)?.Text == Item.Options[i])
						continue;

					isUnchanged = false;
					break;
				}
				if (isUnchanged) return;
			}

			foreach (var child in actionStackLayout.Children) child.DisconnectHandlers();
			actionStackLayout.Clear();
			for (int i = 0; i < Item.Options.Length; i++)
			{
				Controls.UnaccentedButton optionButton = new UnaccentedButton()
				{
					Text = Item.Options[i],
					MinimumWidthRequest = 60
				};
				int optionIndex = i;
				optionButton.Clicked += async (sender, e) => await Commit(optionIndex);
				actionStackLayout.Add(optionButton);
			}
		}

		/// <summary>
		/// Runs <paramref name="action"/> on the UI thread: item values are read on the Bluetooth thread, and
		/// views may only be touched from the main thread (touching them from the read used to throw, and the
		/// exception was swallowed, so the row kept showing the old value).
		/// </summary>
		private static void RunOnMainThread(Element element, Action action)
		{
			if (Microsoft.Maui.ApplicationModel.MainThread.IsMainThread)
			{
				action();
				return;
			}

			element.Dispatcher.DispatchAsync(action).Wait();
		}

		public TableItemControl(TableItem? item, TableGroupType type)
		{
			if (item == null || item.Name == null) return;
			this.Item = item;
			this.GroupType = type;
			Grid itemGrid = new Grid()
			{
				HorizontalOptions = LayoutOptions.Fill
			};
			Label displayNameLabel = new Label()
			{
				Text = item.DisplayName,
				HorizontalOptions = LayoutOptions.Start,
				VerticalOptions = LayoutOptions.Center,
				FontSize = Convert.ToDouble(new FontSizeConverter().ConvertFromString("Medium")),
				MaxLines = 1,
				MinimumWidthRequest = 150,
			};
			itemGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
			itemGrid.Add(displayNameLabel);
			itemGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
			itemGrid.ColumnSpacing = 12;

			switch (item.Type)
			{
				case TableItemType.Action:
					ScrollView actionScroll = new ScrollView()
					{
						Orientation = ScrollOrientation.Horizontal,
						HorizontalOptions = LayoutOptions.Fill,
						VerticalOptions = LayoutOptions.Center,
					};
					itemGrid.Add(actionScroll);
					itemGrid.SetColumn(actionScroll, 1);
					Grid actionGrid = new Grid()
					{
						HorizontalOptions = LayoutOptions.Fill,
						VerticalOptions = LayoutOptions.Fill,
					};
					actionScroll.Content = actionGrid;
					HorizontalStackLayout actionStackLayout = new HorizontalStackLayout()
					{
						VerticalOptions = LayoutOptions.Center,
						HorizontalOptions = LayoutOptions.End,
						Spacing = 6
					};
					async Task updateStackAlignment(ScrollView scrollView, HorizontalStackLayout stackLayout)
					{
						double viewportWidth = scrollView.Width;
						double contentDesiredWidth = stackLayout.DesiredSize.Width;

						if (viewportWidth <= 0)
							return;

						if (contentDesiredWidth <= viewportWidth)
						{
							stackLayout.HorizontalOptions = LayoutOptions.End;
							scrollView.Orientation = ScrollOrientation.Neither;
							await scrollView.ScrollToAsync(0, 0, false);
						}
						else
						{
							stackLayout.HorizontalOptions = LayoutOptions.Start;
							scrollView.Orientation = ScrollOrientation.Horizontal;
						}
					}
					actionScroll.SizeChanged += async (sender, e) => await updateStackAlignment(actionScroll, actionStackLayout);
					actionStackLayout.SizeChanged += async (sender, e) => await updateStackAlignment(actionScroll, actionStackLayout);
					actionGrid.Add(actionStackLayout);
					CurrentControl = actionStackLayout;
					if (item.Options != null)
						UpdateActions();
					break;
				case TableItemType.Switch:
					Microsoft.Maui.Controls.Switch commandSwitch = new Microsoft.Maui.Controls.Switch();
					commandSwitch.IsToggled = item.BoolValue;
					CurrentControl = commandSwitch;
					itemGrid.Add(commandSwitch);
					itemGrid.SetColumn(commandSwitch, 1);
					commandSwitch.HorizontalOptions = LayoutOptions.End;
					commandSwitch.Toggled += async (sender, e) => await Commit(commandSwitch.IsToggled);
					break;
				case TableItemType.Integer:
				case TableItemType.Decimal:
					Grid numberGrid = new Grid();
					numberGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
					numberGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
					numberGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
					numberGrid.ColumnSpacing = 6;
					Entry numberEntry = new Entry();
					UnaccentedButton numberUpButton = new UnaccentedButton() { Text = "+" };
					UnaccentedButton numberDownButton = new UnaccentedButton() { Text = "-" };
					numberEntry.Keyboard = Keyboard.Numeric;
					DoubleValue = item.NumberValue;
					IntValue = Convert.ToInt32(item.NumberValue);
					numberEntry.Text = item.Type == TableItemType.Decimal ? DoubleValue.ToString() : IntValue.ToString();
					numberUpButton.WidthRequest = 24;
					numberDownButton.WidthRequest = 24;
					numberEntry.VerticalOptions = LayoutOptions.Center;
					numberUpButton.VerticalOptions = LayoutOptions.Center;
					numberDownButton.VerticalOptions = LayoutOptions.Center;
					bool isValueValid = true;
					CurrentControl = numberEntry;
					numberEntry.TextChanged += async (sender, e) =>
					{
						string originalText = numberEntry.Text;
						string formattedText = "";
						bool exceed = true;
						for (int i = 0; i < originalText.Length; i++)
						{
							if (char.IsAsciiDigit(originalText[i]) || originalText[i] == '-' ||
								originalText[i] == '.' && item.Type == TableItemType.Decimal)
								formattedText += originalText[i];
						}
						try
						{
							if (item.Type == TableItemType.Integer)
							{
								IntValue = Convert.ToInt32(formattedText);
								if (IntValue < Convert.ToInt32(item.Min)) IntValue = Convert.ToInt32(item.Min);
								else if (IntValue > Convert.ToInt32(item.Max)) IntValue = Convert.ToInt32(item.Max);
								else exceed = false;
								if (exceed)
									formattedText = IntValue.ToString();
							}
							else
							{
								DoubleValue = Convert.ToDouble(formattedText);
								if (DoubleValue < item.Min) DoubleValue = item.Min;
								else if (DoubleValue > item.Max) DoubleValue = item.Max;
								else exceed = false;
								if (exceed)
									formattedText = DoubleValue.ToString("0.###");
							}
							isValueValid = true;
						}
						catch
						{
							isValueValid = false;
						}
						if (originalText != formattedText)
						{
							numberEntry.Text = formattedText;
							numberEntry.CursorPosition = formattedText.Length;
						}
						if (isValueValid)
							await Commit(item.Type == TableItemType.Integer ? IntValue : DoubleValue);
					};
					numberUpButton.Clicked += (sender, e) =>
					{
						if (item.Type == TableItemType.Integer)
						{
							if (++IntValue > Convert.ToInt32(item.Max)) IntValue = Convert.ToInt32(item.Max);
							numberEntry.Text = IntValue.ToString();
						}
						else
						{
							if (++DoubleValue > item.Max) DoubleValue = item.Max;
							numberEntry.Text = DoubleValue.ToString("0.###");
						}
					};
					numberDownButton.Clicked += (sender, e) =>
					{
						if (item.Type == TableItemType.Integer)
						{
							if (--IntValue < Convert.ToInt32(item.Min)) IntValue = Convert.ToInt32(item.Min);
							numberEntry.Text = IntValue.ToString();
						}
						else
						{
							if (--DoubleValue < item.Min) DoubleValue = item.Min;
							numberEntry.Text = DoubleValue.ToString("0.###");
						}
					};
					numberGrid.Add(numberEntry);
					numberGrid.Add(numberUpButton);
					numberGrid.SetColumn(numberUpButton, 1);
					numberGrid.Add(numberDownButton);
					numberGrid.SetColumn(numberDownButton, 2);
					itemGrid.Add(numberGrid);
					itemGrid.SetColumn(numberGrid, 1);
					break;
				case TableItemType.Picker:
					UnaccentedButton pickerBackground = new UnaccentedButton();
					BorderlessPicker picker = new BorderlessPicker
					{
						Opacity = 0
					};
					pickerBackground.BindingContext = picker;
					pickerBackground.SetBinding(Button.TextProperty, static (Picker p) => p.SelectedItem);
					picker.HorizontalTextAlignment = TextAlignment.Center;
					picker.Margin = 0;
					picker.HeightRequest = 44;

					if (item.Options != null)
						foreach (var option in item.Options)
						{
							picker.Items.Add(option);
						}
					picker.SelectedIndex = Convert.ToInt32(item.NumberValue);
					itemGrid.Add(pickerBackground);
					itemGrid.Add(picker);
					itemGrid.SetColumn(picker, 1);
					itemGrid.SetColumn(pickerBackground, 1);
					picker.VerticalOptions = LayoutOptions.Center;
					picker.HorizontalOptions = LayoutOptions.Fill;
					CurrentControl = picker;
					picker.SelectedIndexChanged += async (sender, e) => await Commit(picker.SelectedIndex);
					break;
				case TableItemType.String:
					Entry entry = new Entry();
					entry.Text = item.StringValue ?? "";
					itemGrid.Add(entry);
					itemGrid.SetColumn(entry, 1);
					entry.VerticalOptions = LayoutOptions.Center;
					entry.HorizontalOptions = LayoutOptions.Fill;
					entry.Margin = new Thickness(0, 0, 2, 0);
					CurrentControl = entry;
					entry.TextChanged += async (_, e) =>
					{
						string formattedText = entry.Text;
						byte[] utf8_char = Encoding.UTF8.GetBytes(formattedText);
						int cp = entry.CursorPosition;
						while (item.StringLength >= 0 && utf8_char.Length > item.StringLength && utf8_char.Length > 0)
						{
							if (cp == 0) cp = 1;
							formattedText = formattedText.Substring(0, cp) + formattedText.Substring(cp + 1, formattedText.Length - cp - 1);
							if (cp > 0)
								entry.CursorPosition = cp - 1;
							utf8_char = Encoding.UTF8.GetBytes(formattedText);
						}
						if (entry.Text != formattedText) entry.Text = formattedText;
						if (entry.CursorPosition != cp)
							entry.CursorPosition = cp;
						await Commit(formattedText);
					};
					break;
			}
			this.Content = itemGrid;
		}

		void ParseItem(string fetch)
		{
			if (Item == null || Item.Name == null || CurrentControl == null) return;
			try
			{
				JsonNode? fetchNode = JsonNode.Parse(fetch);
				if (fetchNode == null) return;
				JsonNode? nameNode = fetchNode["name"];
				if (nameNode == null || nameNode.GetValueKind() != JsonValueKind.String || nameNode.GetValue<string>() != Item.Name) return;
				JsonNode? optionsNode = fetchNode["options"];
				JsonNode? valueNode = fetchNode["value"];
				switch (Item.Type)
				{
					case TableItemType.Action:
						var currentLayout = CurrentControl as HorizontalStackLayout;
						if (currentLayout != null && optionsNode != null && optionsNode.GetValueKind() == JsonValueKind.Array)
						{
							List<string> optionsList = new List<string>();
							var optionsArray = optionsNode.AsArray();
							foreach (var arrayItem in optionsArray)
							{
								string arrayName;
								if (arrayItem == null || arrayItem.GetValueKind() != JsonValueKind.String)
									arrayName = AppResources.Table_UnnamedOption;
								else
									arrayName = arrayItem.GetValue<string>();
								optionsList.Add(arrayName);
							}
							Item.Options = optionsList.ToArray();
							// The buttons are views: the rebuild has to happen on the UI thread.
							RunOnMainThread(currentLayout, UpdateActions);
						}
						break;
					case TableItemType.Switch:
						var currentSwitch = CurrentControl as Microsoft.Maui.Controls.Switch;
						if (currentSwitch != null && valueNode != null && (
							valueNode.GetValueKind() == JsonValueKind.True || valueNode.GetValueKind() == JsonValueKind.False))
						{
							Item.BoolValue = valueNode.GetValue<bool>();
							RunOnMainThread(currentSwitch, () => currentSwitch.IsToggled = Item.BoolValue);
						}
						break;
					case TableItemType.Integer:
					case TableItemType.Decimal:
						var currentNumberEntry = CurrentControl as Entry;
						if (currentNumberEntry != null && valueNode != null && valueNode.GetValueKind() == JsonValueKind.Number)
						{
							Item.NumberValue = valueNode.GetValue<double>();
							DoubleValue = Item.NumberValue;
							IntValue = Convert.ToInt32(Item.NumberValue);
							RunOnMainThread(currentNumberEntry, () =>
							{
								if (Item.Type == TableItemType.Integer)
									currentNumberEntry.Text = IntValue.ToString();
								else
									currentNumberEntry.Text = DoubleValue.ToString("0.###");
							});
						}
						break;
					case TableItemType.Picker:
						var currentPicker = CurrentControl as Picker;
						if (currentPicker != null && valueNode != null && valueNode.GetValueKind() == JsonValueKind.Number)
						{
							Item.NumberValue = valueNode.GetValue<double>();
							RunOnMainThread(currentPicker, () => currentPicker.SelectedIndex = Convert.ToInt32(Item.NumberValue));
						}
						break;
					case TableItemType.String:
						var currentStringEntry = CurrentControl as Entry;
						if (currentStringEntry != null && valueNode != null && valueNode.GetValueKind() == JsonValueKind.String)
						{
							Item.StringValue = valueNode.GetValue<string>();
							RunOnMainThread(currentStringEntry, () => currentStringEntry.Text = Item.StringValue);
						}
						break;
				}
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Updating the item {Item?.Name} failed: {ex}");
			}
		}


		public async Task UpdateAsync()
		{
			if (Item == null || Item.Name == null || Manager == null || Manager.ConnectedDevice == null || Manager.ConnectedDevice is not { } currentDevice) return;
			if (!await currentDevice.RequestQueue()) { Debug.WriteLine($"Reading the item {Item?.Name} is blocked by a pending request"); return; }
			FreezeUpdate = true;
			List<byte> commandList = [(byte)(GroupType == TableGroupType.Shortcut ? CommandType.ReadShortcutItem : CommandType.ReadSettingsItem)];
			byte[] nameByte = Encoding.UTF8.GetBytes(Item.Name);
			commandList.AddRange(nameByte);
			try
			{
				byte[]? result = await Manager.SendCustomCommandAsync(commandList.ToArray());
				if (result == null || result.Length < 1 || result[0] != 0)
					Debug.WriteLine($"The device rejected reading {Item?.Name}: {(result == null ? "null" : Convert.ToHexString(result))}");
				if (result != null && result.Length >= 1 && result[0] == 0)
				{
					byte[]? fetchResult = await Manager.GetCommandOutputAsync();

					if (fetchResult != null)
					{
						string fetchString = Encoding.UTF8.GetString(fetchResult);
						ParseItem(fetchString);
					}
				}
			}
			finally
			{
				currentDevice.ReleaseQueue();
				FreezeUpdate = false;
			}
		}
	}
}
