using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace IconPack;

/// <summary>
/// Renders the icons the app uses from the bundled icon font at build time, so the app never renders an
/// icon while it runs.
///
/// The icon set is not maintained by hand. The sources are scanned for
///
///   utils:IconImage.Name="wifi" + utils:IconImage.Size="24"   (attached property in XAML)
///   {utils:Icon Name=wifi, Size=24, Color=#112233}            (markup extension in XAML)
///   IconsHelper.GetIcon("wifi", size: 24, ...)                (code)
///
/// and, for the sources that use the icon api with a computed name (status and tab icons), for every
/// string literal of that file that names a glyph of the font. Each (name, size, colour, fill) found is
/// rendered; names that are asked for explicitly but do not exist in the font fail the build.
/// </summary>
internal static class Program
{
	private static int Main(string[] args)
	{
		Options options = Options.Parse(args);
		if (!options.IsValid)
		{
			Console.Error.WriteLine("usage: IconPack --project <dir> --font <file> --out <dir> [--palette #RRGGBB,...]");
			return 2;
		}

		Directory.CreateDirectory(options.OutputDirectory);

		var requests = new SortedSet<IconRequest>(IconRequestComparer.Instance);
		var required = new HashSet<string>(StringComparer.Ordinal);
		foreach (Candidate candidate in Scanner.Scan(options.ProjectDirectory, options.Palette))
		{
			requests.Add(candidate.Request);
			if (candidate.Required)
				required.Add(candidate.Request.Name);
		}

		using var font = new IconFont(options.FontPath);
		var missing = new SortedSet<string>(StringComparer.Ordinal);
		int written = 0;

		foreach (IconRequest request in requests)
		{
			if (!font.TryGetGlyph(request.Name, out ushort glyph))
			{
				// A name taken from an arbitrary string literal may simply not be an icon; only a name that
				// is asked for explicitly has to exist.
				if (required.Contains(request.Name))
					missing.Add(request.Name);
				continue;
			}

			font.Render(glyph, request, Path.Combine(options.OutputDirectory, request.FileName));
			written++;
		}

		if (missing.Count > 0)
		{
			foreach (string name in missing)
				Console.Error.WriteLine($"IconPack: \"{name}\" is not a glyph name of {Path.GetFileName(options.FontPath)}.");
			return 1;
		}

		Console.WriteLine($"IconPack: {written} icons rendered into {options.OutputDirectory}");
		return 0;
	}
}

internal readonly record struct Candidate(IconRequest Request, bool Required);

internal sealed class Options
{
	public string ProjectDirectory { get; private init; } = string.Empty;

	public string FontPath { get; private init; } = string.Empty;

	public string OutputDirectory { get; private init; } = string.Empty;

	/// <summary>Colours rendered for icons whose colour the code decides at run time.</summary>
	public IReadOnlyList<uint> Palette { get; private init; } = Array.Empty<uint>();

	public bool IsValid => ProjectDirectory.Length > 0 && FontPath.Length > 0 && OutputDirectory.Length > 0;

	public static Options Parse(string[] args)
	{
		string project = string.Empty, font = string.Empty, output = string.Empty;
		var palette = new List<uint> { 0xFF000000, 0xFFFFFFFF };

		for (int i = 0; i < args.Length; i++)
		{
			string Next() => i + 1 < args.Length ? args[++i] : string.Empty;
			switch (args[i])
			{
				case "--project": project = Path.GetFullPath(Next()); break;
				case "--font": font = Path.GetFullPath(Next()); break;
				case "--out": output = Path.GetFullPath(Next()); break;
				case "--colors":
					foreach (uint themeColor in ReadThemeColors(Path.GetFullPath(Next())))
					{
						if (!palette.Contains(themeColor))
							palette.Add(themeColor);
					}
					break;
				case "--palette":
					foreach (string entry in Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
					{
						if (TryParseColor(entry, out uint color) && !palette.Contains(color))
							palette.Add(color);
					}
					break;
			}
		}

		return new Options
		{
			ProjectDirectory = project,
			FontPath = font,
			OutputDirectory = output,
			Palette = palette,
		};
	}

	/// <summary>
	/// Reads the colours an icon is drawn in by default: the on-surface roles of the theme (including the
	/// variant role, which MD3 uses for an unselected navigation item) and the on-secondary-container role
	/// used by a selected navigation item.
	/// </summary>
	private static IEnumerable<uint> ReadThemeColors(string path)
	{
		if (!File.Exists(path))
			yield break;

		foreach (System.Xml.Linq.XElement element in System.Xml.Linq.XDocument.Load(path).Descendants())
		{
			string? key = element.Attribute(System.Xml.Linq.XName.Get("Key", "http://schemas.microsoft.com/winfx/2009/xaml"))?.Value;
			if (key is null || !IsIconThemeColor(key))
				continue;

			if (TryParseColor(element.Value, out uint color))
				yield return color;
		}
	}

	/// <summary>
	/// True for the colour roles an icon may be drawn in: the on-surface roles (a plain navigation item
	/// uses the variant role) and the primary role, which a selected navigation item uses like the native
	/// Material 3 bottom tab bar does.
	/// </summary>
	private static bool IsIconThemeColor(string key) =>
		key.StartsWith("OnSurface", StringComparison.Ordinal) ||
		key.Equals("Primary", StringComparison.Ordinal) ||
		key.Equals("PrimaryDark", StringComparison.Ordinal);
	private static bool TryParseColor(string text, out uint color)
	{
		color = 0;
		string hex = text.Trim().TrimStart('#');
		if (hex.Length == 6)
			hex = "FF" + hex;
		if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value))
			return false;

