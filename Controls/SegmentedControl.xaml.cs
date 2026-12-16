using System.Collections;
using System.Diagnostics;

namespace WkcCommunicator.Controls;

public partial class SegmentedControl : ContentView, IList<string>
{
	private List<string> _items = new List<string>();
	private readonly Dictionary<ColumnDefinition, double> _progressByColumn = new();
	private readonly Dictionary<ColumnDefinition, object> _tokenByColumn = new();

	public int Count => _items.Count;
	public event EventHandler? SelectedIndexChanged;

	public bool IsReadOnly => false;

	public int SelectedIndex
	{
		get => field;
		set
		{
			if (field != value)
			{
				field = value;
				UpdateControl();
				SelectedIndexChanged?.Invoke(this, new EventArgs());
			}
		}
	}

	public string this[int index] { get => _items[index]; set => _items[index] = value; }

	public SegmentedControl()
	{
		InitializeComponent();

		// The shape follows the height of the control once it is laid out: a corner radius bound to the height of the
		// very border that draws it leaves the control without a size when a parent measures it with a constraint,
		// which is why it disappeared as soon as it was placed inside another border.
		SegmentedBorder.SizeChanged += (_, _) => SetCornerRadius();
		SetCornerRadius();
	}

	/// <summary>Keeps the shape of the control a pill, at whatever height the layout settles.</summary>
	private void SetCornerRadius()
	{
		double height = SegmentedBorder.Height > 0 ? SegmentedBorder.Height : 40;

		if (SegmentedBorder.StrokeShape is Microsoft.Maui.Controls.Shapes.RoundRectangle shape)
			shape.CornerRadius = new CornerRadius(height / 2);
	}

	public int IndexOf(string item) => _items.IndexOf(item);

	private void UpdateControl()
	{
		for(int i = 0; i < SegmentedGrid.Count; i++)
		{
			if (SegmentedGrid[i] is not Grid selectionGrid) continue;
			foreach(var control in selectionGrid)
			{
				if (control is UnaccentedButton tonal)
				{
					tonal.IsVisible = i != SelectedIndex;
				}
				else if (control is Button button)
				{
					button.IsVisible = i == SelectedIndex;
				}
			}
		}
	}

