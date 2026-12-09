using Newtonsoft.Json;

namespace WkcCommunicator.Types
{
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
}