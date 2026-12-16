using System.Globalization;
using CommunityToolkit.Maui.Alerts;
using WkcCommunicator.Resources;

namespace WkcCommunicator.Controls
{
	/// <summary>
	/// Chooses several items in order. Every item is a row of a two column grid (the indicator, then the name);
	/// tapping an item selects it (the circle is filled with the primary colour and shows its place in the
	/// selection) or removes it from the selection. The selection is kept as the indices of the selected items
	/// in the order they were selected.
	/// </summary>
	public sealed class SequentialSelector : ContentView
	{
		private const double IndicatorSize = 24;
		private const double IndicatorRadius = IndicatorSize / 2;

		/// <summary>Names of the items, top to bottom.</summary>
		public static readonly BindableProperty ItemsProperty = BindableProperty.Create(
			nameof(Items), typeof(IList<string>), typeof(SequentialSelector), null,
			propertyChanged: OnItemsChanged, defaultValueCreator: _ => new List<string>());

		/// <summary>
		/// Indices of the selected items, in the order they were selected (the first selected item is the one
		/// whose indicator shows 1). Two way bindable.
		/// </summary>
		public static readonly BindableProperty SelectionsProperty = BindableProperty.Create(
			nameof(Selections), typeof(IList<int>), typeof(SequentialSelector), null,
			BindingMode.TwoWay, propertyChanged: OnSelectionsChanged, defaultValueCreator: _ => new List<int>());

		/// <summary>
		/// The largest number of selected items. Choosing one more shows a toast and leaves the selection as it
		/// is; a value of zero (or less) means no limit.
		/// </summary>
		public static readonly BindableProperty MaxSelectionsProperty = BindableProperty.Create(
			nameof(MaxSelections), typeof(int), typeof(SequentialSelector), int.MaxValue);

		private readonly Grid _grid = new()
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 12,
			RowSpacing = 0,
		};

		private readonly List<RowParts> _rows = new();

		/// <summary>Raised whenever <see cref="Selections"/> changed (by the user or by a binding).</summary>
		public event EventHandler? SelectionChanged;

		public SequentialSelector()
		{
			Content = _grid;
		}

		public IList<string> Items
		{
			get => (IList<string>)GetValue(ItemsProperty);
			set => SetValue(ItemsProperty, value ?? new List<string>());
		}

		public IList<int> Selections
		{
			get => (IList<int>)GetValue(SelectionsProperty);
			set
			{
				if (value is null)
				{
					SetValue(SelectionsProperty, new List<int>());
					return;
				}

				// The control adds to and removes from the list in place, so keep a mutable list.
				SetValue(SelectionsProperty, value is List<int> ? value : new List<int>(value));
			}
		}

		public int MaxSelections
		{
			get => (int)GetValue(MaxSelectionsProperty);
			set => SetValue(MaxSelectionsProperty, value);
		}

		/// <summary>Rebuilds the rows, for a caller that changed the contents of <see cref="Items"/> in place.</summary>
		public void Refresh() => RebuildItems();

		private static void OnItemsChanged(BindableObject bindable, object oldValue, object newValue) =>
			((SequentialSelector)bindable).RebuildItems();

		private static void OnSelectionsChanged(BindableObject bindable, object oldValue, object newValue)
		{
			var selector = (SequentialSelector)bindable;
			selector.UpdateSelectionVisuals();
			selector.SelectionChanged?.Invoke(selector, EventArgs.Empty);
		}

		private void RebuildItems()
		{
			_grid.Children.Clear();
			_grid.RowDefinitions.Clear();
			_rows.Clear();

			IList<string> items = Items;

			if (items is null)
				return;

			for (int index = 0; index < items.Count; index++)
			{
				_grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
				_rows.Add(CreateRow(index, items[index] ?? string.Empty));
			}

			UpdateSelectionVisuals();
		}

		private RowParts CreateRow(int index, string text)
		{
			Border indicator = new()
			{
				WidthRequest = IndicatorSize,
				HeightRequest = IndicatorSize,
				StrokeThickness = 2,
				BackgroundColor = Colors.Transparent,
				StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = IndicatorRadius },
				HorizontalOptions = LayoutOptions.Center,
				VerticalOptions = LayoutOptions.Center,
				InputTransparent = true,
			};
			indicator.SetDynamicResource(Border.StrokeProperty, "ThemeSurfaceVariant");