		color = value;
		return true;
	}
}

/// <summary>One icon to render: a glyph name plus the size, colour and style it is used with.</summary>
internal sealed record IconRequest(string Name, int Size, uint Color, bool Fill)
{
	/// <summary>Resource name; <c>IconsHelper</c> builds the same name at run time.</summary>
	public string FileName => $"icon_{Name}_{Size}dp_{Color:x8}{(Fill ? "_f" : string.Empty)}.png";
}

internal sealed class IconRequestComparer : IComparer<IconRequest>
{
	public static IconRequestComparer Instance { get; } = new();

	public int Compare(IconRequest? x, IconRequest? y)
	{
		if (x is null || y is null)
			return (x is null ? 1 : 0) - (y is null ? 1 : 0);

		int byName = string.CompareOrdinal(x.Name, y.Name);
		if (byName != 0) return byName;
		int bySize = x.Size.CompareTo(y.Size);
		if (bySize != 0) return bySize;
		int byColor = x.Color.CompareTo(y.Color);
		if (byColor != 0) return byColor;
		return x.Fill.CompareTo(y.Fill);
	}
}

/// <summary>Finds the icon requests in the project sources.</summary>
internal static class Scanner
{
	private static readonly string[] SourcePatterns = { "*.xaml", "*.cs" };

	// utils:IconImage.Name="wifi"
	private static readonly Regex AttachedName = new("IconImage\\.Name=\"(?<name>[^\"{}]+)\"", RegexOptions.Compiled);
	// {utils:Icon Name=wifi, Size=24, Color=#112233, Fill=True}
	private static readonly Regex MarkupIcon = new(@"\{\s*utils:Icon\b(?<args>[^}]*)\}", RegexOptions.Compiled);
	// IconsHelper.GetIcon("wifi", ...) or IconsHelper.GetBaseIcon("wifi", ...): the name itself is a literal
	private static readonly Regex CodeName = new(@"IconsHelper\.(?:GetIcon|GetBaseIcon)\(\s*""(?<name>[^""]+)""", RegexOptions.Compiled);
	private static readonly Regex CodeSize = new(@"size:\s*(?<size>[0-9]+(?:\.[0-9]+)?)", RegexOptions.Compiled);
	private static readonly Regex QuotedAttribute = new(@"(?<key>[\w.:]+)\s*=\s*""(?<value>[^""]*)""", RegexOptions.Compiled);
	private static readonly Regex BareArgument = new(@"(?<key>[\w.]+)\s*[:=]\s*(?<value>[^,}""]*)", RegexOptions.Compiled);
	private static readonly Regex StringLiteral = new(@"""(?<value>[^""\\\r\n]+)""", RegexOptions.Compiled);
	// <Style ... x:Key="ImageIconInsetFilled"> ... </Style>, with one <Setter> per stroke.
	private static readonly Regex StyleBlock = new(
		@"<Style\b[^>]*x:Key=""(?<key>[^""]+)""[^>]*>(?<body>.*?)</Style>",
		RegexOptions.Compiled | RegexOptions.Singleline);
	private static readonly Regex SetterElement = new(@"<Setter\b[^>]*/>", RegexOptions.Compiled);
	private static readonly Regex SetterIconProperty = new(@"Property=""[^""]*IconImage\.(?<name>\w+)""", RegexOptions.Compiled);
	private static readonly Regex SetterValue = new(@"Value=""(?<value>[^""]*)""", RegexOptions.Compiled);
	private static readonly Regex StyleReference = new(
		@"Style=""\{(?:Dynamic|Static)Resource\s+(?<key>[^}]+)\}""", RegexOptions.Compiled);

