using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization;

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

	public class AppPreference
	{
		public event EventHandler? CardStyleChanged;
		public event EventHandler? ThemeChanged;

		private static AppPreference? _current = null;

		private AppPreference()
		{
			CardElements.ElementChanged += (_, _) =>
			{
				Save();
				CardStyleChanged?.Invoke(this, new EventArgs());
			};
		}

		public static AppPreference Current
		{
			get
			{
				if (_current == null)
				{
					var deserialized = JsonSerializer.Deserialize<AppPreference>(Preferences.Get("AppPreference", "{}"));
					_current = deserialized ?? new AppPreference();
				}

				return _current;
			}
		}

		public void Save()
		{
			if (App.Current as App != null)
				Preferences.Set("AppPreference", JsonSerializer.Serialize(this));
		}

		public DeviceLabelAppearance Appearance
		{
			get => field; set
			{
				field = value;
				Save();
				CardStyleChanged?.Invoke(this, new EventArgs());
			}
		} = DeviceLabelAppearance.Card;

		public CardTitle CardTitle
		{
			get => field; set
			{
				field = value;
				Save();
				CardStyleChanged?.Invoke(this, new EventArgs());
			}
		} = CardTitle.DeviceName;

		public CardElementsList CardElements { get; private set; } = [CardElement.Owner, CardElement.PersonalSignature];

		public CardStyle CardStyle
		{
			get => field; set
			{
				field = value;
				Save();
				CardStyleChanged?.Invoke(this, new EventArgs());
			}
		} = CardStyle.Half;

		/// <summary>Where the colour scheme comes from; see <see cref="P:WkcCommunicator.Utils.Ui.AppColors.ColorSource"/>.</summary>
		public ThemeColorSource ThemeSource
		{
			get => field; set
			{
				field = value;
				Save();
				ThemeChanged?.Invoke(this, new EventArgs());
			}
		} = ThemeColorSource.Default;

		/// <summary>The colour a seed scheme is generated from, as "#RRGGBB", or empty.</summary>
		public string ThemeSeed
		{
			get => field; set
			{
				field = value;
				Save();
				ThemeChanged?.Invoke(this, new EventArgs());
			}
		} = string.Empty;

		/// <summary>
		/// No more than once every minute for every two queries.
		/// </summary>
		public DateTime LastCheckUpdateTime { get => field; set
			{
				field = value;
				Save();
			}
		} = DateTime.MinValue;

		/// <summary>
		/// Stop automatically checking for new versions for a week.
		/// </summary>
		public DateTime SkipCheckUpdateTime { get => field; set
			{
				field = value;
				Save();
			}
		} = DateTime.MinValue;

		public string? SkipUpdateVersion { get => field; set
			{
				field = value;
				Save();
			}
		}

		public AppTheme Theme
		{
			get => field; set
			{
				field = value;
				Save();
				ThemeChanged?.Invoke(this, new EventArgs());
			}
		} = AppTheme.Unspecified;
	}
}
