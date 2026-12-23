using System;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.Json;
using WkcCommunicator;
using Android.Opengl;
using System.Diagnostics;
using WkcCommunicator.Types;

public static class UpdateChecker
{
	private static Dictionary<string, string> CultureDictionary
	{
		get
		{
			if (field == null)
			{
				field = new()
				{
					{ "zh-Hans", "简体中文" },
					{ "zh-Hant", "繁體中文" },
					{ "en", "English" }
				};
			}
			return field;
		}
	}

	private const string ApiUrl = "https://api.github.com/repos/l-thoms/wkccommunicator/releases/latest";

	public static string? UpdatedVersion { get; private set; }
	private static Dictionary<CultureInfo, string> _changeLog { get; set; } = new();
	public static bool IsChecked { get; private set; } = false;
	public static bool UpdateAvailable { get; private set; } = false;
	private static bool _isChecking;
	private static TaskCompletionSource<bool> _completionSource = new();

	public static string? ChangeLog
	{
		get
		{
			var culture = CultureInfo.CurrentCulture;
			string? defaultChangeLog = null;
			foreach (var changelogPair in _changeLog)
			{
				if (IsCultureChildOf(changelogPair.Key, culture))
					return changelogPair.Value;
				if (changelogPair.Key.Name == "en")
					defaultChangeLog = changelogPair.Value;
			}
			return defaultChangeLog;
		}
	}

	private static int[] VersionStringToArray(string versionString)
	{
		versionString = versionString.ToLower().Trim('v');
		int[] versionNumbers = new int[4];
		var splitted = versionString.Split('.');
		for (int i = 0; i < Math.Min(splitted.Length, 4); i++)
		{
			int numberRange = 0;
			while (numberRange < splitted[i].Length && char.IsAsciiDigit(splitted[i][numberRange]))
				numberRange++;
			if (numberRange != 0)
				versionNumbers[i] = Convert.ToInt32(splitted[i].Substring(0, numberRange));
		}
		return versionNumbers;
	}

	public static bool CompareAppVersion(string? version)
	{
		if (version == null) return false;
		bool isPreview = AppInfo.VersionString.IndexOf('-') >= 0;
		var currentVersion = VersionStringToArray(AppInfo.VersionString);
		var newVersion = VersionStringToArray(AppInfo.VersionString);
		for (int i = 0; i < Math.Min(currentVersion.Length, newVersion.Length); i++)
			if (newVersion[i] > currentVersion[i] || isPreview && newVersion[i] >= currentVersion[i]) return true;
		return false;
	}

	private static bool IsCultureChildOf(CultureInfo parent, CultureInfo child)
	{
		if (child.IsNeutralCulture) return false;
		if (child.Parent.Name != parent.Name)
		{
			return IsCultureChildOf(parent, child.Parent);
		}
		return true;
	}

	private static void ParseChangelog(string changelogMessage)
	{
		changelogMessage = changelogMessage.Trim('#').Trim(' ').ReplaceLineEndings("\n");
		var changelogMessageSplitted = changelogMessage.Split("\n## ");
		foreach(var message in changelogMessageSplitted)
		{
			foreach(var culture in CultureDictionary)
			{
				if (message.StartsWith(culture.Value))
				{
					string content = "";
					var reader = new StringReader(message);
					reader.ReadLine();
					while (reader.ReadLine() is { } line)
					{
						content += (content.Length == 0 ? "" : System.Environment.NewLine) + line;
					}
					_changeLog.TryAdd(new CultureInfo(culture.Key), content);
					break;
				}
			}
		}
	}

	public static async Task<bool> CheckAsync(bool manualUpdate = false)
	{
		if (_isChecking)
		{
			return await _completionSource.Task;
		}
		if (DateTime.Now - AppPreference.Current.LastCheckUpdateTime < TimeSpan.FromMinutes(1))
			return IsChecked;

		_isChecking = true;
		using var client = new HttpClient();
		client.DefaultRequestHeaders.UserAgent.TryParseAdd(App.BrowserUserAgent);
		bool result = false;
		try
		{
			var releaseMessage = await client.GetStringAsync(ApiUrl);
			if (JsonNode.Parse(releaseMessage) is not { } node)
				return result;
			if (node["name"] is not { } nodeName || nodeName.GetValueKind() != JsonValueKind.String)
				return result;
			string versionString = nodeName.GetValue<string>();

			result = true;
			AppPreference.Current.LastCheckUpdateTime = DateTime.Now;
			if (CompareAppVersion(versionString))
			{
				UpdatedVersion = versionString;
				UpdateAvailable = true;
			}
			else return result;

			// Get changelog
			_changeLog.Clear();
			if (node["assets"] is not { } nodeAssets || nodeAssets.GetValueKind() != JsonValueKind.Array)
				return result;
			var nodeAssetsArray = nodeAssets.AsArray();
			string? changelogUrl = null;
			foreach(var asset in nodeAssetsArray)
			{
				if (asset == null || asset["name"] is not { } assetName || assetName.GetValueKind() != JsonValueKind.String)
					continue;
				if (assetName.GetValue<string>().ToLower() == "changelog.md")
				{
					if (asset["browser_download_url"] is { } nodeChangelogUrl && nodeChangelogUrl.GetValueKind() == JsonValueKind.String)
					{
						changelogUrl = nodeChangelogUrl.GetValue<string>();
						break;
					}
				}
			}

			if (changelogUrl != null)
			{
				var changelogMd = await client.GetStringAsync(changelogUrl);
				ParseChangelog(changelogMd);
			}
		}
		catch { }
		finally
		{
			_completionSource.TrySetResult(result);
			IsChecked |= result;
			_isChecking = false;
		}
		return (manualUpdate || UpdatedVersion != AppPreference.Current.SkipUpdateVersion) && result;
	}
}
