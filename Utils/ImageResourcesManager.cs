using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using WkcCommunicator.Types;
using ABitmap = Android.Graphics.Bitmap;
using ABitmapFactory = Android.Graphics.BitmapFactory;
using ACanvas = Android.Graphics.Canvas;
using AColor = Android.Graphics.Color;
using APaint = Android.Graphics.Paint;
using ARect = Android.Graphics.Rect;

namespace WkcCommunicator.Utils
{
	/// <summary>
	/// Downloads and caches the card background images advertised by the devices.
	///
	/// Every image is identified by the SHA-256 hash of the URL it came from and stored as
	/// "hash.jpg" in the cache directory. Two lists decide how long an image is kept:
	/// temporary keys (images of devices that are only being scanned) expire after
	/// <see cref="TemporaryLifetime"/>, permanent keys (images of saved devices) are kept as long as
	/// the device is saved. Both lists survive a restart through the <see cref="PreferenceKey"/>
	/// preference, and unused files are deleted from the cache directory whenever the manager starts
	/// or a key is forgotten.
	/// </summary>
	public class ImageResourcesManager
	{
		private const string PreferenceKey = "ImageResources";
		private const string CacheDirectoryName = "images";
		private const string CachedExtension = ".jpg";

		/// <summary>Temporary images are valid for 7 days.</summary>
		public static readonly TimeSpan TemporaryLifetime = TimeSpan.FromDays(7);

		/// <summary>Images larger than this are scaled down proportionally before they are stored.</summary>
		private const int MaxImageSize = 1280;
		private const int JpegQuality = 90;
		private const int LumaSampleSteps = 5;

		private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
		private static readonly ConcurrentDictionary<string, Task<bool>> PendingDownloads = new();

		private static ImageResourcesManager? _current = null;
		public static ImageResourcesManager Current
		{
			get
			{
				if (_current == null)
				{
					// Initialize image resources database from JSON preference and clean the cache
					// directory: expired temporary images and permanent images of devices that are no
					// longer saved are deleted here.
					_current = new ImageResourcesManager();
				}
				return _current;
			}
		}

		// Valid for 7 days
		private List<(byte[] Hash, DateTime Date)> _temporaryKeys = new List<(byte[], DateTime)>();
		private List<byte[]> _pernamentKeys = new List<byte[]>();

		public IReadOnlyList<byte[]> TemporaryKeys
		{
			get
			{
				List<byte[]> result = new List<byte[]>();
				foreach (var item in _temporaryKeys)
				{
					result.Add(item.Hash);
				}
				return result.AsReadOnly();
			}
		}
		public IReadOnlyList<byte[]> PernamentKeys { get => _pernamentKeys.AsReadOnly(); }

		private ImageResourcesManager()
		{
			LoadPreference();
			Cleanup();
		}

		public static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

		public static string CacheDirectory => Path.Combine(FileSystem.CacheDirectory, CacheDirectoryName);

		private static string PathOf(byte[] hash) =>
			Path.Combine(CacheDirectory, Convert.ToHexString(hash).ToLowerInvariant() + CachedExtension);

		private static bool SameHash(byte[] left, byte[] right) => left.AsSpan().SequenceEqual(right);

		private int IndexOfTemporary(byte[] hash)
		{
			for (int i = 0; i < _temporaryKeys.Count; i++)
				if (SameHash(_temporaryKeys[i].Hash, hash))
					return i;
			return -1;
		}

		private bool IsPernament(byte[] hash) => _pernamentKeys.Any(key => SameHash(key, hash));

		public bool Contains(byte[] hash) => IsPernament(hash) || IndexOfTemporary(hash) >= 0;

