using System;
﻿using System.Reflection;
using System.Xml.Serialization;

namespace TQVaultAE.Config;

[XmlRoot(ElementName = nameof(UserSettings))]
public class UserSettings
{
	#region Properties
	
	[XmlElement(ElementName = nameof(SkipTitle))]
	public bool SkipTitle { get; set; } = true;

	[XmlElement(ElementName = nameof(LoadLastVault))]
	public bool LoadLastVault { get; set; } = true;

	[XmlElement(ElementName = nameof(LoadLastCharacter))]
	public bool LoadLastCharacter { get; set; } = true;

	[XmlElement(ElementName = nameof(LastVaultName))]
	public string LastVaultName { get; set; } = string.Empty;

	[XmlElement(ElementName = nameof(LastCharacterName))]
	public string LastCharacterName { get; set; } = string.Empty;

	[XmlElement(ElementName = nameof(AutoDetectLanguage))]
	public bool AutoDetectLanguage { get; set; } = true;

	[XmlElement(ElementName = nameof(AutoDetectGamePath))]
	public bool AutoDetectGamePath { get; set; } = true;

	[XmlElement(ElementName = nameof(TQLanguage))]
	public string TQLanguage { get; set; } = string.Empty;

	[XmlElement(ElementName = nameof(VaultPath))]
	public string VaultPath { get; set; } = string.Empty;

	[XmlElement(ElementName = nameof(LoadAllFiles))]
	public bool LoadAllFiles { get; set; } = true;

	[XmlElement(ElementName = nameof(SuppressWarnings))]
	public bool SuppressWarnings { get; set; } = false;

	[XmlElement(ElementName = nameof(CheckForNewVersions))]
	public bool CheckForNewVersions { get; set; } = false;

	[XmlElement(ElementName = nameof(AllowItemCopy))]
	public bool AllowItemCopy { get; set; } = false;

	[XmlElement(ElementName = nameof(AllowItemEdit))]
	public bool AllowItemEdit { get; set; } = false;

	[XmlElement(ElementName = nameof(TQITPath))]
	public string TQITPath { get; set; } = string.Empty;

	[XmlElement(ElementName = nameof(TQPath))]
	public string TQPath { get; set; } = string.Empty;

	[XmlElement(ElementName = nameof(ModEnabled))]
	public bool ModEnabled { get; set; } = false;

	[XmlElement(ElementName = nameof(CustomMap))]
	public string CustomMap { get; set; } = string.Empty;

	[XmlElement(ElementName = nameof(Scale))]
	public float Scale { get; set; } = 1;

	[XmlElement(ElementName = nameof(LoadAllFilesCompleted))]
	public bool LoadAllFilesCompleted { get; set; } = true;

	[XmlElement(ElementName = nameof(PlayerReadonly))]
	public bool PlayerReadonly { get; set; } = true;

	[XmlElement(ElementName = nameof(AllowCharacterEdit))]
	public bool AllowCharacterEdit { get; set; } = false;

	[XmlElement(ElementName = nameof(AllowCheats))]
	public bool AllowCheats { get; set; } = false;

	[XmlElement(ElementName = nameof(ForceGamePath))]
	public string ForceGamePath { get; set; } = string.Empty;

	/// <summary>
	/// Manual save-folder location, for when auto-detection can't find the Titan Quest saves
	/// (non-standard Steam library, unusual layout, etc.). Points at the user's save folder; the
	/// resolver is flexible about the exact level chosen. Empty = use auto-detection.
	/// </summary>
	[XmlElement(ElementName = nameof(ForceSavePath))]
	public string ForceSavePath { get; set; } = string.Empty;

	[XmlElement(ElementName = nameof(BaseFont))]
	public string BaseFont { get; set; } = "AlbertusMT";

	[XmlElement(ElementName = nameof(EnableDetailedTooltipView))]
	public bool EnableDetailedTooltipView { get; set; } = false;

