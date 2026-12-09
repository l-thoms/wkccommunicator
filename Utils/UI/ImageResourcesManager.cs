using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using WkcCommunicator.Types;
using WkcCommunicator.Utils.Protocol;
using ABitmap = Android.Graphics.Bitmap;
using ABitmapFactory = Android.Graphics.BitmapFactory;
using ACanvas = Android.Graphics.Canvas;
using AColor = Android.Graphics.Color;
using APaint = Android.Graphics.Paint;
using ARect = Android.Graphics.Rect;

namespace WkcCommunicator.Utils.UI
{
	/// <summary>
	/// Downloads and caches the card background images advertised by the devices.
	///
	/// Every image is identified by the SHA-256 hash of the URL it came from and stored as
	/// "hash.webp" (or "hash.png" when the platform cannot write a transparent WebP) in the cache
	/// directory. Two lists decide how long an image is kept: temporary keys (images of devices that
	/// are only being scanned) expire after <see cref="TemporaryLifetime"/>, permanent keys (images of
	/// saved devices) are kept as long as the device is saved. Both lists survive a restart through the
	/// <see cref="PreferenceKey"/> preference, and unused files are deleted from the cache directory
	/// whenever the manager starts or a key is forgotten.
	/// </summary>
	public class ImageResourcesManager
	{
		private const string PreferenceKey = "ImageResources";
		private const string CacheDirectoryName = "images";

		// A cached image that no device refers to right now is kept this long: the URL of a picture comes from
		// the broadcast of the device, so a device that is off the air would otherwise lose its picture.
		private static readonly TimeSpan UnusedImageLifetime = TimeSpan.FromDays(30);

		private const string CachedExtension = ".webp";
		private const string AlphaExtension = ".png";

		// The cache used to be stored as jpg; those files are not read anymore and are only deleted.
		private const string LegacyExtension = ".jpg";

		// A transparent image keeps its alpha in a lossless WebP, and in a PNG where the platform cannot
		// write one; an opaque image is stored as a lossy WebP.
		private static readonly string[] CachedExtensions = { CachedExtension, AlphaExtension };

		/// <summary>Temporary images are valid for 7 days.</summary>
		public static readonly TimeSpan TemporaryLifetime = TimeSpan.FromDays(7);

		/// <summary>Images larger than this are scaled down proportionally before they are stored.</summary>
		private const int MaxImageSize = 1280;
		private const int ImageQuality = 90;

		/// <summary>
		/// Limit of an image that has to be stored as a PNG, which is what a platform without a
		/// transparent lossy WebP falls back to; a PNG is large, so it is kept small.
		/// </summary>
		private const int MaxFallbackImageSize = 640;
		private const int LumaSampleSteps = 5;

		/// <summary>
		/// Whether this platform keeps the alpha channel of a lossy WebP. Current Android versions do,
		/// and an old one drops it silently, which would store the colour of the cut-out area (a green
		/// background, for example) and paint the whole card with it.
		/// </summary>
		private static readonly Lazy<bool> WebpKeepsAlpha = new(ProbeWebpAlpha);

		private static bool ProbeWebpAlpha()
		{
			try
			{
				using var probe = ABitmap.CreateBitmap(2, 2, ABitmap.Config.Argb8888!)!;
				probe.SetPixel(0, 0, AColor.Argb(0, 0, 0, 0));
				probe.SetPixel(1, 0, AColor.Argb(255, 255, 0, 0));
				probe.SetPixel(0, 1, AColor.Argb(255, 0, 255, 0));
				probe.SetPixel(1, 1, AColor.Argb(255, 0, 0, 255));

				using var buffer = new MemoryStream();
				if (!probe.Compress(ABitmap.CompressFormat.Webp!, ImageQuality, buffer))
					return false;

				byte[] encoded = buffer.ToArray();
				using var decoded = ABitmapFactory.DecodeByteArray(encoded, 0, encoded.Length,
					new ABitmapFactory.Options { InPreferredConfig = ABitmap.Config.Argb8888! });

				return decoded is { HasAlpha: true } && (int)((uint)decoded.GetPixel(0, 0) >> 24) == 0;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Failed to probe the WebP alpha support: {ex.Message}");
				return false;
			}
		}

		private static readonly HttpClient Http = CreateHttpClient();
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

		/// <summary>
		/// The client of the card images. A background image URL is often a CDN address that answers with
		/// a redirect and a WebP, so redirects are followed, compressed responses are accepted, and the
		/// request identifies itself: some CDNs answer an empty user agent with an error page.
		/// </summary>
		private static HttpClient CreateHttpClient()
		{
			var handler = new HttpClientHandler
			{
				AllowAutoRedirect = true,
				AutomaticDecompression = DecompressionMethods.All,
			};

			var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd("WKCCommunicator");
			client.DefaultRequestHeaders.Accept.ParseAdd("image/webp, image/png, image/jpeg, image/*;q=0.8");
			return client;
		}

