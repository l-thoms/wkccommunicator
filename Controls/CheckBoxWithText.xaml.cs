namespace WkcCommunicator.Controls;

public partial class CheckBoxWithText : ContentView
{
	/// <summary>Text shown next to the check box.</summary>
	public static readonly BindableProperty TextProperty =
		BindableProperty.Create(nameof(Text), typeof(string), typeof(CheckBoxWithText), string.Empty);

	/// <summary>
	/// Checked state of the control. Two way bindable: set it from XAML or code, and read it back
	/// after the user tapped the row.
	/// </summary>
	public static readonly BindableProperty IsCheckedProperty =
		BindableProperty.Create(nameof(IsChecked), typeof(bool), typeof(CheckBoxWithText), false,
			BindingMode.TwoWay, propertyChanged: OnIsCheckedChanged);

	/// <summary>Raised whenever the user (or a binding) changes <see cref="IsChecked"/>.</summary>
	public event EventHandler<CheckedChangedEventArgs>? CheckedChanged;

	public string Text
	{
		get => (string)GetValue(TextProperty);
		set => SetValue(TextProperty, value);
	}

	public bool IsChecked
	{
		get => (bool)GetValue(IsCheckedProperty);
		set => SetValue(IsCheckedProperty, value);
	}

	public CheckBoxWithText()
	{
		InitializeComponent();

		// The check box is the source of the user interaction: keep the bindable property in sync
		// with it, and forward the change to whoever bound to this control.
		checkbox.CheckedChanged += Checkbox_CheckedChanged;
	}

	static void OnIsCheckedChanged(BindableObject bindable, object oldValue, object newValue)
	{
		var control = (CheckBoxWithText)bindable;
		var isChecked = (bool)newValue;

		// Writing the same value back would raise CheckedChanged again, so compare first.
		if (control.checkbox.IsChecked != isChecked)
			control.checkbox.IsChecked = isChecked;
	}

	void Checkbox_CheckedChanged(object? sender, CheckedChangedEventArgs e)
	{
		if (IsChecked != e.Value)
			IsChecked = e.Value;

		CheckedChanged?.Invoke(this, e);
	}

	void Button_Clicked(object sender, EventArgs e)
	{
		IsChecked = !IsChecked;
	}
}
