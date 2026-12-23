using System.Collections;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using WkcCommunicator.Utils.Ui;

namespace WkcCommunicator.Types
{
	public class CardElementsList : IList<CardElement>
	{
		public event EventHandler? ElementChanged;
		/// <summary>The number of elements the card of a device can show at once.</summary>
		public const int MaxCardElements = 2;

		List<CardElement> _elements = new List<CardElement>();

		public CardElement this[int index] { get => _elements[index]; set => _elements[index] = value; }

		public int Count => _elements.Count;

		public bool IsReadOnly => false;

		public void Add(CardElement item)
		{
			if (_elements.Count < 2 && !_elements.Contains(item))
			{
				_elements.Add(item);
				ElementChanged?.Invoke(this, new EventArgs());
			}
		}

		public void Clear()
		{
			_elements.Clear();
			ElementChanged?.Invoke(this, new EventArgs());
		}

		public bool Contains(CardElement item) => _elements.Contains(item);

		public void CopyTo(CardElement[] array, int arrayIndex) => _elements.CopyTo(array, arrayIndex);

		public IEnumerator<CardElement> GetEnumerator() => _elements.GetEnumerator();

		public int IndexOf(CardElement item) => _elements.IndexOf(item);

		public void Insert(int index, CardElement item)
		{
			if (_elements.Count < 2 && !_elements.Contains(item))
			{
				_elements.Insert(index, item);
				ElementChanged?.Invoke(this, new EventArgs());
			}
		}

		public bool Remove(CardElement item)
		{
			if (_elements.Remove(item))
			{
				ElementChanged?.Invoke(this, new EventArgs());
				return true;
			}
			return false;
		}

		public void RemoveAt(int index)
		{
			_elements.RemoveAt(index);
			ElementChanged?.Invoke(this, new EventArgs());
		}

		IEnumerator IEnumerable.GetEnumerator()
		{
			return GetEnumerator();
		}
	}

	/// <summary>The part of the preferences a change belongs to.</summary>
	public enum PreferenceArea
	{
		/// <summary>How a device is drawn in a list (card or classic).</summary>
		Appearance,

		/// <summary>What the title of a card shows.</summary>
		CardTitle,

		/// <summary>How the background of a card is drawn.</summary>
		CardStyle,

		/// <summary>Which elements the card of a device shows.</summary>
		CardElements,

		/// <summary>Where the colours of the app come from.</summary>
		Theme,

		/// <summary>When the app last checked for a new version.</summary>
		Update,
	}

	/// <summary>The arguments of <see cref="AppPreference.Changed"/>.</summary>
	public sealed class PreferenceChangedEventArgs(PreferenceArea area) : EventArgs
	{
		public PreferenceArea Area { get; } = area;
	}

	/// <summary>
	/// The preferences of the app.
	///
	/// Every property writes the store when it is set, and raises <see cref="Changed"/> with the area that changed,
	/// so a page never saves by hand and never forwards an event: the pages read the values and set them, and
	/// everything that has to follow a value listens here.
	/// </summary>
	public class AppPreference
	{
		/// <summary>Raised after a preference was written and stored.</summary>
		public event EventHandler<PreferenceChangedEventArgs>? Changed;

		/// <summary>Raised when the card of a device changed its look.</summary>
		public event EventHandler? CardStyleChanged;

		/// <summary>Raised when the colour scheme changed.</summary>
		public event EventHandler? ThemeChanged;

		/// <summary>Public so the serializer can rebuild the instance of <see cref="Current"/>; it is only created there.</summary>
		public AppPreference()
		{
			_cardElements.ElementChanged += OnCardElementsChanged;
		}

		private CardElementsList _cardElements = [CardElement.Owner, CardElement.PersonalSignature];

		private void OnCardElementsChanged(object? sender, EventArgs e) =>
			Commit(PreferenceArea.CardElements);

		public static AppPreference Current
		{
			get
			{
				if (field == null)
				{
					AppPreference? deserialized = null;
					try
					{
						deserialized = JsonSerializer.Deserialize<AppPreference>(Preferences.Get("AppPreference", "{}"));
					}
					catch (Exception ex)
					{
						Debug.WriteLine($"Failed to deserialize preference, reason: {ex.Message}");
					}
					field = deserialized ?? new AppPreference();
				}

				return field;
			}
		}