		public static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

		public static string CacheDirectory => Path.Combine(FileSystem.CacheDirectory, CacheDirectoryName);

		private static string PathOf(byte[] hash, string extension) =>
			Path.Combine(CacheDirectory, Convert.ToHexString(hash).ToLowerInvariant() + extension);

		/// <summary>The cached file of an image, whichever format it was stored in, or null.</summary>
		private static string? ExistingPath(byte[] hash)
		{
			foreach (string extension in CachedExtensions)
			{
				string path = PathOf(hash, extension);
				if (File.Exists(path))
					return path;
			}

			return null;
		}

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

		/// <summary>
		/// Drops a permanent image from the list without deleting its file: the file stays cached until it
		/// has been unused for <see cref="UnusedImageLifetime"/>, so a device that is off the air does not lose
		/// its picture and has to download it again when it comes back.
		/// </summary>
		public void RemovePernament(byte[] hash)
		{
			if (_pernamentKeys.RemoveAll(key => SameHash(key, hash)) > 0)
				SavePreference();
		}


		public ImageSource? GetImage(byte[] hash)
		{
			// If the hash or cached image not saved, return null
			// If the hash is temporary, refresh date
			if (!Contains(hash))
				return null;

			string? path = ExistingPath(hash);
			if (path is null)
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
			// If image is not cached, automatically download it and store it as a WebP (quality=90%, the
			// alpha channel is kept so the card background shows through the image)
			// If downloaded image's size is over than 1280px, resize the image proportionally before saving
			// File name: hash.webp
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
			string? path = ExistingPath(hash);
			if (path is null)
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
		/// Transparent points are skipped, so a cut-out image is judged by the part that is drawn.
		/// Returns null when the image is not cached.
		/// </summary>
		public double? GetImageLuma(string key)
		{
			if (string.IsNullOrWhiteSpace(key))
				return null;

			string? path = ExistingPath(Hash(key));
			if (path is null)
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

						// The colour of a fully transparent pixel says nothing about the card.
						if (((argb >> 24) & 0xFF) < 128)
							continue;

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
				foreach (string extension in CachedExtensions)
				{
					string path = PathOf(hash, extension);
					if (File.Exists(path))
						File.Delete(path);
				}
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Failed to delete cached image: {ex.Message}");
			}
		}
		/// <summary>
		/// The address the broadcast carried, ready for the request: the data of a broadcast is short, so the
		/// scheme is often left out (and a bare host is meant to be a secure one).
		/// </summary>
		private static string NormalizeUrl(string url)
		{
			string trimmed = url.Trim();

			if (trimmed.StartsWith("//", StringComparison.Ordinal))
				return "https:" + trimmed;

			return trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "https://" + trimmed;
		}


		private static async Task<bool> DownloadAsync(string url, byte[] hash)
		{
			try
			{
				// The broadcast carries a short address, so a scheme-less one is completed here; a bare host is
				// tried as a secure one first and as a plain one next.
				string address = NormalizeUrl(url);
				HttpResponseMessage? response = await TryGetAsync(address);

				if ((response is null || !response.IsSuccessStatusCode)
					&& address.StartsWith("https://", StringComparison.Ordinal))
				{
					HttpResponseMessage? plain = await TryGetAsync("http://" + address["https://".Length..]);
					if (plain is { IsSuccessStatusCode: true })
					{
						response?.Dispose();
						response = plain;
					}
					else
					{
						plain?.Dispose();
					}
				}

				if (response is null || !response.IsSuccessStatusCode)
				{
					Debug.WriteLine($"Image download failed: {response?.StatusCode} {url}");
					response?.Dispose();
					return false;
				}

				using (response)
				{
					using var buffer = new MemoryStream();
					using (var stream = await response.Content.ReadAsStreamAsync())
						await stream.CopyToAsync(buffer);

					byte[] data = buffer.ToArray();

					// The alpha channel has to survive the decode: Android 13 answers some WebP images with a
					// bitmap that has no alpha when the decoder is left to choose the pixel format, and the
					// colour of the cut-out pixels (a green background behind the subject, for example) then
					// reached the stored image, which made the whole card green.
					using var options = new ABitmapFactory.Options
					{
						InPreferredConfig = ABitmap.Config.Argb8888!,
						InScaled = false,
						InMutable = false,
					};

					using var decoded = ABitmapFactory.DecodeByteArray(data, 0, data.Length, options);
					if (decoded == null)
					{
						Debug.WriteLine($"Image could not be decoded: {url}");
						return false;
					}

					// A transparent image that has to fall back to PNG is kept smaller: a PNG of a large
					// picture would need more space than the picture is worth.
					bool asPng = decoded.HasAlpha && !WebpKeepsAlpha.Value;
					int maxSize = asPng ? MaxFallbackImageSize : MaxImageSize;

					double scale = 1.0;
					int longestSide = Math.Max(decoded.Width, decoded.Height);
					if (longestSide > maxSize)
						scale = (double)maxSize / longestSide;

					int width = Math.Max(1, (int)Math.Round(decoded.Width * scale));
					int height = Math.Max(1, (int)Math.Round(decoded.Height * scale));

					ABitmap? scaled = null;
					try
					{
						ABitmap output = decoded;
						if (width != decoded.Width || height != decoded.Height)
						{
							// The scaled copy stays transparent: the image is not composited on a colour, so
							// the card background shows through it.
							scaled = ABitmap.CreateBitmap(width, height, ABitmap.Config.Argb8888!)!;
							using var canvas = new ACanvas(scaled);
							using var paint = new APaint { FilterBitmap = true };
							canvas.DrawBitmap(decoded, null, new ARect(0, 0, width, height), paint);
							output = scaled;
						}

						Directory.CreateDirectory(CacheDirectory);
						string extension = Store(output, hash);
						if (extension.Length == 0)
						{
							Debug.WriteLine($"Image could not be stored: {url}");
							return false;
						}

						return true;
					}
					finally
					{
						scaled?.Dispose();
					}
				}
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Image download failed: {ex.Message} ({url})");
				return false;
			}
		}

