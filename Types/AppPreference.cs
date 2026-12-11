using Newtonsoft.Json;

namespace WkcCommunicator.Types
{
	public class AppPreference
	{
		/// <summary>The number of elements the card of a device can show at once.</summary>
		public const int MaxCardElements = 2;

		private static AppPreference? _current = null;

		public static AppPreference Current
		{
			get
			{
				if (_current == null)
				{
					var deserialized = JsonConvert.DeserializeObject<AppPreference>(Preferences.Get("AppPreference", "{}"));
					_current = deserialized ?? new AppPreference();
					_current.NormalizeCardElements();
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

		[JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
		public List<CardElement> CardElements { get; private set; } = [CardElement.Owner, CardElement.PersonalSignature];

		public CardStyle CardStyle { get; set; } = CardStyle.Half;

		/// <summary>Keeps the list usable whatever the stored json holds: never null, no repeats, within the limit.</summary>
		private void NormalizeCardElements()
		{
			List<CardElement> normalized = [];

			foreach (CardElement element in CardElements ?? [])
			{
				if (normalized.Count >= MaxCardElements)
					break;

				if (!normalized.Contains(element))
					normalized.Add(element);
			}

			if (normalized.Count == 0)
				normalized = [CardElement.Owner, CardElement.PersonalSignature];

			CardElements = normalized;
		}
	}
}
