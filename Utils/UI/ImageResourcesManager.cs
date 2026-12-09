using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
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

namespace WkcCommunicator.Utils.Ui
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

		// An image that no device refers to any more is kept this long before its file is deleted, so a
		// device that is off the air for a few days does not have to download its picture again. Deleting a
		// device drops its picture right away (see AdapterManager.DeleteDevice).
		private static readonly TimeSpan UnusedImageLifetime = TimeSpan.FromDays(7);

		private const string CachedExtension = ".webp";

		// The cache used to hold transparent images as PNG (and, before that, as jpg). Only the WebP file is
		// written now; a PNG of an older cache is still read and is deleted on the next cleanup.
		private const string LegacyPngExtension = ".png";
		private const string LegacyExtension = ".jpg";

		/// <summary>Every file of a cached image, the format the cache writes first.</summary>
		private static readonly string[] CachedExtensions = { CachedExtension, LegacyPngExtension };

		/// <summary>Temporary images are valid for 7 days.</summary>
		public static readonly TimeSpan TemporaryLifetime = TimeSpan.FromDays(7);

		/// <summary>Images larger than this are scaled down proportionally before they are stored.</summary>
		private const int MaxImageSize = 1280;
		private const int ImageQuality = 90;

		private const int LumaSampleSteps = 5;

		private static readonly HttpClient Http = CreateHttpClient();
		private static readonly ConcurrentDictionary<string, Task<bool>> PendingDownloads = new();

		/// <summary>
		/// The client used when <see cref="Http"/> cannot reach the host. A picture host often publishes an
		/// IPv6 address whose route is dead, and the platform client then reports a reset connection instead of
		/// trying the IPv4 address that works; this client connects over IPv4 only.
		/// </summary>
		private static readonly Lazy<HttpClient> Ipv4Http = new(CreateIpv4HttpClient);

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
		/// <summary>
		/// How the request identifies itself. Picture hosts answer a scripted client with "403 Forbidden"
		/// (hotlink protection), so the request looks like the browser of the phone that shows the picture.
		/// </summary>
		private const string BrowserUserAgent =
			"Mozilla/5.0 (Linux; Android 13; Mobile) AppleWebKit/537.36 (KHTML, like Gecko) " +
			"Chrome/126.0.0.0 Mobile Safari/537.36";

		/// <summary>
		/// WebP first. AVIF is left out on purpose: a CDN that offers it answers a 10-bit AVIF, and the
		/// decoder of Android 13 turns that into a picture whose colours are wrong (the whole card came out
		/// green), so the formats the platform decodes reliably are the only ones asked for.
		/// </summary>
		private const string ImageAccept = "image/webp,image/png,image/jpeg,image/*;q=0.8";

		private static HttpClient CreateHttpClient()
		{
			var handler = new HttpClientHandler
			{
				AllowAutoRedirect = true,
				AutomaticDecompression = DecompressionMethods.All,
			};

			return CreateClient(handler);
		}

		/// <summary>The client of a host that cannot be reached over IPv6; same headers as <see cref="Http"/>.</summary>
		private static HttpClient CreateIpv4HttpClient()
		{
			var handler = new SocketsHttpHandler
			{
				AllowAutoRedirect = true,
				AutomaticDecompression = DecompressionMethods.All,
				ConnectCallback = ConnectOverIpv4Async,
				PooledConnectionLifetime = TimeSpan.FromMinutes(2),
			};

			return CreateClient(handler);
		}

		private static HttpClient CreateClient(HttpMessageHandler handler)
		{
			var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
			client.DefaultRequestHeaders.Accept.ParseAdd(ImageAccept);
			client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("zh-CN,zh;q=0.9,en;q=0.8");
			return client;
		}

		/// <summary>Connects to the IPv4 address of the host.</summary>
		private static async ValueTask<Stream> ConnectOverIpv4Async(
			SocketsHttpConnectionContext context, CancellationToken cancellationToken)
		{
			IPAddress[] addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
			IPAddress address = addresses.FirstOrDefault(candidate => candidate.AddressFamily == AddressFamily.InterNetwork)
				?? throw new IOException($"No IPv4 address for {context.DnsEndPoint.Host}");

			var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
			try
			{
				await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellationToken);
				return new NetworkStream(socket, ownsSocket: true);
			}
			catch
			{
				socket.Dispose();
				throw;
			}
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

			// A file that cannot be an image is not a cached image. A download that was cut short leaves an
			// empty or foreign file behind, and returning it would leave the card without a picture for good:
			// while a file exists, nothing downloads the image again. The file and its entry are dropped
			// here, so the next request downloads the picture again.
			if (!LooksLikeImage(path))
			{
				Debug.WriteLine($"Cached image is not readable, downloading it again: {Path.GetFileName(path)}");
				Remove(hash);
				return null;
			}

			int index = IndexOfTemporary(hash);
			if (index >= 0)
			{
				_temporaryKeys[index] = (_temporaryKeys[index].Hash, DateTime.UtcNow);
				SavePreference();
			}

			return ImageSource.FromFile(path);
		}

		/// <summary>
		/// Whether the file starts like one of the formats the cache writes. The check reads a dozen bytes, so
		/// it costs nothing next to opening the picture, and it catches the files a broken download leaves.
		/// </summary>
		private static bool LooksLikeImage(string path)
		{
			try
			{
				using FileStream stream = File.OpenRead(path);
				if (stream.Length < 16)
					return false;

				Span<byte> header = stackalloc byte[12];
				if (stream.Read(header) < header.Length)
					return false;

				// PNG
				if (header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47)
					return true;

				// JPEG
				if (header[0] == 0xFF && header[1] == 0xD8)
					return true;

				// RIFF....WEBP
				return header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46
					&& header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Failed to read a cached image: {ex.Message}");
				return false;
			}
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
					// The format the host answered with decides the decoder. AVIF is decoded by PeachImage:
					// the platform decoder of Android 13 turns the 10-bit AVIF a CDN answers with into a
					// picture whose colours are wrong (the whole card came out green), and older versions
					// have no AVIF decoder at all. Everything else goes through the platform decoder first.
					bool isAvif = response.Content.Headers.ContentType?.MediaType is { } mediaType
						&& mediaType.Contains("avif", StringComparison.OrdinalIgnoreCase);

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

					ABitmap? decoded = !isAvif
						? ABitmapFactory.DecodeByteArray(data, 0, data.Length, options)
						: null;

					// The platform could not read the picture (AVIF everywhere, or a format it does not know):
					// the managed decoders of PeachImage read it the same way on every Android version.
					decoded ??= DecodeWithPeachImage(data);

					if (decoded == null)
					{
						Debug.WriteLine($"Image could not be decoded: {url}");
						return false;
					}

					// Every image is kept at most 1280 pixels on its longest side and stored as WebP.
					double scale = 1.0;
					int longestSide = Math.Max(decoded.Width, decoded.Height);
					if (longestSide > MaxImageSize)
						scale = (double)MaxImageSize / longestSide;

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
						if (!Store(output, hash))
						{
							Debug.WriteLine($"Image could not be stored: {url}");
							return false;
						}

						return true;
					}
					finally
					{
						scaled?.Dispose();
						decoded?.Dispose();
					}
				}
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Image download failed: {ex.Message} ({url})");
				return false;
			}
		}

		/// <summary>
		/// Decodes a picture with the managed codecs of PeachImage. It is the decoder of every Android
		/// version for AVIF, and the fallback when the platform cannot read a format, so a picture is read
		/// the same way everywhere.
		/// </summary>
		private static ABitmap? DecodeWithPeachImage(byte[] data)
		{
			try
			{
				using PeachImage.Image image = PeachImage.Image.Load(data, new PeachImage.DecoderOptions
				{
					TargetPixelFormat = PeachImage.PixelFormat.Rgba32,
					ApplyOrientation = true,
				});

				int width = image.Width;
				int height = image.Height;
				if (width < 1 || height < 1)
					return null;

				int[] pixels = new int[width * height];
				for (int y = 0; y < height; y++)
				{
					ReadOnlySpan<byte> row = image.GetRowSpan(y);
					int offset = y * width;
					for (int x = 0; x < width; x++)
					{
						int i = x * 4;
						pixels[offset + x] = (row[i + 3] << 24) | (row[i] << 16) | (row[i + 1] << 8) | row[i + 2];
					}
				}

				ABitmap bitmap = ABitmap.CreateBitmap(width, height, ABitmap.Config.Argb8888!)!;
				bitmap.SetPixels(pixels, 0, width, 0, 0, width, height);
				return bitmap;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"PeachImage could not decode the picture: {ex.Message}");
				return null;
			}
		}
		/// Hosts that only answer the IPv4/HTTP1.1 client; remembered so they are not tried twice.
		/// </summary>
		private static readonly ConcurrentDictionary<string, bool> Ipv4Hosts =
			new(StringComparer.OrdinalIgnoreCase);

		/// <summary>
		/// The referer a host accepted. A picture host with hotlink protection answers "403 Forbidden" unless
		/// the request says it comes from its own site; which address works depends on the host, so it is
		/// remembered once one was accepted.
		/// </summary>
		private static readonly ConcurrentDictionary<string, string> HostReferers =
			new(StringComparer.OrdinalIgnoreCase);

		/// <summary>The request of one address; a failure is reported as <c>null</c>.</summary>
		private static async Task<HttpResponseMessage?> TryGetAsync(string address)
		{
			string host = HostOf(address);

			foreach (string referer in RefererCandidates(host))
			{
				HttpResponseMessage? response = await RequestAsync(host, address, referer);
				if (response is { IsSuccessStatusCode: true })
				{
					if (referer.Length > 0)
						HostReferers[host] = referer;
					return response;
				}

				if (response is not null)
				{
					// 403 means the referer was not the one the host wants; a gateway error means the other
					// edge may answer. Both are retried by the loop (with the next referer or client).
					Debug.WriteLine($"Image request answered {response.StatusCode} for '{referer}' ({address})");
					response.Dispose();
				}
			}

			return null;
		}

		/// <summary>
		/// One request with one referer. The normal client is tried first; a host that answers a reset is
		/// retried with the IPv4/HTTP1.1 client, which is remembered when it works.
		/// </summary>
		private static async Task<HttpResponseMessage?> RequestAsync(string host, string address, string referer)
		{
			if (!Ipv4Hosts.ContainsKey(host))
			{
				HttpResponseMessage? direct = await SendAsync(Http, address, referer);
				if (direct is { IsSuccessStatusCode: true })
					return direct;
				direct?.Dispose();
			}

			HttpResponseMessage? fallback = await SendAsync(Ipv4Http.Value, address, referer);
			if (fallback is { IsSuccessStatusCode: true })
				Ipv4Hosts[host] = true;
			return fallback;
		}

		/// <summary>The host of an address, or the address itself when it cannot be parsed.</summary>
		private static string HostOf(string address)
		{
			try
			{
				return new Uri(address).Host;
			}
			catch
			{
				return address;
			}
		}

		/// <summary>
		/// The referers a hotlink protected host may accept: its own address first, then the site the picture
		/// belongs to (the host without its picture sub domain, and with the "www." form that most sites use).
		/// The referer that worked is the only one tried afterwards; an empty list means a plain request.
		/// </summary>
		private static IEnumerable<string> RefererCandidates(string host)
		{
			if (HostReferers.TryGetValue(host, out string? accepted))
			{
				yield return accepted;
				yield break;
			}

			if (host.Length == 0)
			{
				yield return "";
				yield break;
			}

			yield return $"https://{host}/";

			string site = host;
			foreach (string prefix in PictureSubDomains)
			{
				if (site.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
				{
					site = site[prefix.Length..];
					break;
				}
			}

			if (!site.Equals(host, StringComparison.OrdinalIgnoreCase))
				yield return $"https://{site}/";

			if (!site.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
				yield return $"https://www.{site}/";
		}

		/// <summary>Sub domains that picture hosts use, dropped to find the site a referer has to name.</summary>
		private static readonly string[] PictureSubDomains =
			{ "img.", "image.", "images.", "cdn.", "static.", "assets.", "pic.", "pics.", "i." };

		/// <summary>
		/// Sends one request. The picture hosts of the devices reset connections that negotiate HTTP/2 and
		/// addresses that only exist over IPv6, so the requests talk HTTP/1.1 and carry a browser user agent
		/// and a referer (a host with hotlink protection refuses anything else).
		/// </summary>
		private static async Task<HttpResponseMessage?> SendAsync(HttpClient client, string address, string referer)
		{
			try
			{
				using var request = new HttpRequestMessage(HttpMethod.Get, address)
				{
					Version = HttpVersion.Version11,
					VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
				};

				if (referer.Length > 0)
					request.Headers.Referrer = new Uri(referer);

				return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Image request failed: {ex.Message} ({address}, referer '{referer}')");
				return null;
			}
		}
		/// <summary>
		/// Writes the bitmap into the cache as WebP and returns whether it was stored.
		///
		/// An opaque picture is written by the platform encoder, which is fast and small. A transparent one
		/// goes through the managed encoder of PeachImage: the platform encoder of older Android versions
		/// drops the alpha channel of a lossy WebP, and the colour of the cut-out area then painted the whole
		/// card. Both write the same file (<c>hash.webp</c>), so the cache has one format on every version.
		/// </summary>
		private static bool Store(ABitmap bitmap, byte[] hash)
		{
			string path = PathOf(hash, CachedExtension);

			if (!bitmap.HasAlpha && WritePlatformWebp(bitmap, path))
				return true;

			if (WriteManagedWebp(bitmap, path))
				return true;

			// A picture the managed encoder refused: the platform one is still worth a try.
			return WritePlatformWebp(bitmap, path);
		}

		private static bool WritePlatformWebp(ABitmap bitmap, string path)
		{
			try
			{
				using var file = File.Create(path);
				if (bitmap.Compress(ABitmap.CompressFormat.Webp!, ImageQuality, file))
					return true;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Failed to store cached image: {ex.Message}");
			}

			// A half written file must not be mistaken for a cached image.
			DeleteFile(path);
			return false;
		}

		/// <summary>
		/// Writes a transparent picture as a lossless WebP with the managed encoder. Its alpha channel is
		/// kept on every Android version, which is what the platform encoder of an old version cannot do.
		/// </summary>
		private static bool WriteManagedWebp(ABitmap bitmap, string path)
		{
			try
			{
				int width = bitmap.Width;
				int height = bitmap.Height;
				int[] pixels = new int[width * height];
				bitmap.GetPixels(pixels, 0, width, 0, 0, width, height);

				byte[] rgba = new byte[width * height * 4];
				for (int i = 0; i < pixels.Length; i++)
				{
					int argb = pixels[i];
					int offset = i * 4;
					rgba[offset] = (byte)(argb >> 16);
					rgba[offset + 1] = (byte)(argb >> 8);
					rgba[offset + 2] = (byte)argb;
					rgba[offset + 3] = (byte)(argb >> 24);
				}

				using PeachImage.Image image = PeachImage.Image.FromPixels(
					rgba, width, height, PeachImage.PixelFormat.Rgba32, width * 4);

				using FileStream stream = File.Create(path);
				image.Save(stream, "webp", new PeachImage.Formats.Webp.WebpEncoderOptions
				{
					Lossless = false,
					Quality = ImageQuality,
				});
				return true;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"PeachImage could not store the picture: {ex.Message}");
				DeleteFile(path);
				return false;
			}
		}

		private static void DeleteFile(string path)
		{
			try
			{
				if (File.Exists(path))
					File.Delete(path);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Failed to delete incomplete image: {ex.Message}");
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

					// Files of an older cache format are not written any more; a PNG (the transparent
					// pictures of the old cache) and a jpg (the format before that) are deleted here, so the
					// directory only keeps the WebP the cache uses now.
					foreach (string legacy in Directory.EnumerateFiles(CacheDirectory, "*" + LegacyPngExtension)
						.Concat(Directory.EnumerateFiles(CacheDirectory, "*" + LegacyExtension)))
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
