//-----------------------------------------------------------------------
// Linux implementation of IGamePathService.
// Adapted from GamePathServiceWin (MIT). Only the platform-specific bits differ:
//   - save folders resolve through the Steam/Proton prefix (or native ~/My Games)
//   - game path resolves via Steam library folders instead of the Windows registry
//   - path-separator assumptions use Path.DirectorySeparatorChar
// Everything else is the original cross-platform PathIO.Combine logic.
//-----------------------------------------------------------------------
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using TQVaultAE.Domain.Exceptions;
using TQVaultAE.Presentation;
using TQVaultAE.Domain.Entities;
using TQVaultAE.Domain.Helpers;
using System.Reflection;
using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Application.Results;
using TQVaultAE.Config;

namespace TQVaultAE.Services.Linux;

/// <summary>
/// Linux IGamePathService implementation (Steam/Proton aware).
/// </summary>
public class GamePathServiceLinux : IGamePathService
{
	// Steam AppId of Titan Quest Anniversary Edition (same id the game/workshop use).
	private const string TQAE_STEAM_APPID = "475150";

	internal const string LOCAL_GIT_REPOSITORY_DIRNAME = "LocalGitRepository";
	internal const string VAULTFILES_DEFAULT_DIRNAME = @"TQVaultData";
	internal const string SAVEDATA_DIRNAME = @"SaveData";
	internal const string SAVE_DIRNAME_TQ = @"Titan Quest";
	internal const string SAVE_DIRNAME_TQIT = @"Titan Quest - Immortal Throne";
	internal const string ARCHIVE_DIRNAME = @"ArchivedCharacters";

	public string ArchiveDirName => ARCHIVE_DIRNAME;
	public string VaultFilesDefaultDirName => VAULTFILES_DEFAULT_DIRNAME;
	public string SaveDataDirName => SAVEDATA_DIRNAME;
	public string SaveDirNameTQIT => SAVE_DIRNAME_TQIT;
	public string SaveDirNameTQ => SAVE_DIRNAME_TQ;

	internal const string TRANSFERSTASHFILENAME = "winsys.dxb";
	internal const string RELICVAULTSTASHFILENAME = "miscsys.dxb";
	internal const string PLAYERSAVEFILENAME = "Player.chr";
	internal const string PLAYERSTASHFILENAMEB = "winsys.dxb";
	internal const string PLAYERSTASHFILENAMEG = "winsys.dxg";
	internal const string PLAYERSETTINGSFILENAME = "settings.txt";
	internal const string VAULTFILENAME_EXTENSION_OLD = ".vault";
	internal const string VAULTFILENAME_EXTENSION_JSON = ".vault.json";
	public string VaultFileNameExtensionJson => VAULTFILENAME_EXTENSION_JSON;
	public string VaultFileNameExtensionOld => VAULTFILENAME_EXTENSION_OLD;

	private readonly ILogger Log;
	private readonly ITQDataService TQData;
	private readonly IFileIO FileIO;
	private readonly IPathIO PathIO;
	private readonly IDirectoryIO DirectoryIO;
	private readonly UserSettings USettings;

	public GamePathServiceLinux(ILogger<GamePathServiceLinux> log, ITQDataService tQDataService, IFileIO fileIO, IPathIO pathIO, IDirectoryIO directoryIO, UserSettings uSettings)
	{
		this.Log = log;
		this.TQData = tQDataService;
		this.FileIO = fileIO;
		this.PathIO = pathIO;
		this.DirectoryIO = directoryIO;
		this.USettings = uSettings;
	}

	#region Linux-specific resolution

	/// <summary>
	/// Optional explicit save-root override (the folder that CONTAINS "Titan Quest - Immortal Throne").
	/// Lets the user point at a non-standard save location (e.g. a custom game save path) instead of
	/// the Steam/Proton prefix auto-detection. When set and the resulting folder exists, it wins.
	/// </summary>
	public string SaveRootOverride { get; set; }