	private Grid CreateItem(string item)
	{
		Grid itemGrid = new Grid() { VerticalOptions = LayoutOptions.Fill };
		Button itemButtonTonal = new UnaccentedButton() { Text = item, VerticalOptions = LayoutOptions.Fill, CornerRadius = 8, Padding = 0 };
		Button itemButtonSelected = new Button { Text = item , VerticalOptions = LayoutOptions.Fill, Padding = 0 };
		itemButtonTonal.MaximumHeightRequest = itemButtonTonal.MinimumHeightRequest;
		itemButtonSelected.MaximumHeightRequest = itemButtonSelected.MinimumHeightRequest;
		itemButtonTonal.LineBreakMode = itemButtonSelected.LineBreakMode = LineBreakMode.TailTruncation;
		itemButtonTonal.SetDynamicResource(BackgroundColorProperty, "ThemeSurfaceContainer");

		itemGrid.Add(itemButtonTonal);
		itemGrid.Add(itemButtonSelected);

		ColumnDefinition? GetColumnDefinition()
		{
			if (itemGrid.Parent is Grid parentGrid)
			{
				int currentIndex = parentGrid.IndexOf(itemGrid);
				return currentIndex < 0 ? null : parentGrid.ColumnDefinitions[currentIndex];
			}
			return null;
		}

		// The pressed item grows a little and squares its corners; the selected one goes from a pill to the same
		// rounded rectangle, so the two shapes meet while the finger is down.
		void Apply(ColumnDefinition definition, double progress)
		{
			definition.Width = new GridLength(1 + 0.2 * progress, GridUnitType.Star);
			itemButtonTonal.CornerRadius = Convert.ToInt32(8 - 4 * progress);

			double height = itemGrid.Height > 0 ? itemGrid.Height : itemButtonSelected.Height;
			double selectedRadius = height > 0 ? height / 2 : 20;
			itemButtonSelected.CornerRadius = Convert.ToInt32(selectedRadius - (selectedRadius - 4) * progress);
		}

		/// <summary>
		/// The animation is stepped by the dispatcher instead of <see cref="Animation.Commit"/>: a committed
		/// animation does not advance in this app, which left the width and the corners untouched while pressed.
		/// </summary>
		void SetAnimation(bool reversed)
		{
			ColumnDefinition? definition = GetColumnDefinition();
			if (definition is null)
				return;

			// A running animation is superseded: its own token is dropped, so its next step stops.
			_tokenByColumn.Remove(definition);

			double start = _progressByColumn.TryGetValue(definition, out double previous) ? previous : (reversed ? 1 : 0);
			double end = reversed ? 0 : 1;

			if (Math.Abs(start - end) < 0.001)
				return;

			// The press is a quick snap, the return is a slower settle (the order the reference applications use).
			int duration = reversed ? 200 : 100;
			object token = new object();
			_tokenByColumn[definition] = token;

			Stopwatch elapsed = Stopwatch.StartNew();

			void Step()
			{
				if (!_tokenByColumn.TryGetValue(definition, out object? current) || !ReferenceEquals(current, token))
					return;

				double time = Math.Clamp(elapsed.Elapsed.TotalMilliseconds / duration, 0, 1);
				double eased = 1 - Math.Pow(1 - time, 3);
				double progress = start + (end - start) * eased;

				Apply(definition, progress);
				_progressByColumn[definition] = progress;

				if (time >= 1)
				{
					_tokenByColumn.Remove(definition);
					return;
				}

				Dispatcher.Dispatch(Step);
			}

			Step();
		}

		void ItemButton_Pressed(object? sender, EventArgs e)
		{
			SetAnimation(false);
		}

		void ItemButton_Clicked(object? sender, EventArgs e)
		{

			if (itemGrid.Parent is Grid parentGrid)
				SelectedIndex = parentGrid.IndexOf(itemGrid);
		}

		void ItemButton_Released(object? sender, EventArgs e)
		{
			SetAnimation(true);
		}

		itemButtonTonal.Pressed += ItemButton_Pressed;
		itemButtonSelected.Pressed += ItemButton_Pressed;
		itemButtonTonal.Clicked += ItemButton_Clicked;
		itemButtonSelected.Clicked += ItemButton_Clicked;
		itemButtonTonal.Released += ItemButton_Released;
		itemButtonSelected.Released += ItemButton_Released;

		itemGrid.SizeChanged += (_, _) =>
		{
			// The width of the segment changes on every frame of the animation, so each layout pass must draw the
			// frame that is running instead of the resting shape: resetting the radius here is what kept the
			// corners round while the button was pressed.
			if (GetColumnDefinition() is not { } settled)
				return;

			if (!_progressByColumn.TryGetValue(settled, out double progress))
			{
				progress = 0;
				_progressByColumn[settled] = progress;
			}

			Apply(settled, progress);
		};

		return itemGrid;
	}

	public void Insert(int index, string item)
	{
		_items.Insert(index, item);
		SegmentedGrid.ColumnDefinitions.Insert(index, new ColumnDefinition(GridLength.Star));
		var created = CreateItem(item);
		SegmentedGrid.Insert(index, created);
		SegmentedGrid.SetColumn(created, index);
		for (int i = index + 1; i < SegmentedGrid.Count; i++)
			SegmentedGrid.SetColumn(SegmentedGrid[i], i);
		UpdateControl();
	}

	public void RemoveAt(int index)
	{
		_items.RemoveAt(index);
		SegmentedGrid[index].DisconnectHandlers();
		SegmentedGrid.RemoveAt(index);
		for (int i = index; i < SegmentedGrid.Count; i++)
		{
			SegmentedGrid.SetColumn(SegmentedGrid[i], i);
		}
		if (index >= SelectedIndex) SelectedIndex -= 1;
	}

	public void Add(string item)
	{
		_items.Add(item);
		SegmentedGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		var created = CreateItem(item);
		SegmentedGrid.Add(created);
		SegmentedGrid.SetColumn(created, _items.Count - 1);
		UpdateControl();
	}

	public void AddRange(IEnumerable<string> items)
	{
		foreach (var item in items)
			Add(item);
	}

	public void Clear()
	{
		_items.Clear();
		_progressByColumn.Clear();
		_tokenByColumn.Clear();
		foreach (var child in SegmentedGrid)
			child.DisconnectHandlers();
		SegmentedGrid.Clear();
		SegmentedGrid.ColumnDefinitions.Clear();
	}

	public bool Contains(string item) => _items.Contains(item);

	public void CopyTo(string[] array, int arrayIndex)
	{
		_items.CopyTo(array, arrayIndex);
	}

	public bool Remove(string item)
	{
		int position = _items.IndexOf(item);
		if (position < 0) return false;
		_items.RemoveAt(position);
		RemoveAt(position);
		return true;
	}

	public IEnumerator<string> GetEnumerator() => _items.GetEnumerator();

	IEnumerator IEnumerable.GetEnumerator()
	{
		return GetEnumerator();
	}
}
