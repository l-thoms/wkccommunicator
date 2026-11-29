using Android.Preferences;
using Newtonsoft.Json;
using Plugin.BLE;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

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

	public class WkcDeviceInfo
	{
		public string? Name { get; set; }
		public byte[]? Address { get; set; }
		public string? Owner { get; set; }
		public string? Character { get; set; }
		public string? Manufacturer { get; set; }
		public byte[]? ProtocolVersion { get; set; }
		public string? Model { get; set; }
		public string? PersonalSignature { get; set; }
		public byte[]? MinimalSupportedVersion { get; set; }
		public byte[]? BackgroundColor { get; set; }
		public string? BackgroundImageUrl { get; set; }
		public int Signal { get; set; } = 0;
		public ChatStatus? ChatStatus { get; set; }
		public byte[]? Key { get; set; }
		public KeyType KeyType{ get; set; }
		public bool Appended { get; set; }

		/// <summary>
		/// True when the device advertises the 128-bit service UUID, which means it speaks protocol 0.3 or
		/// later and serves the 128-bit attribute set. It is stored with the saved device so a reconnect uses
		/// the same set before the next advertisement has been seen.
		/// </summary>
		public bool UsesUuid128 { get; set; }
	}

	public class AppPreference
	{
		private static AppPreference? _current = null;
		public static AppPreference Current
		{
			get
			{
				if (_current == null)
				{
					var deserialized = JsonConvert.DeserializeObject<AppPreference>(Preferences.Get("AppPreference", "{}"));
					if (deserialized != null) _current = deserialized;
					else _current = new AppPreference();
					if (_current.CardElements.Count > 2) _current.CardElements.RemoveRange(2, _current.CardElements.Count - 2);
				}
				return _current;
			}
		}

		public void Save()
		{
			if (App.Current as App != null)
				Preferences.Set("AppPreference", JsonConvert.SerializeObject(this));
		}

		public DeviceLabelAppearance Appearance { get; set; } = DeviceLabelAppearance.Card;
		public CardTitle CardTitle { get; set; } = CardTitle.DeviceName;
		public List<CardElement> CardElements { get; } = [CardElement.Owner, CardElement.PersonalSignature];
		public CardStyle CardStyle { get; set; } = CardStyle.Half;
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

	public class DeviceInfoEventArgs : EventArgs
	{
		public WkcDeviceInfo? DeviceInfo { get; set; }
		public DeviceInfoEventArgs(WkcDeviceInfo? deviceInfo)
		{
			DeviceInfo = deviceInfo;
		}
		private DeviceInfoEventArgs() { }
	}

	public delegate void DeviceInfoEventHandler(object? sender, DeviceInfoEventArgs e);
}