			// The number is drawn over the circle (it comes after it in the grid cell).
			Label number = new()
			{
				Text = string.Empty,
				FontSize = 12,
				FontAttributes = FontAttributes.Bold,
				HorizontalOptions = LayoutOptions.Center,
				VerticalOptions = LayoutOptions.Center,
				HorizontalTextAlignment = TextAlignment.Center,
				InputTransparent = true,
				IsVisible = false,
			};
			number.SetDynamicResource(Label.TextColorProperty, "ThemeOnPrimary");

			Label name = new()
			{
				Text = text,
				FontSize = 14,
				VerticalOptions = LayoutOptions.Center,
				HorizontalOptions = LayoutOptions.Start,
				LineBreakMode = LineBreakMode.TailTruncation,
				InputTransparent = true,
			};
			name.SetDynamicResource(Label.TextColorProperty, "ThemeOnSurface");

			// The button covers the whole row (both columns) and is transparent; it is added last so that it
			// lies above the indicator and the name and receives every tap of the row.
			UnaccentedButton button = new()
			{
				Text = string.Empty,
				Opacity = 0,
				BorderWidth = 0,
				Padding = 0,
				HorizontalOptions = LayoutOptions.Fill,
				VerticalOptions = LayoutOptions.Fill,
			};

			int itemIndex = index;
			button.Clicked += (_, _) => OnItemClicked(itemIndex);

			Grid.SetColumn(indicator, 0);
			Grid.SetRow(indicator, index);
			_grid.Children.Add(indicator);

			Grid.SetColumn(number, 0);
			Grid.SetRow(number, index);
			_grid.Children.Add(number);

			Grid.SetColumn(name, 1);
			Grid.SetRow(name, index);
			_grid.Children.Add(name);

			Grid.SetColumn(button, 0);
			Grid.SetColumnSpan(button, 2);
			Grid.SetRow(button, index);
			_grid.Children.Add(button);

			return new RowParts(indicator, number);
		}

		private void UpdateSelectionVisuals()
		{
			Dictionary<int, int> order = new();
			IList<int> selections = Selections ?? Array.Empty<int>();

			for (int position = 0; position < selections.Count; position++)
			{
				int index = selections[position];

				if (index >= 0 && index < _rows.Count && !order.ContainsKey(index))
					order[index] = position + 1;
			}

			for (int index = 0; index < _rows.Count; index++)
			{
				RowParts row = _rows[index];

				if (order.TryGetValue(index, out int number))
				{
					row.Indicator.StrokeThickness = 0;
					row.Indicator.SetDynamicResource(VisualElement.BackgroundColorProperty, "ThemePrimary");
					row.Number.Text = number.ToString(CultureInfo.InvariantCulture);
					row.Number.IsVisible = true;
				}
				else
				{
					row.Indicator.StrokeThickness = 2;
					row.Indicator.BackgroundColor = Colors.Transparent;
					row.Number.Text = string.Empty;
					row.Number.IsVisible = false;
				}
			}
		}

		private void OnItemClicked(int index)
		{
			IList<int> selections = Selections;

			if (selections is null || selections.IsReadOnly)
			{
				selections = selections is null ? new List<int>() : new List<int>(selections);
				SetValue(SelectionsProperty, selections);
			}

			if (selections.Contains(index))
			{
				selections.Remove(index);
				NotifySelectionChanged();
				return;
			}

			int max = MaxSelections;

			if (max > 0 && selections.Count >= max)
			{
				_ = ShowMaxSelectionsToastAsync(max);
				return;
			}

			if (index < 0 || index >= Items.Count)
				return;

			selections.Add(index);
			NotifySelectionChanged();
		}

		private void NotifySelectionChanged()
		{
			UpdateSelectionVisuals();
			OnPropertyChanged(SelectionsProperty.PropertyName);
			SelectionChanged?.Invoke(this, EventArgs.Empty);
		}

		private static async Task ShowMaxSelectionsToastAsync(int max)
		{
			try
			{
				string message = string.Format(
					CultureInfo.CurrentCulture,
					AppResources.SequentialSelector_MaxSelectionsExceed,
					max);

				using CancellationTokenSource source = new();
				await Toast.Make(message).Show(source.Token);
			}
			catch
			{
				// A toast is only a hint; failing to show it must not break the selection.
			}
		}

		private sealed record RowParts(Border Indicator, Label Number);
	}
}