	private string HomeDir => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

	/// <summary>
	/// Candidate Steam root directories on Linux (native, flatpak, snap), PLUS every extra library
	/// folder declared in each root's libraryfolders.vdf. A library on a second drive holds its own
	/// steamapps (compatdata + common), so the game — and its Proton save prefix — can live there; the
	/// save resolver misses those saves unless the library roots are included here too.
	/// </summary>
	private IEnumerable<string> SteamRoots()
	{
		var home = HomeDir;
		var defaults = new[]
		{
			this.PathIO.Combine(home, ".steam", "steam"),
			this.PathIO.Combine(home, ".steam", "root"),
			this.PathIO.Combine(home, ".local", "share", "Steam"),
			this.PathIO.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
			this.PathIO.Combine(home, "snap", "steam", "common", ".local", "share", "Steam"),
		};

		var seen = new HashSet<string>();
		foreach (var root in defaults)
		{
			if (seen.Add(root))
				yield return root;

			// Library folders declared under this root each hold their own steamapps.
			var vdf = this.PathIO.Combine(root, "steamapps", "libraryfolders.vdf");
			if (this.FileIO.Exists(vdf))
				foreach (var lib in ParseSteamLibraryPaths(vdf))
					if (seen.Add(lib))
						yield return lib;
		}
	}