		public void AppendTemporary(byte[] hash)
		{
			// Should be called from scanning devices
			// If the hash is identical from the pernament one, move the pernament key to temporary
			// If the hash existes, refresh date
			if (IsPernament(hash))
			{
				_pernamentKeys.RemoveAll(key => SameHash(key, hash));
				_temporaryKeys.Add((hash, DateTime.UtcNow));
			}
			else
			{
				int index = IndexOfTemporary(hash);
				if (index >= 0)
					_temporaryKeys[index] = (hash, DateTime.UtcNow);
				else
					_temporaryKeys.Add((hash, DateTime.UtcNow));
			}
			SavePreference();
		}
		// Generally from MFG background image URL
		public void AppendTemporary(string key) =>
			AppendTemporary(Hash(key));

		public void AppendPernament(byte[] hash)
		{
			// Should be called from saving devices and when saved devices' background image URL changed
			// If the hash is identical from the temporary one, move the temporary key to pernament
			if (_pernamentKeys.Any(key => SameHash(key, hash)))
				return;

			int index = IndexOfTemporary(hash);
			if (index >= 0)
				_temporaryKeys.RemoveAt(index);

			_pernamentKeys.Add(hash);
			SavePreference();
		}
		// Also from MFG background image URL
		public void AppendPernament(string key) =>
			AppendPernament(Hash(key));

		public void Remove(byte[] hash)
		{
			// Remove the hash and delete cache image (if existed)
			int index = IndexOfTemporary(hash);
			if (index >= 0)
				_temporaryKeys.RemoveAt(index);

			_pernamentKeys.RemoveAll(key => SameHash(key, hash));

			DeleteCacheFile(hash);
			SavePreference();
		}
		public void Remove(string key) =>
			Remove(Hash(key));

		public ImageSource? GetImage(byte[] hash)
		{
			// If the hash or cached image not saved, return null
			// If the hash is temporary, refresh date
			if (!Contains(hash))
				return null;

			string path = PathOf(hash);
			if (!File.Exists(path))
				return null;

			int index = IndexOfTemporary(hash);
			if (index >= 0)
			{
				_temporaryKeys[index] = (_temporaryKeys[index].Hash, DateTime.UtcNow);
				SavePreference();
			}

			return ImageSource.FromFile(path);
		}

		public async Task<ImageSource?> GetImageAsync(string key)
		{
			// If the hash is not saved, automatically append to temporary hashes
			// If image is not cached, automatically download image and save as jpg format (quality=90%, use white background if the image has transparency)
			// If downloaded image's size is over than 1280px, resize the image proportionally before saving
			// File name: hash.jpg
			if (string.IsNullOrWhiteSpace(key))
				return null;

			byte[] hash = Hash(key);
			if (!Contains(hash))
				AppendTemporary(hash);

			var cached = GetImage(hash);
			if (cached != null)
				return cached;

			// Only one download per hash, no matter how many cards ask for it at the same time.
			string downloadKey = Convert.ToHexString(hash);
			Task<bool> download = PendingDownloads.GetOrAdd(downloadKey, _ => DownloadAsync(key, hash));
			try
			{
				if (!await download)
					return null;
			}
			finally
			{
				PendingDownloads.TryRemove(downloadKey, out _);
			}

			return GetImage(hash);
		}

		/// <summary>
		/// Cached image as a platform bitmap, for drawing it as the card background (a canvas drawable
		/// has no layout size, so it cannot stretch the card). Returns null when the image is not cached.
		/// </summary>
		public ABitmap? GetCanvasBitmap(byte[] hash)
		{
			string path = PathOf(hash);
			if (!File.Exists(path))
				return null;

			try
			{
				using var options = new ABitmapFactory.Options { InPreferredConfig = ABitmap.Config.Argb8888! };
				return ABitmapFactory.DecodeFile(path, options);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Failed to open cached image: {ex.Message}");
				return null;
			}
		}

