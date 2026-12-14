namespace WkcCommunicator.Types
{
	public enum CommandType
	{
		None,
		KeyCode,
		TimeSync, // Deprecated in v0.2+
		ReadShortcutTable,
		ReadShortcutItem,
		WriteShortcut,
		ReadSettingsTable,
		ReadSettingsItem,
		WriteSettings
	}

	public enum TableItemType
	{
		Action,
		Switch,
		Integer,
		Decimal,
		Picker,
		String,
		Unknown
	}

	public enum ChatStatus
	{
		Disabled,
		Limited,
		Open
	}

	public enum KeyType
	{
		None,
		FullAccess,
		ChatOnly
	}

	public enum DeviceLabelAppearance
	{
		Card,
		Classic
	}

	public enum CardTitle
	{
		DeviceName,
		Owner,
		Character
	}

	public enum CardElement
	{
		DeviceName,
		Owner,
		Character,
		Manufacturer,
		PersonalSignature
	}

	public enum CardStyle
	{
		Half,
		Full,
		ImageOnly,
		Head
	}

	public class NonConnectableDeviceInfo
	{
		public byte[]? Address { get; set; }
		public byte[]? MfgData{ get; set; }
	}

	public class TableItem
	{
		public TableItemType Type { get; set; }
		public string? Name { get; set; }
		public string? DisplayName { get; set; }
		public double Min { get; set; }
		public double Max { get; set; }
		public double NumberValue { get; set; }
		public string[]? Options { get; set; }
		public int StringLength { get; set; }
		public string? StringValue { get; set; }
		public bool BoolValue { get; set; }
	}

	public class TableGroup
	{
		public string? Name { get; set; }
		public string? DisplayName { get; set; }
		public TableItem[]? Items { get; set; }
	}

	public enum TableGroupType
	{
		Shortcut,
		Settings
	}

	public enum ThemeColorSource
	{
		Default = 0,
		Wallpaper = 1,
		Seed = 2,
	}
}