		/// <summary>The request of one address; a failure is reported as <c>null</c>.</summary>
		private static async Task<HttpResponseMessage?> TryGetAsync(string address)
		{
			try
			{
				return await Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Image request failed: {ex.Message} ({address})");
				return null;
			}
		}
		/// <summary>
		/// Writes the bitmap into the cache and returns the extension it was stored with.
		///
		/// WebP is used whenever it can hold the image, alpha channel included: a lossy WebP keeps the
		/// transparency of a cut-out background and needs far less space than a PNG. Only a platform that
		/// drops the alpha channel of a lossy WebP falls back to PNG for a transparent image, and such an
		/// image is scaled down to <see cref="MaxFallbackImageSize"/> before that.
		/// </summary>
		private static string Store(ABitmap bitmap, byte[] hash)
		{
			if (bitmap.HasAlpha && !WebpKeepsAlpha.Value)
				return Compress(bitmap, hash, AlphaExtension, ABitmap.CompressFormat.Png!, 100);

			return Compress(bitmap, hash, CachedExtension, ABitmap.CompressFormat.Webp!, ImageQuality);
		}


		private static string Compress(ABitmap bitmap, byte[] hash, string extension, ABitmap.CompressFormat format, int quality)
		{
			string path = PathOf(hash, extension);
			try
			{
				using var file = File.Create(path);
				if (bitmap.Compress(format, quality, file))
					return extension;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Failed to store cached image: {ex.Message}");
			}

			// A half written file must not be mistaken for a cached image.
			try
			{
				if (File.Exists(path))
					File.Delete(path);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Failed to delete incomplete image: {ex.Message}");
			}

			return "";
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
					foreach (string file in EnumerateCachedFiles())
					{
						string name = Path.GetFileNameWithoutExtension(file);
						if (knownHashes.Contains(name))
							continue;

						// An image that no device refers to right now is only deleted once it stayed unused for a
						// long time: the URL of a picture comes from the broadcast of the device, so a device that
						// is off the air must not lose the picture it already downloaded.
						try
						{
							if (now - File.GetLastWriteTimeUtc(file) < UnusedImageLifetime)
								continue;
						}
						catch (Exception ex)
						{
							Debug.WriteLine($"Could not read the age of an image: {ex.Message}");
							continue;
						}

						try
						{
							File.Delete(file);
						}
						catch (Exception ex)
						{
							Debug.WriteLine($"Failed to delete unused image: {ex.Message}");
						}

					}

					// Images of an older cache format (the cache was stored as jpg) are not read anymore;
					// they are removed so the directory does not keep them forever.
					foreach (string legacy in Directory.EnumerateFiles(CacheDirectory, "*" + LegacyExtension))
					{
						try
						{
							File.Delete(legacy);
						}
						catch (Exception ex)
						{
							Debug.WriteLine($"Failed to delete legacy image: {ex.Message}");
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

		/// <summary>Every cached image file, in any of the formats the cache can store.</summary>
		private static IEnumerable<string> EnumerateCachedFiles()
		{
			foreach (string extension in CachedExtensions)
				foreach (string file in Directory.EnumerateFiles(CacheDirectory, "*" + extension))
					yield return file;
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