		/// <summary>
		/// Overall brightness (0 dark - 1 bright) of a cached image, sampled from a grid of points.
		/// Returns null when the image is not cached.
		/// </summary>
		public double? GetImageLuma(string key)
		{			if (string.IsNullOrWhiteSpace(key))
				return null;

			string path = PathOf(Hash(key));
			if (!File.Exists(path))
				return null;

			try
			{
				using var options = new ABitmapFactory.Options { InSampleSize = 8 };
				using var bitmap = ABitmapFactory.DecodeFile(path, options);
				if (bitmap == null || bitmap.Width < 1 || bitmap.Height < 1)
					return null;

				double total = 0;
				int count = 0;
				for (int y = 1; y <= LumaSampleSteps; y++)
				{
					int py = Math.Clamp(y * (bitmap.Height - 1) / (LumaSampleSteps + 1), 0, bitmap.Height - 1);
					for (int x = 1; x <= LumaSampleSteps; x++)
					{
						int px = Math.Clamp(x * (bitmap.Width - 1) / (LumaSampleSteps + 1), 0, bitmap.Width - 1);
						int argb = bitmap.GetPixel(px, py);
						total += 0.2126 * ((argb >> 16) & 0xFF) + 0.7152 * ((argb >> 8) & 0xFF) + 0.0722 * (argb & 0xFF);
						count++;
					}
				}
				return count == 0 ? null : total / count / 255.0;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Failed to sample image luma: {ex.Message}");
				return null;
			}
		}

		private static void DeleteCacheFile(byte[] hash)
		{
			try
			{
				string path = PathOf(hash);
				if (File.Exists(path))
					File.Delete(path);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Failed to delete cached image: {ex.Message}");
			}
		}

		private static async Task<bool> DownloadAsync(string url, byte[] hash)
		{
			try
			{
				using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
				if (!response.IsSuccessStatusCode)
				{
					Debug.WriteLine($"Image download failed: {response.StatusCode} {url}");
					return false;
				}

				using var buffer = new MemoryStream();
				using (var stream = await response.Content.ReadAsStreamAsync())
					await stream.CopyToAsync(buffer);

				byte[] data = buffer.ToArray();
				using var decoded = ABitmapFactory.DecodeByteArray(data, 0, data.Length);
				if (decoded == null)
				{
					Debug.WriteLine($"Image could not be decoded: {url}");
					return false;
				}

				double scale = 1.0;
				int longestSide = Math.Max(decoded.Width, decoded.Height);
				if (longestSide > MaxImageSize)
					scale = (double)MaxImageSize / longestSide;

				int width = Math.Max(1, (int)Math.Round(decoded.Width * scale));
				int height = Math.Max(1, (int)Math.Round(decoded.Height * scale));

				// A jpg has no transparency, so transparent images are composited on white first.
				ABitmap? composited = null;
				try
				{
					ABitmap output = decoded;
					if (width != decoded.Width || height != decoded.Height || decoded.HasAlpha)
					{
						composited = ABitmap.CreateBitmap(width, height, ABitmap.Config.Argb8888!)!;
						using var canvas = new ACanvas(composited);
						canvas.DrawColor(AColor.White);
						using var paint = new APaint { FilterBitmap = true };
						canvas.DrawBitmap(decoded, null, new ARect(0, 0, width, height), paint);
						output = composited;
					}

					Directory.CreateDirectory(CacheDirectory);
					using var file = File.Create(PathOf(hash));
					output.Compress(ABitmap.CompressFormat.Jpeg!, JpegQuality, file);
				}
				finally
				{
					composited?.Dispose();
				}

				return true;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Image download failed: {ex.Message}");
				return false;
			}
		}

		#region Preference

		private sealed class StoredEntry
		{
			public string Hash { get; set; } = "";
			public DateTime Date { get; set; }
		}

		private sealed class StoredData
		{
			public List<StoredEntry> Temporary { get; set; } = new List<StoredEntry>();
			public List<string> Pernament { get; set; } = new List<string>();
		}