	/// <summary>
	/// Resolve a TQ save folder. On Linux the game runs through Proton, so saves live inside
	/// the Steam compatdata prefix. Falls back to a native "~/My Games" layout (Wine/manual).
	/// Returns the first existing candidate, otherwise the primary Proton guess.
	/// </summary>
	private string ResolveSaveFolder(string saveDirName)
	{
		// A manual save folder set by the user (Configure Settings) wins over auto-detection — this
		// is the escape hatch for any layout we did not anticipate. The dev/CLI --saves override is
		// honoured the same way. Both go through flexible resolution (the user need not know the exact
		// level to point at).
		var forced = ResolveManualSaveFolder(this.USettings?.ForceSavePath, saveDirName)
				  ?? ResolveManualSaveFolder(SaveRootOverride, saveDirName);
		if (forced is not null)
			return forced;

		var candidates = new List<string>();

		foreach (var steamRoot in SteamRoots())
		{
			var prefixUsers = this.PathIO.Combine(steamRoot, "steamapps", "compatdata", TQAE_STEAM_APPID, "pfx", "drive_c", "users", "steamuser");
			candidates.Add(this.PathIO.Combine(prefixUsers, "Documents", "My Games", saveDirName));
			candidates.Add(this.PathIO.Combine(prefixUsers, "My Documents", "My Games", saveDirName)); // some Proton builds
		}

		// Native / Wine default: SpecialFolder.Personal == $HOME on Linux
		candidates.Add(this.PathIO.Combine(HomeDir, "My Games", saveDirName));
		candidates.Add(this.PathIO.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", saveDirName));

		foreach (var c in candidates)
		{
			if (DirectoryIO.Exists(c))
				return c;
		}
		return candidates[0];
	}

	/// <summary>
	/// Resolve a user-picked save location into the save folder the app expects (the one whose
	/// <c>SaveData/Main</c> holds the character folders). The user should not have to know the exact
	/// level, so every reasonable pick is accepted: the save folder itself, its parent (e.g. "My
	/// Games"), its <c>SaveData</c> sub-folder, or <c>SaveData/Main</c>. Returns null when the pick is
	/// empty or nothing usable is found under it.
	/// </summary>
	private string ResolveManualSaveFolder(string pick, string saveDirName)
	{
		if (string.IsNullOrWhiteSpace(pick) || !DirectoryIO.Exists(pick))
			return null;

		// A folder is "the save folder" when it has SaveData/Main (or SaveData/User for custom maps).
		bool IsSaveFolder(string f)
			=> DirectoryIO.Exists(this.PathIO.Combine(f, SAVEDATA_DIRNAME, "Main"))
			|| DirectoryIO.Exists(this.PathIO.Combine(f, SAVEDATA_DIRNAME, "User"));

		// 1) pick IS the save folder.
		if (IsSaveFolder(pick))
			return pick;

		// 2) pick CONTAINS the named save folder (e.g. the user pointed at "My Games").
		var named = this.PathIO.Combine(pick, saveDirName);
		if (DirectoryIO.Exists(named))
			return named;

		// 3) pick is <saveFolder>/SaveData -> the save folder is its parent.
		if (string.Equals(this.PathIO.GetFileName(pick), SAVEDATA_DIRNAME, StringComparison.OrdinalIgnoreCase)
			&& (DirectoryIO.Exists(this.PathIO.Combine(pick, "Main")) || DirectoryIO.Exists(this.PathIO.Combine(pick, "User"))))
			return this.PathIO.GetDirectoryName(pick);

		// 4) pick is <saveFolder>/SaveData/Main (or /User).
		var parent = this.PathIO.GetDirectoryName(pick);
		if (parent is not null && string.Equals(this.PathIO.GetFileName(parent), SAVEDATA_DIRNAME, StringComparison.OrdinalIgnoreCase))
			return this.PathIO.GetDirectoryName(parent);

		return null;
	}

	/// <summary>Parse the "path" entries of a Steam libraryfolders.vdf (new format).</summary>
	private IEnumerable<string> ParseSteamLibraryPaths(string vdfFile)
	{
		var regExPath = new Regex(@"""path""\s+""(?<path>[^""]+)""");
		foreach (var line in this.FileIO.ReadAllLines(vdfFile))
		{
			var match = regExPath.Match(line);
			if (match.Success)
			{
				// Linux vdf uses forward slashes; unescape doubled backslashes just in case.
				yield return match.Groups["path"].Value.Replace(@"\\", @"\");
			}
		}
	}

	#endregion

	string _ResolveTQVaultPath;
	private string ResolveTQVaultPath
	{
		get
		{
			if (string.IsNullOrWhiteSpace(_ResolveTQVaultPath))
				// AppContext.BaseDirectory is cross-platform and single-file safe (unlike EscapedCodeBase).
				_ResolveTQVaultPath = AppContext.BaseDirectory;
			return _ResolveTQVaultPath;
		}
	}

	public string LocalGitRepositoryDirectory => this.PathIO.Combine(ResolveTQVaultPath, LOCAL_GIT_REPOSITORY_DIRNAME);
	public string LocalGitRepositoryGitDir => this.PathIO.Combine(ResolveTQVaultPath, LOCAL_GIT_REPOSITORY_DIRNAME, @".git");
	public bool LocalGitRepositoryGitDirExist => DirectoryIO.Exists(LocalGitRepositoryGitDir);

	public string GetNameFromFile(string filename)
	{
		string basePath = this.PathIO.GetDirectoryName(filename);
		string charName = this.PathIO.GetFileName(basePath);

		if (charName.ToUpperInvariant() == "SYS")
		{
			string fileAndExtension = this.PathIO.GetFileName(filename);
			if (fileAndExtension.ToUpperInvariant().Contains("MISC"))
				charName = Resources.GlobalRelicVaultStash;
			else if (fileAndExtension.ToUpperInvariant().Contains("WIN"))
				charName = Resources.GlobalTransferStash;
			else
				charName = null;
		}
		else if (charName.StartsWith("_", StringComparison.Ordinal))
			charName = charName.Substring(1);
		else
			charName = null;

		return charName;
	}

	private string _VaultFolder;

	public bool GamePathAreDifferent => GamePathTQIT != GamePathTQ;

	public string SaveFolderTQIT => ResolveSaveFolder(SAVE_DIRNAME_TQIT);

	public string SaveFolderTQ => ResolveSaveFolder(SAVE_DIRNAME_TQ);

	public string SettingsFileTQ => this.PathIO.Combine(SaveFolderTQ, "Settings", "options.txt");

	public string SettingsFileTQIT => this.PathIO.Combine(SaveFolderTQIT, "Settings", "options.txt");

	public string GamePathTQ { get; set; }

	public string GamePathTQIT { get; set; }

	public string TransferStashFileFullPath
	{
		get
		{
			if (IsCustom)
				return this.PathIO.Combine(SaveFolderTQIT, SAVEDATA_DIRNAME, "Sys", this.PathIO.GetFileName(MapName), TRANSFERSTASHFILENAME);
			return this.PathIO.Combine(SaveFolderTQIT, SAVEDATA_DIRNAME, "Sys", TRANSFERSTASHFILENAME);
		}
	}

	public string RelicVaultStashFileFullPath
	{
		get
		{
			if (IsCustom)
				return this.PathIO.Combine(SaveFolderTQIT, SAVEDATA_DIRNAME, "Sys", this.PathIO.GetFileName(MapName), RELICVAULTSTASHFILENAME);
			return this.PathIO.Combine(SaveFolderTQIT, SAVEDATA_DIRNAME, "Sys", RELICVAULTSTASHFILENAME);
		}
	}

	public string GetBaseCharacterFolder(bool IsTQIT, bool isArchive)
		=> GetBaseCharacterFolder(IsTQIT, this.IsCustom, isArchive);

	public string GetBaseCharacterFolder(bool IsTQIT, bool isCustomCharacter, bool isArchive)
	{
		string mapSaveFolder = isCustomCharacter ? "User" : "Main";

		if (IsTQIT)
		{
			if (isArchive)
				return this.PathIO.Combine(SaveFolderTQIT, SAVEDATA_DIRNAME, mapSaveFolder, this.ArchiveDirName);
			return this.PathIO.Combine(SaveFolderTQIT, SAVEDATA_DIRNAME, mapSaveFolder);
		}
		else
		{
			if (isArchive)
				return this.PathIO.Combine(SaveFolderTQ, SAVEDATA_DIRNAME, mapSaveFolder, this.ArchiveDirName);
			return this.PathIO.Combine(SaveFolderTQ, SAVEDATA_DIRNAME, mapSaveFolder);
		}
	}

	public string ArchiveTogglePath(string oldFolder)
	{
		// Separator-agnostic (Windows used a hard-coded backslash here).
		string s = Regex.Escape(Path.DirectorySeparatorChar.ToString());
		string newFolder;

		if (oldFolder.ContainsIgnoreCase(this.ArchiveDirName))
		{
			newFolder = Regex.Replace(oldFolder, $@"{s}Main{s}{this.ArchiveDirName}{s}_", $@"{Path.DirectorySeparatorChar}Main{Path.DirectorySeparatorChar}_", RegexOptions.IgnoreCase);
			newFolder = Regex.Replace(newFolder, $@"{s}User{s}{this.ArchiveDirName}{s}_", $@"{Path.DirectorySeparatorChar}User{Path.DirectorySeparatorChar}_", RegexOptions.IgnoreCase);
			return newFolder;
		}

		newFolder = Regex.Replace(oldFolder, $@"{s}Main{s}_", $@"{Path.DirectorySeparatorChar}Main{Path.DirectorySeparatorChar}{this.ArchiveDirName}{Path.DirectorySeparatorChar}_", RegexOptions.IgnoreCase);
		newFolder = Regex.Replace(newFolder, $@"{s}User{s}_", $@"{Path.DirectorySeparatorChar}User{Path.DirectorySeparatorChar}{this.ArchiveDirName}{Path.DirectorySeparatorChar}_", RegexOptions.IgnoreCase);

		return newFolder;
	}

	public string GetPlayerFile(string characterName, bool IsTQIT, bool isArchive)
		=> this.PathIO.Combine(GetBaseCharacterFolder(IsTQIT, isArchive), string.Concat("_", characterName), PLAYERSAVEFILENAME);

	public string GetPlayerStashFile(string characterName, bool isArchive)
		=> this.PathIO.Combine(GetBaseCharacterFolder(true, isArchive), string.Concat("_", characterName), PLAYERSTASHFILENAMEB);

	public string[] GetCharacterList()
	{
		List<string> dirs = new();

		var TQDir = GetBaseCharacterFolder(false, false);
		var TQITDir = GetBaseCharacterFolder(true, false);

		if (this.USettings.EnableOriginalTQSupport && DirectoryIO.Exists(TQDir))
			dirs.AddRange(DirectoryIO.GetDirectories(TQDir, "_*"));

		if (DirectoryIO.Exists(TQITDir))
			dirs.AddRange(DirectoryIO.GetDirectories(TQITDir, "_*"));

		TQDir = GetBaseCharacterFolder(false, true);
		TQITDir = GetBaseCharacterFolder(true, true);

		if (this.USettings.EnableOriginalTQSupport && DirectoryIO.Exists(TQDir))
			dirs.AddRange(DirectoryIO.GetDirectories(TQDir, "_*"));

		if (DirectoryIO.Exists(TQITDir))
			dirs.AddRange(DirectoryIO.GetDirectories(TQITDir, "_*"));

		return dirs.ToArray();
	}

	public GamePathEntry[] GetCustomMapList()
		=> new GamePathEntry[][] { GetCustomMapListLegacy(), GetCustomMapListSteamWork() }
			.Where(g => g?.Any() ?? false)
			.SelectMany(g => g)
			.ToArray();

	public bool IsRagnarokInstalled => DirectoryIO.Exists(this.PathIO.Combine(GamePathTQIT, "Resources", "XPack2"));

	public bool IsAtlantisInstalled => DirectoryIO.Exists(this.PathIO.Combine(GamePathTQIT, "Resources", "XPack3"));

	public bool IsEmbersInstalled => DirectoryIO.Exists(this.PathIO.Combine(GamePathTQIT, "Resources", "XPack4"));

	public string MapName { get; set; }

	public bool IsCustom => !string.IsNullOrEmpty(MapName) && (MapName.Trim().ToUpperInvariant() != "MAIN");

	public string ConvertFilePathToBackupPath(string prefix, string filePath)
	{
		string filename = this.PathIO.GetFileName(filePath);

		string extension = this.PathIO.GetExtension(filename);
		if (!string.IsNullOrEmpty(extension))
			filename = this.PathIO.GetFileNameWithoutExtension(filename);

		string timestamp = DateTime.Now.ToString("-yyyyMMdd-HHmmss-fffffff-", CultureInfo.InvariantCulture);

		string pathHead = this.PathIO.Combine(TQVaultBackupFolder, prefix);
		pathHead = string.Concat(pathHead, "-", filename, timestamp);

		int uniqueID = 0;
		while (true)
		{
			string fullFilePath = string.Concat(pathHead, uniqueID.ToString("000", CultureInfo.InvariantCulture), extension);
			if (!this.FileIO.Exists(fullFilePath))
				return fullFilePath;
			++uniqueID;
		}
	}

	public bool VaultFolderChanged { get; private set; }

	public string TQVaultSaveFolder
	{
		get
		{
			if (string.IsNullOrEmpty(_VaultFolder))
			{
				string folderPath = this.PathIO.Combine(SaveFolderTQ, VAULTFILES_DEFAULT_DIRNAME);

				if (!DirectoryIO.Exists(folderPath))
				{
					try
					{
						DirectoryIO.CreateDirectory(folderPath);
					}
					catch (Exception e)
					{
						throw new InvalidOperationException(string.Concat("Error creating directory: ", folderPath), e);
					}
				}

				_VaultFolder = folderPath;
				VaultFolderChanged = true;
			}

			return _VaultFolder;
		}

		set
		{
			if (DirectoryIO.Exists(value))
				_VaultFolder = value;
		}
	}

	public string TQVaultConfigFolder
	{
		get
		{
			var path = this.PathIO.Combine(TQVaultSaveFolder, @"Config");
			if (!DirectoryIO.Exists(path))
				DirectoryIO.CreateDirectory(path);
			return path;
		}
	}

	public string TQVaultBackupFolder
	{
		get
		{
			string baseFolder = TQVaultSaveFolder;
			string folderPath = this.PathIO.Combine(baseFolder, "Backups");

			if (!DirectoryIO.Exists(folderPath))
			{
				try
				{
					DirectoryIO.CreateDirectory(folderPath);
				}
				catch (Exception e)
				{
					throw new InvalidOperationException(string.Concat("Error creating directory: ", folderPath), e);
				}
			}

			return folderPath;
		}
	}

	public string TransferStashFileName => TRANSFERSTASHFILENAME;
	public string RelicVaultStashFileName => RELICVAULTSTASHFILENAME;
	public string PlayerSaveFileName => PLAYERSAVEFILENAME;
	public string PlayerStashFileNameB => PLAYERSTASHFILENAMEB;
	public string PlayerStashFileNameG => PLAYERSTASHFILENAMEG;
	public string PlayerSettingsFileName => PLAYERSETTINGSFILENAME;

	public GameType GameType { get; set; }

	public string GetVaultFile(string vaultName)
		=> string.Concat(this.PathIO.Combine(TQVaultSaveFolder, vaultName), VAULTFILENAME_EXTENSION_JSON);

	public string[] GetVaultList()
	{
		string[] empty = new string[0];
		try
		{
			string[] filesOld = DirectoryIO.GetFiles(TQVaultSaveFolder, $"*{VAULTFILENAME_EXTENSION_OLD}");
			string[] filesJson = DirectoryIO.GetFiles(TQVaultSaveFolder, $"*{VAULTFILENAME_EXTENSION_JSON}");

			if (!filesOld.Any() && !filesJson.Any())
				return empty;

			List<string> vaultList = new List<string>();

			foreach (string file in filesOld)
				vaultList.Add(this.PathIO.GetFileNameWithoutExtension(file));

			foreach (string newfile in filesJson)
			{
				if (!filesOld.Any(oldfile => newfile.StartsWith(oldfile)))
				{
					var remain = this.PathIO.GetFileNameWithoutExtension(this.PathIO.GetFileNameWithoutExtension(newfile));
					vaultList.Add(remain);
				}
			}

			vaultList.Sort();
			return vaultList.ToArray();
		}
		catch (DirectoryNotFoundException)
		{
			return empty;
		}
	}

	GamePathEntry[] GetCustomMapListSteamWork()
	{
		try
		{
			string TQITFolder = GamePathTQIT ?? string.Empty;
			// steamapps/common/<game> -> steamapps/workshop/content/475150
			var steamworkshopRootDir = Regex.Replace(TQITFolder, @"(?i)^(?<SteamappsRoot>.+steamapps).*", $@"${{SteamappsRoot}}{Path.DirectorySeparatorChar}workshop{Path.DirectorySeparatorChar}content{Path.DirectorySeparatorChar}{TQAE_STEAM_APPID}");

			if (steamworkshopRootDir == TQITFolder)
				return null;

			var modDir = this.DirectoryIO.GetDirectories(steamworkshopRootDir, "*");

			if (!(modDir?.Any() ?? false))
				return null;

			var customMapList = modDir
				.SelectMany(rd => DirectoryIO.GetDirectories(rd, "*"))
				.Select(p => new GamePathEntry(p, $"SteamWorkshop : {this.PathIO.GetFileName(p)}"))
				.OrderBy(e => e.DisplayName)
				.ToArray();

			return customMapList;
		}
		catch (DirectoryNotFoundException)
		{
			return null;
		}
	}

	GamePathEntry[] GetCustomMapListLegacy()
	{
		try
		{
			string saveFolder = SaveFolderTQIT;

			var mapFolders = DirectoryIO.GetDirectories(this.PathIO.Combine(saveFolder, "CustomMaps"), "*");

			if (!(mapFolders?.Any() ?? false))
				return null;

			var customMapList = mapFolders
				.Select(p => new GamePathEntry(p, $"Legacy : {this.PathIO.GetFileName(p)}"))
				.OrderBy(e => e.DisplayName)
				.ToArray();

			return customMapList;
		}
		catch (DirectoryNotFoundException)
		{
			return null;
		}
	}

	/// <summary>
	/// Try to resolve the local game path via Steam library folders (no Windows registry on Linux).
	/// </summary>
	public string ResolveGamePath()
	{
		// ForceGamePath precedence (manual/dev override).
		if (!string.IsNullOrEmpty(this.USettings.ForceGamePath))
			return this.USettings.ForceGamePath;

		const string commonSubPath = "Titan Quest Anniversary Edition";

		foreach (var steamRoot in SteamRoots())
		{
			if (!DirectoryIO.Exists(steamRoot))
				continue;

			// Direct install under this Steam root.
			var direct = this.PathIO.Combine(steamRoot, "steamapps", "common", commonSubPath);
			if (DirectoryIO.Exists(direct))
				return direct;

			// Additional library folders declared in libraryfolders.vdf.
			var vdfFile = this.PathIO.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
			if (this.FileIO.Exists(vdfFile))
			{
				foreach (var libPath in ParseSteamLibraryPaths(vdfFile))
				{
					var full = this.PathIO.Combine(libPath, "steamapps", "common", commonSubPath);
					if (DirectoryIO.Exists(full))
						return full;
				}
			}
		}

		throw new ExGamePathNotFound(@"Unable to locate Titan Quest installation directory.
Please select the game installation directory.");
	}

	public string GetVaultNameFromPath(string vaultFilePath)
	{
		string vaultname = null;

		if (vaultFilePath.EndsWith(VAULTFILENAME_EXTENSION_JSON, StringComparison.InvariantCultureIgnoreCase))
			vaultname = this.PathIO.GetFileNameWithoutExtension(this.PathIO.GetFileNameWithoutExtension(vaultFilePath));
		else if (vaultFilePath.EndsWith(VAULTFILENAME_EXTENSION_OLD, StringComparison.InvariantCultureIgnoreCase))
			vaultname = this.PathIO.GetFileNameWithoutExtension(vaultFilePath);

		return vaultname;
	}

	public (string ArcFileName, bool IsDLC) ResolveArcFileName(RecordId resourceIdOrPrefix)
	{
		var segments = resourceIdOrPrefix.Normalized.Split('\\');

		string path;
		bool isDLC = true;
		switch (segments.First())
		{
			case "XPACK" when segments[1] != "SOUNDS":
				path = this.PathIO.Combine(GamePathTQIT, "Resources", "XPack", segments[1] + ".arc");
				break;
			case "XPACK" when segments[1] == "SOUNDS":
				path = this.PathIO.Combine(GamePathTQIT, "Resources", segments[1] + ".arc");
				break;
			case "XPACK2":
				path = this.PathIO.Combine(GamePathTQIT, "Resources", "XPack2", segments[1] + ".arc");
				break;
			case "XPACK3":
				path = this.PathIO.Combine(GamePathTQIT, "Resources", "XPack3", segments[1] + ".arc");
				break;
			case "XPACK4":
				path = this.PathIO.Combine(GamePathTQIT, "Resources", "XPack4", segments[1] + ".arc");
				break;
			case "SOUNDS":
				path = this.PathIO.Combine(GamePathTQIT, "Audio", segments[0] + ".arc");
				isDLC = false;
				break;
			default:
				path = this.PathIO.Combine(GamePathTQIT, "Resources", segments[0] + ".arc");
				isDLC = false;
				break;
		}

		return (path, isDLC);
	}
}