	[XmlElement(ElementName = nameof(ItemBGColorOpacity))]
	public int ItemBGColorOpacity { get; set; } = 15;

	[XmlElement(ElementName = nameof(EnableItemRequirementRestriction))]
	public bool EnableItemRequirementRestriction { get; set; } = false;

	[XmlElement(ElementName = nameof(EnableHotReload))]
	public bool EnableHotReload { get; set; } = false;

	[XmlElement(ElementName = nameof(DisableTooltipEquipment))]
	public bool DisableTooltipEquipment { get; set; } = false;

	[XmlElement(ElementName = nameof(DisableTooltipStash))]
	public bool DisableTooltipStash { get; set; } = false;

	[XmlElement(ElementName = nameof(DisableTooltipTransfer))]
	public bool DisableTooltipTransfer { get; set; } = false;

	[XmlElement(ElementName = nameof(DisableTooltipRelic))]
	public bool DisableTooltipRelic { get; set; } = false;

	[XmlElement(ElementName = nameof(EnableTQVaultSounds))]
	public bool EnableTQVaultSounds { get; set; } = true;

	[XmlElement(ElementName = nameof(CSVDelimiter))]
	public string CSVDelimiter { get; set; } = "Comma";

	[XmlElement(ElementName = nameof(EnableEpicLegendaryAffixes))]
	public bool EnableEpicLegendaryAffixes { get; set; } = false;

	[XmlElement(ElementName = nameof(DisableAutoStacking))]
	public bool DisableAutoStacking { get; set; } = false;

	[XmlElement(ElementName = nameof(GitBackupEnabled))]
	public bool GitBackupEnabled { get; set; } = true;

	[XmlElement(ElementName = nameof(GitBackupRepository))]
	public string GitBackupRepository { get; set; } = string.Empty;

	[XmlElement(ElementName = nameof(DisableLegacyBackup))]
	public bool DisableLegacyBackup { get; set; } = false;

	[XmlElement(ElementName = nameof(GitBackupPlayerSavesEnabled))]
	public bool GitBackupPlayerSavesEnabled { get; set; } = false;

	[XmlElement(ElementName = nameof(EnableOriginalTQSupport))]
	public bool EnableOriginalTQSupport { get; set; } = false;

	[XmlElement(ElementName = nameof(PasteBinApiKey))]
	public string PasteBinApiKey { get; set; } = string.Empty;

	[XmlElement(ElementName = nameof(PasteBinExpiration))]
	public string PasteBinExpiration { get; set; } = "1M";

	#endregion

	#region AppSettings & DebugLevels

	/// <summary>
	/// Is loot table debug enabled?
	/// </summary>
	[XmlElement(ElementName = nameof(LootTableDebugEnabled))]
	public bool LootTableDebugEnabled { get; set; }
	
	/// <summary>
	/// Gets or sets the arc file debug level
	/// </summary>
	[XmlElement(ElementName = nameof(ARCFileDebugLevel))]
	public int ARCFileDebugLevel { get; set; }
	
	/// <summary>
	/// Gets or sets the database debug level
	/// </summary>
	[XmlElement(ElementName = nameof(DatabaseDebugLevel))]
	public int DatabaseDebugLevel { get; set; }
	
	/// <summary>
	/// Gets or sets the item debug level
	/// </summary>
	[XmlElement(ElementName = nameof(ItemDebugLevel))]
	public int ItemDebugLevel { get; set; }

	/// <summary>
	/// Gets or sets the item attributes debug level
	/// </summary>
	[XmlElement(ElementName = nameof(ItemAttributesDebugLevel))]
	public int ItemAttributesDebugLevel { get; set; }

	/// <summary>
	/// de,en,es,fr,it,pl,ru,cs,zh
	/// </summary>
	[XmlElement(ElementName = nameof(GameLanguages))]
	public string GameLanguages { get; set; } = "de,en,es,fr,it,pl,ru,cs,zh";

	[XmlElement(ElementName = nameof(UILanguage))]
	public string UILanguage { get; set; }

