using System.Text.Json;
using System.Text.Json.Serialization;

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
					var deserialized = JsonSerializer.Deserialize<AppPreference>(Preferences.Get("AppPreference", "{}"));
					_current = deserialized ?? new AppPreference();
					_current.NormalizeCardElements();
				}

				return _current;
			}
		}

		public void Save()
		{
			if (App.Current as App != null)
				Preferences.Set("AppPreference", JsonSerializer.Serialize(this));
		}

		public DeviceLabelAppearance Appearance { get; set; } = DeviceLabelAppearance.Card;
		public CardTitle CardTitle { get; set; } = CardTitle.DeviceName;

		public List<CardElement> CardElements { get; private set; } = [CardElement.Owner, CardElement.PersonalSignature];

		public CardStyle CardStyle { get; set; } = CardStyle.Half;

		/// <summary>Where the colour scheme comes from; see <see cref="P:WkcCommunicator.Utils.Ui.AppColors.ColorSource"/>.</summary>
		public Utils.Ui.ThemeColorSource ThemeSource { get; set; } = Utils.Ui.ThemeColorSource.Default;

		/// <summary>The colour a seed scheme is generated from, as "#RRGGBB", or empty.</summary>
		public string ThemeSeed { get; set; } = string.Empty;

		/// <summary>
		/// No more than once every minute for every two queries.
		/// </summary>
		public DateTime LastCheckUpdateTime { get; set; } = DateTime.MinValue;

		/// <summary>
		/// Stop automatically checking for new versions for a week.
		/// </summary>
		public DateTime SkipCheckUpdateTime { get; set; } = DateTime.MinValue;

		public string? SkipUpdateVersion { get; set; }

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