	/// <summary>
	/// The icon attributes of the named styles, collected in a first pass: the size, the fill and a literal
	/// colour of an icon usually sit in its Style rather than on the element, and the request has to be rendered
	/// with them, otherwise the image the view asks for does not exist.
	/// </summary>
	private static Dictionary<string, string> CollectStyles(string projectDirectory)
	{
		var styles = new Dictionary<string, string>(StringComparer.Ordinal);

		foreach (string file in Directory.EnumerateFiles(projectDirectory, "*.xaml", SearchOption.AllDirectories))
		{
			if (IsBuildOutput(file))
				continue;

			string text = StripComments(File.ReadAllText(file));

			foreach (Match block in StyleBlock.Matches(text))
			{
				string attributes = string.Empty;

				foreach (Match setter in SetterElement.Matches(block.Groups["body"].Value))
				{
					Match property = SetterIconProperty.Match(setter.Value);
					Match value = SetterValue.Match(setter.Value);

					if (property.Success && value.Success)
						attributes += $" utils:IconImage.{property.Groups["name"].Value}=\"{value.Groups["value"].Value}\"";
				}

				if (attributes.Length > 0)
					styles[block.Groups["key"].Value.Trim()] = attributes;
			}
		}

		return styles;
	}

	public static IEnumerable<Candidate> Scan(string projectDirectory, IReadOnlyList<uint> palette)
	{
		Dictionary<string, string> styles = CollectStyles(projectDirectory);

		foreach (string pattern in SourcePatterns)
		{
			foreach (string file in Directory.EnumerateFiles(projectDirectory, pattern, SearchOption.AllDirectories))
			{
				if (IsBuildOutput(file))
					continue;

				string text = StripComments(File.ReadAllText(file));

				// XAML: markup extension with explicit arguments.
				foreach (Match match in MarkupIcon.Matches(text))
				{
					string arguments = match.Groups["args"].Value;
					string name = ReadArgument(arguments, "Name");
					if (name.Length == 0)
						continue;

					int size = (int)ReadNumber(arguments, "Size", 24);
					bool fill = ReadFlag(arguments, "Fill");
					string colorText = ReadArgument(arguments, "Color");

					if (colorText.Length > 0)
					{
						yield return new Candidate(new IconRequest(name, size, ParseColor(colorText), fill), true);
						continue;
					}

					// Without a colour the icon is drawn in the theme colour, so every palette entry is rendered.
					foreach (uint color in palette)
						yield return new Candidate(new IconRequest(name, size, color, fill), true);
				}

				// XAML: attached properties; the size, colour and fill sit on the same element.
				foreach (Match match in AttachedName.Matches(text))
				{
					string name = match.Groups["name"].Value.Trim();
					if (name.Length == 0)
						continue;

					string element = ElementOf(text, match.Index);
					Match styleReference = StyleReference.Match(element);
					if (styleReference.Success && styles.TryGetValue(styleReference.Groups["key"].Value.Trim(), out string? styleAttributes))
						element += styleAttributes;

					int size = (int)ReadNumber(element, "Size", 24);
					bool fill = ReadFlag(element, "Fill");
					string colorText = ReadArgument(element, "Color");

					if (colorText.Length > 0)
					{
						yield return new Candidate(new IconRequest(name, size, ParseColor(colorText), fill), true);
						continue;
					}

					foreach (uint color in palette)
						yield return new Candidate(new IconRequest(name, size, color, fill), true);
				}

				// Code: the name is a literal.
				foreach (Match match in CodeName.Matches(text))
				{
					string name = match.Groups["name"].Value.Trim();
					if (name.Length == 0)
						continue;

					int size = ReadFollowingSize(text, match.Index + match.Length);
					foreach (uint color in palette)
						yield return new Candidate(new IconRequest(name, size, color, false), true);
				}

				// Code that passes a computed name (status icons, tab icons): every string literal of the file
				// that names a glyph is treated as used, with the sizes the file mentions.
				if (!text.Contains("IconsHelper.GetIcon(", StringComparison.Ordinal) &&
					!text.Contains("IconsHelper.GetBaseIcon(", StringComparison.Ordinal) &&
					!text.Contains("IconImage", StringComparison.Ordinal))
					continue;

				var sizes = new SortedSet<int>();
				foreach (Match match in CodeSize.Matches(text))
				{
					if (double.TryParse(match.Groups["size"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double size))
						sizes.Add((int)Math.Round(size));
				}

				if (sizes.Count == 0)
					sizes.Add(24);

				bool usesFill = text.Contains("fill:", StringComparison.Ordinal);
				foreach (Match match in StringLiteral.Matches(text))
				{
					string name = match.Groups["value"].Value;
					if (name.Length == 0 || name.Any(c => !(char.IsLetterOrDigit(c) || c == '_')))
						continue;

					foreach (int size in sizes)
						foreach (uint color in palette)
						{
							yield return new Candidate(new IconRequest(name, size, color, false), false);
							if (usesFill)
								yield return new Candidate(new IconRequest(name, size, color, true), false);
						}
				}
			}
		}
	}

	private static bool IsBuildOutput(string file) =>
		file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
		file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
		file.Contains($"{Path.DirectorySeparatorChar}tools{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

	/// <summary>Drops comment lines, so documentation examples are not taken as usages.</summary>
	private static string StripComments(string text) =>
		string.Join('\n', text.Split('\n').Where(line =>
		{
			string trimmed = line.TrimStart();
			return !trimmed.StartsWith("//", StringComparison.Ordinal) &&
				!trimmed.StartsWith("*", StringComparison.Ordinal) &&
				!trimmed.StartsWith("<!--", StringComparison.Ordinal);
		}));

	private static string ElementOf(string text, int index)
	{
		int start = text.LastIndexOf('<', index);
		int end = text.IndexOf('>', index);
		if (start < 0) start = 0;
		if (end < 0) end = Math.Min(text.Length - 1, index + 200);
		return text.Substring(start, end - start + 1);
	}

	private static int ReadFollowingSize(string text, int index)
	{
		Match match = CodeSize.Match(text, index);
		if (match.Success && match.Index < index + 200 &&
			double.TryParse(match.Groups["size"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double size))
			return (int)Math.Round(size);

		return 24;
	}

	private static string ReadArgument(string arguments, string key)
	{
		foreach (Regex pattern in new[] { QuotedAttribute, BareArgument })
		{
			foreach (Match match in pattern.Matches(arguments))
			{
				string name = match.Groups["key"].Value.Trim();
				int dot = name.LastIndexOf('.');
				if (dot >= 0)
					name = name[(dot + 1)..];

				if (name.Equals(key, StringComparison.OrdinalIgnoreCase))
					return match.Groups["value"].Value.Trim().Trim('"', '\'');
			}
		}

		return string.Empty;
	}

	private static double ReadNumber(string arguments, string key, double fallback)
	{
		string value = ReadArgument(arguments, key);
		return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : fallback;
	}

	private static bool ReadFlag(string arguments, string key) =>
		ReadArgument(arguments, key).Equals("True", StringComparison.OrdinalIgnoreCase);

	private static uint ParseColor(string text)
	{
		string hex = text.Trim().TrimStart('#');
		if (hex.Length == 6)
			hex = "FF" + hex;
		return uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value) ? value : 0xFF000000;
	}
}

/// <summary>Renders glyph outlines of the icon font and honours its variable axes.</summary>
internal sealed class IconFont : IDisposable
{
	private const string PostTag = "post";
	private const int RenderScale = 4;

	private readonly SKTypeface _typeface;
	private readonly Dictionary<string, ushort> _glyphs;
	private readonly Dictionary<(bool Fill, int DesignSize), SKTypeface> _instances = new();

	public IconFont(string path)
	{
		_typeface = SKTypeface.FromFile(path) ?? throw new InvalidOperationException($"cannot open {path}");
		_glyphs = ReadGlyphNames(_typeface);
		if (_glyphs.Count == 0)
			throw new InvalidOperationException($"{Path.GetFileName(path)} carries no glyph names");
	}

	public bool TryGetGlyph(string name, out ushort glyph) => _glyphs.TryGetValue(name, out glyph);

	/// <summary>Renders one glyph into a square PNG of <c>size * RenderScale</c> pixels.</summary>
	public void Render(ushort glyph, IconRequest request, string path)
	{
		int pixels = request.Size * RenderScale;
		SKTypeface instance = GetInstance(request.Fill, request.Size);

		using var font = new SKFont(instance, pixels);
		using SKPath? outline = font.GetGlyphPath(glyph);
		using var bitmap = new SKBitmap(pixels, pixels, SKColorType.Rgba8888, SKAlphaType.Premul);
		using (var canvas = new SKCanvas(bitmap))
		{
			canvas.Clear(SKColors.Transparent);
			if (outline != null)
			{
				using var paint = new SKPaint
				{
					IsAntialias = true,
					Style = SKPaintStyle.Fill,
					Color = ToSkColor(request.Color),
				};

				// Glyph outlines sit on the baseline: centre them in the square instead.
				SKRect bounds = outline.Bounds;
				canvas.Translate(pixels / 2f - bounds.MidX, pixels / 2f - bounds.MidY);
				canvas.DrawPath(outline, paint);
			}
		}

		using SKImage image = SKImage.FromBitmap(bitmap);
		using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
		using FileStream stream = File.Create(path);
		data.SaveTo(stream);
	}

	private SKTypeface GetInstance(bool fill, int designSize)
	{
		if (_instances.TryGetValue((fill, designSize), out SKTypeface? cached))
			return cached;

		// The instance is set up in design space, not in raster pixels: the optical size is the size the
		// icon is used at on screen (which controls the stroke weight together with the weight axis), and
		// supersampling only changes the number of pixels, never the shape.
		var coordinates = new[]
		{
			new SKFontVariationPositionCoordinate { Axis = SKFourByteTag.Parse("FILL"), Value = fill ? 1f : 0f },
			new SKFontVariationPositionCoordinate { Axis = SKFourByteTag.Parse("GRAD"), Value = 0f },
			new SKFontVariationPositionCoordinate { Axis = SKFourByteTag.Parse("opsz"), Value = designSize },
			new SKFontVariationPositionCoordinate { Axis = SKFourByteTag.Parse("wght"), Value = 400f },
		};

		var arguments = new SKFontArguments();
		arguments.VariationDesignPosition = coordinates;
		SKTypeface instance = _typeface.Clone(arguments) ?? _typeface;
		_instances[(fill, designSize)] = instance;
		return instance;
	}

	/// <summary>
	/// Reads the glyph names of the font: the icon names live in the <c>post</c> table, so a name is known
	/// exactly when the font has a glyph for it.
	/// </summary>
	private static Dictionary<string, ushort> ReadGlyphNames(SKTypeface typeface)
	{
		var map = new Dictionary<string, ushort>(StringComparer.Ordinal);
		byte[]? table = typeface.GetTableData(Tag(PostTag));
		if (table is null || table.Length < 34 || ReadUInt32(table, 0) != 0x00020000)
			return map;

		int glyphCount = ReadUInt16(table, 32);
		if (table.Length < 34 + glyphCount * 2)
			return map;

		var nameIndices = new int[glyphCount];
		for (int i = 0; i < glyphCount; i++)
			nameIndices[i] = ReadUInt16(table, 34 + i * 2);

		int position = 34 + glyphCount * 2;
		var names = new List<string>();
		while (position < table.Length)
		{
			int length = table[position++];
			if (length == 0 || position + length > table.Length)
				break;
			names.Add(Encoding.ASCII.GetString(table, position, length));
			position += length;
		}

		for (int glyph = 0; glyph < glyphCount; glyph++)
		{
			int index = nameIndices[glyph];
			if (index < 258 || index - 258 >= names.Count)
				continue;

			string name = names[index - 258];
			if (!map.ContainsKey(name))
				map[name] = (ushort)glyph;
		}

		return map;
	}

	private static uint Tag(string tag) =>
		(uint)tag[0] << 24 | (uint)tag[1] << 16 | (uint)tag[2] << 8 | tag[3];

	private static ushort ReadUInt16(byte[] data, int offset) => (ushort)(data[offset] << 8 | data[offset + 1]);

	private static uint ReadUInt32(byte[] data, int offset) =>
		(uint)data[offset] << 24 | (uint)data[offset + 1] << 16 | (uint)data[offset + 2] << 8 | data[offset + 3];

	private static SKColor ToSkColor(uint argb) =>
		new((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));

	public void Dispose()
	{
		foreach (SKTypeface instance in _instances.Values)
		{
			if (!ReferenceEquals(instance, _typeface))
				instance.Dispose();
		}

		_typeface.Dispose();
	}
}