		/// <summary>Stores the values. Every setter calls it, so nothing outside this class has to save.</summary>
		private void Save()
		{
			if (App.Current as App != null)
				Preferences.Set("AppPreference", JsonSerializer.Serialize(this));
		}

		/// <summary>Stores the values and announces the area that changed.</summary>
		private void Commit(PreferenceArea area)
		{
			Save();

			Changed?.Invoke(this, new PreferenceChangedEventArgs(area));

			switch (area)
			{
				case PreferenceArea.Appearance:
				case PreferenceArea.CardTitle:
				case PreferenceArea.CardStyle:
				case PreferenceArea.CardElements:
					CardStyleChanged?.Invoke(this, new EventArgs());
					break;

				case PreferenceArea.Theme:
					ThemeChanged?.Invoke(this, new EventArgs());
					break;
			}
		}

		public DeviceLabelAppearance Appearance
		{
			get => field; set
			{
				if (field == value)
					return;

				field = value;
				Commit(PreferenceArea.Appearance);
			}
		} = DeviceLabelAppearance.Card;

		public CardTitle CardTitle
		{
			get => field; set
			{
				if (field == value)
					return;

				field = value;
				Commit(PreferenceArea.CardTitle);
			}
		} = CardTitle.DeviceName;

		[JsonInclude]
		public CardElementsList CardElements
		{
			get => _cardElements;
			private set
			{
				if (ReferenceEquals(_cardElements, value))
					return;

				_cardElements.ElementChanged -= OnCardElementsChanged;
				_cardElements = value ?? [];
				_cardElements.ElementChanged += OnCardElementsChanged;
			}
		}

		public CardStyle CardStyle
		{
			get => field; set
			{
				if (field == value)
					return;

				field = value;
				Commit(PreferenceArea.CardStyle);
			}
		} = CardStyle.Half;

		/// <summary>Where the colour scheme comes from; see <see cref="P:WkcCommunicator.Utils.Ui.AppColors.ColorSource"/>.</summary>
		public ThemeColorSource ThemeSource
		{
			get => field; set
			{
				if (field == value)
					return;

				field = value;
				Commit(PreferenceArea.Theme);
			}
		} = ThemeColorSource.Default;

		/// <summary>The colour a seed scheme is generated from, as opaque ARGB; kept when another source is chosen.</summary>
		public uint ThemeSeed
		{
			get => field; set
			{
				if (field == value)
					return;

				field = value;
				Commit(PreferenceArea.Theme);
			}
		} = ColorSpaces.ColorPresets[0].ToUint();

		public uint CustomColorSeed
		{
			get => field; set
			{
				if (field == value)
					return;

				field = value;
				Save();
			}
		} = ColorSpaces.ColorPresets[5].ToUint();

		public bool ThemeFollowDevices
		{
			get => field; set
			{
				if (field == value) return;
				field = value;
				Commit(PreferenceArea.Theme);
			}
		} = false;

		/// <summary>
		/// No more than once every minute for every two queries.
		/// </summary>
		public DateTime LastCheckUpdateTime { get => field; set
			{
				if (field == value)
					return;

				field = value;
				Commit(PreferenceArea.Update);
			}
		} = DateTime.MinValue;

		/// <summary>
		/// Stop automatically checking for new versions for a week.
		/// </summary>
		public DateTime SkipCheckUpdateTime { get => field; set
			{
				if (field == value)
					return;

				field = value;
				Commit(PreferenceArea.Update);
			}
		} = DateTime.MinValue;

		public bool AutoCheckUpdate
		{
			get => field; set
			{
				if (field == value) return;

				field = value;
				Commit(PreferenceArea.Update);
			}
		} = true;

		public string? SkipUpdateVersion { get => field; set
			{
				if (field == value)
					return;

				field = value;
				Commit(PreferenceArea.Update);
			}
		}

		public AppTheme Theme
		{
			get => field; set
			{
				if (field == value)
					return;

				field = value;
				Commit(PreferenceArea.Theme);
			}
		} = AppTheme.Unspecified;
	}
}