	/// <summary>
	/// https://github.com/EtienneLamoureux/TQVaultAE
	/// </summary>
	[XmlElement(ElementName = nameof(UpdateURL))]
	public string UpdateURL { get; set; } = "https://github.com/EtienneLamoureux/TQVaultAE";
	
	[XmlElement(ElementName = nameof(ShowSkillLevel))]
	public bool ShowSkillLevel { get; set; }
	
	[XmlElement(ElementName = nameof(FadeInInterval))]
	public double FadeInInterval { get; set; } = 0.1;
	
	[XmlElement(ElementName = nameof(FadeOutInterval))]
	public double FadeOutInterval { get; set; } = 0.2;
	
	[XmlElement(ElementName = nameof(DebugEnabled))]
 	public bool DebugEnabled { get; set; }

	[XmlElement(ElementName = nameof(TQOriginalHowtoUrl))]
	public string TQOriginalHowtoUrl { get; set; } = "https://github.com/EtienneLamoureux/TQVaultAE/blob/master/documentation/TQORIGINAL.md";

	#endregion

	#region Logic

	public void Save()
	{
		string xmlPath = ResolveUserSettingsFilePath();

		XmlSerializer serializer = new XmlSerializer(typeof(UserSettings));
		using var stream = new FileStream(xmlPath, FileMode.Create);
		serializer.Serialize(stream, this);
	}

	/// <summary>
	/// Where to READ/WRITE the settings. Historically this was always next to the binary, which the
	/// original ships a UserConfig.xml beside. That breaks the moment the app lives in a read-only
	/// place — an AppImage (which mounts read-only) or any system-wide install — because Save() opens
	/// the file for writing. So: if the binary's own folder is writable, keep the old behaviour; if
	/// not, use a per-user data folder ($XDG_DATA_HOME/TQVaultAE or ~/.local/share/TQVaultAE), which
	/// is the standard writable place for this.
	/// </summary>
	private static string ResolveUserSettingsFilePath()
	{
		var exeDir = Path.GetDirectoryName(new System.Uri(Assembly.GetExecutingAssembly().EscapedCodeBase).LocalPath);
		if (IsWritable(exeDir))
			return Path.Combine(exeDir, "UserConfig.xml");

		var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
		if (string.IsNullOrWhiteSpace(xdg))
			xdg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
		var userDir = Path.Combine(xdg, "TQVaultAE");
		Directory.CreateDirectory(userDir);
		return Path.Combine(userDir, "UserConfig.xml");
	}

	/// <summary>The read-only template shipped next to the binary, used as defaults on first run.</summary>
	private static string TemplateSettingsFilePath()
	{
		var exeDir = Path.GetDirectoryName(new System.Uri(Assembly.GetExecutingAssembly().EscapedCodeBase).LocalPath);
		return Path.Combine(exeDir, "UserConfig.xml");
	}

	private static bool IsWritable(string dir)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return false;
			var probe = Path.Combine(dir, ".write-probe-" + Guid.NewGuid().ToString("N"));
			File.WriteAllText(probe, string.Empty);
			File.Delete(probe);
			return true;
		}
		catch { return false; }
	}

	public static UserSettings Read()
	{
		string xmlPath = ResolveUserSettingsFilePath();

		// The user's own settings, once they exist.
		if (File.Exists(xmlPath))
			return ParseSettings(File.ReadAllText(xmlPath));

		// First run in a read-only install: seed defaults from the template beside the binary.
		var template = TemplateSettingsFilePath();
		if (!string.Equals(template, xmlPath, StringComparison.Ordinal) && File.Exists(template))
			return ParseSettings(File.ReadAllText(template));

		return new UserSettings();// Default
	}

	public static UserSettings ParseSettings(string xmlData)
	{
		XmlSerializer serializer = new XmlSerializer(typeof(UserSettings));
		using var reader = new StringReader(xmlData);
		return (UserSettings)serializer.Deserialize(reader);
	}

	#endregion
}