		private void LoadPreference()
		{
			try
			{
				string raw = Preferences.Get(PreferenceKey, "");
				var stored = string.IsNullOrWhiteSpace(raw) ? null : JsonConvert.DeserializeObject<StoredData>(raw);
				_temporaryKeys = new List<(byte[], DateTime)>();
				_pernamentKeys = new List<byte[]>();
				if (stored == null)
					return;

				foreach (var entry in stored.Temporary)
				{
					byte[]? hash = ParseHash(entry.Hash);
					if (hash != null)
						_temporaryKeys.Add((hash, entry.Date));
				}
				foreach (string entry in stored.Pernament)
				{
					byte[]? hash = ParseHash(entry);
					if (hash != null)
						_pernamentKeys.Add(hash);
				}
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Failed to load image resources: {ex.Message}");
				_temporaryKeys = new List<(byte[], DateTime)>();
				_pernamentKeys = new List<byte[]>();
			}
		}

		private static byte[]? ParseHash(string? value)
		{
			if (string.IsNullOrWhiteSpace(value))
				return null;
			try
			{
				return Convert.FromHexString(value);
			}
			catch
			{
				return null;
			}
		}

		private void SavePreference()
		{
			try
			{
				var stored = new StoredData();
				foreach (var item in _temporaryKeys)
					stored.Temporary.Add(new StoredEntry { Hash = Convert.ToHexString(item.Hash), Date = item.Date });
				foreach (var key in _pernamentKeys)
					stored.Pernament.Add(Convert.ToHexString(key));
				Preferences.Set(PreferenceKey, JsonConvert.SerializeObject(stored));
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Failed to save image resources: {ex.Message}");
			}
		}

		#endregion

		#region Cache cleanup

		private void Cleanup()
		{
			try
			{
				DateTime now = DateTime.UtcNow;
				_temporaryKeys.RemoveAll(item => now - item.Date > TemporaryLifetime);

				// A permanent image is only needed while its device is still saved.
				var savedHashes = LoadSavedBackgroundImageHashes();
				_pernamentKeys.RemoveAll(key => !savedHashes.Contains(Convert.ToHexString(key)));

				// The other way round: an image that a card owns is permanent, even when it was downloaded
				// after the device was saved and the cache still lists it as temporary.
				foreach (string wanted in savedHashes)
				{
					byte[] hash = Convert.FromHexString(wanted);
					if (IndexOfTemporary(hash) >= 0)
						AppendPernament(hash);
				}

				var knownHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				foreach (var item in _temporaryKeys)
					knownHashes.Add(Convert.ToHexString(item.Hash));
				foreach (var key in _pernamentKeys)
					knownHashes.Add(Convert.ToHexString(key));

				if (Directory.Exists(CacheDirectory))
				{
					foreach (string file in Directory.EnumerateFiles(CacheDirectory, "*" + CachedExtension))
					{
						string name = Path.GetFileNameWithoutExtension(file);
						if (knownHashes.Contains(name))
							continue;
						try
						{
							File.Delete(file);
						}
						catch (Exception ex)
						{
							Debug.WriteLine($"Failed to delete unused image: {ex.Message}");
						}
					}
				}

				SavePreference();
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Failed to clean image cache: {ex.Message}");
			}
		}

		private static HashSet<string> LoadSavedBackgroundImageHashes()
		{
			var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			// Every device that owns a card keeps its image: a chat-only device is as durable as a fully
			// verified one, and leaving it out made the cleanup delete the image on every start.
			foreach (string preference in new[] { AdapterManager.SavedDevicesPreference, AdapterManager.ChatOnlyDevicesPreference })
			{
				try
				{
					string raw = Preferences.Get(preference, "[]");
					var devices = JsonConvert.DeserializeObject<List<WkcDeviceInfo>>(raw);
					if (devices == null)
						continue;
					foreach (var device in devices)
					{
						if (device.BackgroundImageUrl is not { Length: > 0 } url)
							continue;
						result.Add(Convert.ToHexString(Hash(url)));
					}
				}
				catch (Exception ex)
				{
					Debug.WriteLine($"Failed to read {preference} for image cleanup: {ex.Message}");
				}
			}
			return result;
		}

		#endregion
	}
}
