using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TQVaultAE.Application;
using TQVaultAE.Application.Contracts.Providers;
using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Application.Results;
using TQVaultAE.Avalonia.Imaging;
using TQRes = TQVaultAE.Presentation.Resources;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Data;
using TQVaultAE.Data.Dto;
using TQVaultAE.Domain.Entities;
using TQVaultAE.Domain.Results;
using TQVaultAE.Domain.Helpers;

namespace TQVaultAE.Avalonia.SaveGame;

/// <summary>
/// Thin Linux-friendly facade over the reused core providers. Loads the item database, vaults and
/// character saves through the platform-neutral data providers directly (bypassing the WinForms
/// UIService that the higher service layer drags in), and exposes them as ready-to-render
/// <see cref="Container"/> grids. Also decodes item icons and builds tooltip data.
/// </summary>
public sealed class SaveGameService
{
	private readonly IGamePathService _paths;
	private readonly IDatabase _db;
	private readonly IItemProvider _items;
	private readonly IPlayerCollectionProvider _players;
	private readonly IStashProvider _stashes;
	private readonly ITranslationService _tr;
	private readonly IHighlightService _highlight;
	private readonly IItemExchangeService _exchange;
	private readonly IVaultService _vaults;
	private readonly IGameFileService _gameFiles;
	private readonly IItemMovementService _movement;
	private readonly IPathIO _pathIO;
	private readonly ITagService _tags;
	private readonly IPlayerService _playerSvc;
	private readonly IStashService _stashSvc;
	private readonly IItemDatabaseService _itemDb;
	private readonly IIconService _icons;
	private readonly SessionContext _session;
	private readonly JsonSerializerOptions _json;

	public ItemIconRenderer Icons { get; } = new();
	public string GamePath { get; private set; }
	public string VaultFolder { get; private set; }
	public bool DatabaseLoaded { get; private set; }

	// Loaded collections kept so edits (drag&drop) can be saved back to disk.
	private readonly Dictionary<string, PlayerCollection> _loadedVaults = new(StringComparer.OrdinalIgnoreCase);
	// Character PlayerInfo kept per loaded character so the stats panel can read it.
	private readonly Dictionary<string, PlayerInfo> _loadedCharInfo = new(StringComparer.OrdinalIgnoreCase);
	// Character equipment sack kept per loaded character for the paperdoll panel.
	private readonly Dictionary<string, SackCollection> _loadedCharEquip = new(StringComparer.OrdinalIgnoreCase);
	// Loaded character (.chr) and personal stash (.bst) kept so item moves can be written back.
	private readonly Dictionary<string, (PlayerCollection Player, string File)> _loadedChars = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, (Stash Stash, string File)> _loadedStashes = new(StringComparer.OrdinalIgnoreCase);
	// Shared (character-independent) stashes: SaveData/Sys/winsys.dxb (transfer) and miscsys.dxb
	// (relic vault), loaded once like the original StashService.LoadTransferStash/LoadRelicVaultStash.
	private (Stash Stash, string File)? _transferStash;
	private (Stash Stash, string File)? _relicStash;
	private bool _sysStashesLoaded;

	public SaveGameService(IServiceProvider sp)
	{
		_paths = sp.GetRequiredService<IGamePathService>();
		_db = sp.GetRequiredService<IDatabase>();
		_items = sp.GetRequiredService<IItemProvider>();
		_players = sp.GetRequiredService<IPlayerCollectionProvider>();
		_stashes = sp.GetRequiredService<IStashProvider>();
		_tr = sp.GetRequiredService<ITranslationService>();
		_highlight = sp.GetRequiredService<IHighlightService>();
		_exchange = sp.GetRequiredService<IItemExchangeService>();
		_vaults = sp.GetRequiredService<IVaultService>();
		_gameFiles = sp.GetRequiredService<IGameFileService>();
		_movement = sp.GetRequiredService<IItemMovementService>();
		_pathIO = sp.GetRequiredService<IPathIO>();
		_tags = sp.GetRequiredService<ITagService>();
		_playerSvc = sp.GetRequiredService<IPlayerService>();
		_stashSvc = sp.GetRequiredService<IStashService>();
		_itemDb = sp.GetRequiredService<IItemDatabaseService>();
		_icons = sp.GetRequiredService<IIconService>();
		_session = sp.GetRequiredService<SessionContext>();
		_json = sp.GetRequiredService<JsonSerializerOptions>();
		Settings = sp.GetService<TQVaultAE.Config.UserSettings>() ?? new TQVaultAE.Config.UserSettings();
	}

	/// <summary>Game-text translation (class/mastery/difficulty tags → readable names). DB-backed, Linux-safe.</summary>
	public ITranslationService Translations => _tr;

	/// <summary>
	/// The original's highlight flow, unchanged: the search text becomes <c>HighlightSearch</c>,
	/// <c>FindHighlight</c> walks every loaded player / vault / stash sack matching on friendly names
	/// and requirement info, and <c>HighlightedItems</c> is what the panels shade. Blank text resets,
	/// which is what the original's ResetHighlight does. The matching itself is reused wholesale —
	/// nothing about it is reimplemented here.
	/// </summary>
	public IReadOnlyList<Item> Highlight(string search, HighlightFilterValues filter = null)
	{
		if (string.IsNullOrWhiteSpace(search) && filter is null)
		{
			_highlight.ResetHighlight();
			return Array.Empty<Item>();
		}

		// FindHighlight applies whichever of the two is set, and both together when both are —
		// the text narrows the set and the filter narrows it further.
		_highlight.HighlightSearch = string.IsNullOrWhiteSpace(search) ? null : search;
		_highlight.HighlightFilter = filter;
		_highlight.FindHighlight();
		return _highlight.HighlightedItems;
	}

	/// <summary>
	/// The highlight results wrapped as <see cref="SearchResult"/> — the reused type the original's
	/// results window binds to, which carries each item's location (<c>Item.Place</c>) alongside it.
	///
	/// Place is filled by <c>IItemDatabaseService.AddItemToDatabase</c> while a vault or character
	/// loads, which only started happening here once loading was delegated to the services; before
	/// that every result would have had an empty container name.
	/// </summary>
	public IReadOnlyList<SearchResult> SearchResults(string search, HighlightFilterValues filter = null)
	{
		var hits = Highlight(search, filter);
		var results = new List<SearchResult>(hits.Count);

		foreach (var item in hits)
		{
			var result = new SearchResult(item,
				new Lazy<ToFriendlyNameResult>(() => _items.GetFriendlyNames(item, FriendlyNamesExtraScopes.Requirements)));
			result.LazyLoad();
			results.Add(result);
		}

		return results;
	}

	/// <summary>The UserSettings singleton (UserConfig.xml next to the binary) — settings dialog state.</summary>
	public TQVaultAE.Config.UserSettings Settings { get; }

	/// <summary>Database.GameLanguage (null when the language can't be determined).</summary>
	public string GameLanguage => _db.GameLanguage;

	/// <summary>
	/// The custom-map banner, or null in a normal "main" session — port of the customMapText block in
	/// MainForm.CreatePanels (MainForm.Panel.cs:27-37). The prefix tells the two kinds of custom map
	/// apart: a path under \CUSTOMMAPS\ is the legacy layout, anything else is a Steam Workshop map.
	/// Filling this label keeps a session on a custom map from looking like a normal one — items
	/// from a custom map are not interchangeable with the main campaign's.
	/// </summary>
	public string CustomMapLabel
	{
		get
		{
			try
			{
				if (!_paths.IsCustom) return null;
				var mapName = _paths.MapName ?? string.Empty;
				var prefix = mapName.ToUpperInvariant().Contains(@"\CUSTOMMAPS\") ? "Legacy : " : "Steam : ";
				return string.Format(prefix + TQRes.MainFormCustomMapLabel, Path.GetFileName(mapName));
			}
			catch { return null; }
		}
	}

	public string GamePathTQ => _paths.GamePathTQ;
	public string GamePathTQIT => _paths.GamePathTQIT;

	/// <summary>GamePathResolver.GetCustomMapList() — available custom maps for the settings combo.</summary>
	public GamePathEntry[] GetCustomMapList()
	{
		try { return _paths.GetCustomMapList() ?? Array.Empty<GamePathEntry>(); }
		catch { return Array.Empty<GamePathEntry>(); }
	}

	/// <summary>
	/// Port of VaultService.UpdateVaultPath: repoint the vault folder (settings dialog change) and
	/// drop the loaded-vault cache so the list and contents come from the new location.
	/// </summary>
	public void UpdateVaultPath(string vaultPath)
	{
		if (string.IsNullOrWhiteSpace(vaultPath)) return;
		VaultFolder = vaultPath;
		Directory.CreateDirectory(VaultFolder);
		_paths.TQVaultSaveFolder = VaultFolder;
		_loadedVaults.Clear();
		// The session cache is keyed by the OLD folder's paths, and VaultService.LoadVault serves from
		// it — leave it and vaults from the previous folder keep being handed back under the new one.
		_session.Vaults.Clear();
	}

	private readonly Dictionary<string, global::Avalonia.Media.Imaging.Bitmap> _uiTexCache = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// Load a game UI texture (e.g. <c>INGAMEUI\HUDCHARACTERBUTTONUP01.TEX</c>) as an Avalonia bitmap —
	/// same resources the original ComboBoxCharacter skins itself with. Null if unavailable.
	/// </summary>
	public global::Avalonia.Media.Imaging.Bitmap LoadUiTexture(string resourceId)
	{
		if (_uiTexCache.TryGetValue(resourceId, out var cached)) return cached;
		global::Avalonia.Media.Imaging.Bitmap bmp = null;
		try
		{
			var bytes = _db.LoadResource(resourceId);
			if (bytes is { Length: > 0 })
				bmp = AvaloniaImageConverter.FromTexBytes(bytes);
		}
		catch { /* optional skin */ }
		_uiTexCache[resourceId] = bmp;
		return bmp;
	}

	/// <summary>
	/// Straight port of Program.SetupGamePaths: auto-detect, or take the manually configured
	/// TQPath/TQITPath when <c>AutoDetectGamePath</c> is off.
	///
	/// Detection itself is NOT reimplemented here — <see cref="IGamePathService.ResolveGamePath"/>
	/// already does it, ForceGamePath precedence included (GamePathServiceLinux.cs:507-509, ported
	/// from the Win32 service). This only chooses between it and the configured path, as the
	/// original does.
	///
	/// Neither setting was being read: the settings dialog wrote them and the app kept using whatever
	/// path it was launched with, so pointing the tool at another install through Configure Settings
	/// did nothing — and the restart it offers relaunches with the SAME arguments, so there was no
	/// way to make a new path take effect short of editing the launcher. A path given on the command
	/// line remains the fallback, since the test package launches that way.
	/// </summary>
	private string ResolveGamePath(string fromCommandLine)
	{
		if (!Settings.AutoDetectGamePath)
		{
			var configured = !string.IsNullOrWhiteSpace(Settings.TQITPath) ? Settings.TQITPath : Settings.TQPath;
			if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
				return configured;
		}

		try
		{
			var detected = _paths.ResolveGamePath();
			if (!string.IsNullOrWhiteSpace(detected) && Directory.Exists(detected)) return detected;
		}
		catch { /* fall through to what we were launched with */ }

		return fromCommandLine;
	}

	/// <summary>
	/// Where vault <c>.json</c> files live by default: <c>$XDG_DATA_HOME/TQVaultAE</c>, or
	/// <c>~/.local/share/TQVaultAE</c>. A per-user, writable location — never next to the binary,
	/// which is read-only under an AppImage or a system install.
	/// </summary>
	private static string DefaultVaultFolder()
	{
		var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
		if (string.IsNullOrWhiteSpace(xdg))
			xdg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
		return Path.Combine(xdg, "TQVaultAE", "TQVaultData");
	}

	/// <summary>
	/// Point the core at a real game install and load the item database. <paramref name="vaultFolder"/>
	/// is where vault <c>.json</c> files live (defaults to the per-user folder from
	/// <see cref="DefaultVaultFolder"/>).
	/// </summary>
	public void Initialize(string gamePath, string vaultFolder = null, string savesRoot = null)
	{
		gamePath = ResolveGamePath(gamePath);

		// Nothing was passed and nothing auto-detected — a launch on a machine where the game is not
		// where we look. The window still opens (DatabaseLoaded stays false); the user points it at
		// the game through Configure Settings, which repoints and reloads. Better than crashing on a
		// null path in the lookups below.
		if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
			return;

		GamePath = gamePath;
		_paths.GamePathTQ = _paths.GamePathTQIT = gamePath;
		// Program.SetupMapName, as written there: "main" unless ModEnabled, in which case CustomMap
		// — no blank check, because the original has none and the settings dialog only lets a map be
		// picked from the detected list. Using Settings.CustomMap when a mod is enabled is what lets
		// the Custom Maps section of the settings dialog take effect; a hardwired "main" changes nothing.
		string mapName = "main";
		if (Settings.ModEnabled)
			mapName = Settings.CustomMap;
		_paths.MapName = mapName;
		_paths.GameType = File.Exists(Path.Combine(gamePath, "TQ.exe")) ? GameType.TQAE : GameType.TQIT;

		// Point the path resolver at a non-standard save location if given (e.g. the player's
		// custom "Saves" folder rather than the Steam/Proton prefix).
		if (!string.IsNullOrWhiteSpace(savesRoot) && _paths is TQVaultAE.Services.Linux.GamePathServiceLinux gpl)
			gpl.SaveRootOverride = savesRoot;

		// Vault files go in a per-user data folder, NOT next to the binary. Beside the binary breaks
		// the moment the app is read-only — which an AppImage always is (it mounts read-only), and a
		// system-wide install would be too. XDG_DATA_HOME or ~/.local/share is the standard writable
		// place for this on Linux; the original keeps vaults under the game's save folder, but that
		// is not guaranteed writable or present either, so a user data dir is the safe default.
		// The configured folder wins over the default, exactly as the original does it at startup
		// (Program.cs:231 `gamePathResolver.TQVaultSaveFolder = userSettings.VaultPath`). Without
		// this, moving the vault folder in Configure Settings held only for that session:
		// UpdateVaultPath repointed the running app, the setting was written to UserConfig.xml, and
		// the next launch silently went back to the default — which reads as "the tool lost my
		// vaults". A folder given on the command line still wins, for the verification runs.
		VaultFolder = vaultFolder
			?? (!string.IsNullOrWhiteSpace(Settings.VaultPath) ? Settings.VaultPath : DefaultVaultFolder());
		Directory.CreateDirectory(VaultFolder);
		_paths.TQVaultSaveFolder = VaultFolder;

		// Program.SetUILanguage runs before the form is built in the original; same here, before
		// anything reads a resource string.
		ApplyUILanguage();

		_db.LoadDBFile();
		DatabaseLoaded = true;

		if (Settings.DebugEnabled) Console.WriteLine(DebugSummary());

		// Relic-socket overlay drawn on socketed items (original: UIService.LoadRelicOverlayBitmap).
		Icons.RelicOverlay = LoadUiTexture(@"Items\Relic\ItemRelicOverlay.tex");

		// TagService reads TagConfig.json in its CONSTRUCTOR, and it is built before this method sets
		// TQVaultSaveFolder — so it read from the wrong place and came up empty. Re-read now that the
		// folder is known, or previously saved tags stay invisible until the next launch (and then
		// get overwritten).
		_tags.ReadConfig();
	}

	#region Vaults

	/// <summary>VaultService.MAINVAULT — the vault every fresh install gets.</summary>
	public const string MainVault = "Main Vault";

	/// <summary>
	/// Vault names for the combo, as the original GetVaultList: "Main Vault" always first (even
	/// before its file exists — LoadVault creates it on demand), then the rest. Names and files come
	/// from IGamePathService (vault files are "&lt;name&gt;.vault.json" — SAME naming as the Windows
	/// original, so existing vaults migrate by simply copying them over).
	/// </summary>
	public IReadOnlyList<string> ListVaults()
	{
		var result = new List<string> { MainVault };
		try
		{
			result.AddRange(_paths.GetVaultList()
				.Where(n => !string.Equals(n, MainVault, StringComparison.OrdinalIgnoreCase))
				.OrderBy(n => n));
		}
		catch { /* folder unreadable — Main Vault alone */ }
		return result;
	}

	/// <summary>Load a vault by name; each populated bag becomes one <see cref="Container"/> tab.
	/// A missing file becomes a fresh 12-bag vault (VaultService.CreateVault), written on first save.
	///
	/// Delegated to <see cref="IVaultService.LoadVault"/> rather than reading the file here. Doing it
	/// by hand skipped three things the service does: it resolves and CACHES by the vault's FILE PATH
	/// (which is what <c>SaveAllModifiedVaults</c> later treats the key as — a name key there would
	/// write to a file literally called "Main Vault" in the working directory), it creates the vault
	/// on a missing file instead of us re-inlining <c>CreateEmptySacks(12)</c>, and it registers every
	/// item with <see cref="IItemDatabaseService"/>, which is the index the advanced search reads.</summary>
	public IReadOnlyList<Container> LoadVault(string vaultName)
	{
		var loaded = _vaults.LoadVault(vaultName);
		var pc = loaded.Vault;
		if (pc is null) return Array.Empty<Container>();

		EnsureDbData(pc);
		_loadedVaults[vaultName] = pc;

		var result = new List<Container>();
		int bag = 0;
		foreach (var sack in pc)
		{
			bag++;
			if (sack is null) continue;
			result.Add(new Container
			{
				Title = $"Bag {bag}",
				Kind = ContainerKind.VaultBag,
				Sack = sack,
				Columns = 18,
				Rows = 20,
			});
		}
		return result;
	}

	#endregion

	#region Characters

	public IReadOnlyList<string> ListCharacters()
	{
		try
		{
			// GetCharacterList returns the character *folders* (".../Main/_Name"); the character
			// name is the folder name without its first underscore, as in PlayerSave: phone folders start with two.
			return _paths.GetCharacterList()
				.Select(dir => Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar))[1..])
				.Where(n => !string.IsNullOrWhiteSpace(n))
				.OrderBy(n => n)
				.ToList();
		}
		catch { return Array.Empty<string>(); }
	}

	/// <summary>
	/// Load a character save (.chr) plus its personal stash (.bst). Returns the main sack, its bags,
	/// the equipment sack and the stash as separate tabs.
	/// </summary>
	/// <summary>
	/// Why the last <see cref="LoadCharacter"/> came back empty, or null when it succeeded. The
	/// caller shows it — a save that cannot be read must say so, as the original does.
	/// </summary>
	public string LastLoadError { get; private set; }

	public IReadOnlyList<Container> LoadCharacter(string name)
	{
		var result = new List<Container>();

		// Delegated to IPlayerService.LoadPlayer, which does more than the hand-rolled load did: it
		// keys the session by the character's FILE PATH (what SaveAllModifiedPlayers writes to), it
		// registers items with IItemDatabaseService, it loads the character's tags, and it pulls the
		// personal stash in through IStashService in the same call. The PlayerSave it needs is the
		// same object the character combo lists, so nothing extra has to be constructed here.
		var save = FindPlayerSave(name);
		if (save is null) return result;

		var loaded = _playerSvc.LoadPlayer(save);
		var pc = loaded.Player;
		if (pc is null)
		{
			// The original REPORTS a save it could not read, naming the file and the reason
			// (MainForm.Loading.cs:115-127). Returning an empty list silently showed an empty panel
			// and left the user to guess whether the character was broken or the tool was.
			LastLoadError = string.Format(System.Globalization.CultureInfo.CurrentUICulture,
				"{0}\n{1}\n{2}", TQRes.MainFormPlayerReadError, loaded.PlayerFile ?? name,
				loaded.Error?.Message ?? string.Empty).TrimEnd();
			return result;
		}

		LastLoadError = null;

		var pf = loaded.PlayerFile;
		EnsureDbData(pc);
		_loadedChars[name] = (pc, pf);
		// CurrentPlayer is not the service's to set — the original assigns it in the form when the
		// selection changes, and the requirement-restriction shading reads it from here.
		_session.CurrentPlayer = pc;
		if (pc.PlayerInfo is not null) _loadedCharInfo[name] = pc.PlayerInfo;
		if (pc.EquipmentSack is not null)
		{
			EnsureDbData(pc.EquipmentSack);
			_loadedCharEquip[name] = pc.EquipmentSack;
		}
		else
			_loadedCharEquip.Remove(name);

		// The Calculated* stats shown on the Equipment tab include the equipped-gear and skill
		// bonuses — the original computes them right after assigning the equipment sack
		// (EquipmentPanel.GetGearStatBonus + StashPanel.GetSkillStatBonus).
		ApplyStatBonuses(pc);

		int idx = 0;
		foreach (var sack in pc)
		{
			bool main = idx == 0;
			result.Add(new Container
			{
				Title = main ? "Inventory" : $"Bag {idx}",
				Kind = main ? ContainerKind.PlayerMain : ContainerKind.PlayerBag,
				Sack = sack,
				Columns = main ? 12 : 8,
				Rows = 5,
			});
			idx++;
		}

		// Personal stash (.bst) — already loaded by LoadPlayer above, through IStashService and
		// registered in the session under its own file path. A character with no stash file yet
		// simply has none, which hides the tab exactly as the original's AssignSacks does.
		var stash = loaded.PlayerStash;
		if (stash?.Sack is not null)
		{
			EnsureDbData(stash.Sack);
			_loadedStashes[name] = (stash, loaded.PlayerStashFile);
			result.Add(new Container
			{
				Title = "Stash",
				Kind = ContainerKind.Stash,
				Sack = stash.Sack,
				Columns = Math.Max(1, stash.Width),
				Rows = Math.Max(1, stash.Height),
			});
		}
		else
			_loadedStashes.Remove(name);

		return result;
	}

	/// <summary>
	/// Port of EquipmentPanel.GetGearStatBonus + StashPanel.GetSkillStatBonus: fold the stat bonuses
	/// of the equipped gear (skipping weapons in the secondary slots, rows 2/3) and of the learned
	/// skills into PlayerInfo.GearBonus/SkillBonus, which the Calculated* properties add up.
	/// </summary>
	private void ApplyStatBonuses(PlayerCollection pc)
	{
		if (pc.PlayerInfo is null) return;

		try
		{
			pc.ClearPlayerGearBonuses();
			if (pc.EquipmentSack is not null)
			{
				foreach (var item in pc.EquipmentSack)
				{
					if (item.IsInWeaponSlot && (item.PositionY == 2 || item.PositionY == 3))
						continue;
					pc.UpdatePlayerGearBonuses(_items.GetStatBonuses(item));
				}
			}

			var skillBonuses = new SortedList<string, int>();
			foreach (var skill in pc.PlayerInfo.SkillRecordList)
				_items.GetStatBonusesFromRecord(skillBonuses, _db.GetRecordFromFile(skill.skillName), skill.skillLevel);
			pc.ClearPlayerSkillBonuses();
			pc.UpdatePlayerSkillBonuses(skillBonuses);
		}
		catch { /* stat bonuses are display-only; the base values still show */ }
	}

	/// <summary>
	/// Recompute the gear and skill bonuses of a loaded character and hand back its refreshed
	/// PlayerInfo, so the stats panel can be rebuilt.
	///
	/// The original recomputes on EVERY change, not just at load: EquipmentPanel calls
	/// GetGearStatBonus() from both PickupItem and the tail of TryToPutdownItem
	/// (EquipmentPanel.cs:301-307, :511) and raises OnEquipmentChanged, which makes StashPanel
	/// redisplay; the character editor calls GetSkillStatBonus() the same way (StashPanel.cs:417).
	/// Recomputing only inside LoadCharacter would leave Strength, Health and the rest showing the
	/// values from before an equip or unequip, so this runs on every change.
	/// </summary>
	public PlayerInfo RefreshStatBonuses(string characterName)
	{
		if (string.IsNullOrEmpty(characterName) || !_loadedChars.TryGetValue(characterName, out var c))
			return null;

		ApplyStatBonuses(c.Player);
		if (c.Player.PlayerInfo is not null) _loadedCharInfo[characterName] = c.Player.PlayerInfo;
		return c.Player.PlayerInfo;
	}

	/// <summary>Character stats for the info panel; null until the character has been loaded.</summary>
	public PlayerInfo GetPlayerInfo(string name)
		=> _loadedCharInfo.TryGetValue(name, out var pi) ? pi : null;

	/// <summary>
	/// PlayerInfo for the character combo rows: returns the cached info if the character was loaded,
	/// otherwise parses just the .chr header lazily (cheap — no item DB work), as the original
	/// dropdown shows class/level for every save.
	/// </summary>
	public PlayerInfo EnsureCharacterInfo(string name)
	{
		if (_loadedCharInfo.TryGetValue(name, out var cached)) return cached;
		try
		{
			var pf = _paths.GetPlayerFile(name, IsTQIT: true, isArchive: false);
			var pc = new PlayerCollection(name, pf) { IsImmortalThrone = true };
			_players.LoadFile(pc);
			if (pc.PlayerInfo is not null)
			{
				_loadedCharInfo[name] = pc.PlayerInfo;
				return pc.PlayerInfo;
			}
		}
		catch { /* dropdown info is best-effort */ }
		return null;
	}

	/// <summary>Character equipment sack for the paperdoll panel; null if none / not loaded.</summary>
	public SackCollection GetEquipmentSack(string name)
		=> _loadedCharEquip.TryGetValue(name, out var s) ? s : null;

	#region Shared stashes (transfer / relic vault)

	/// <summary>
	/// Load the shared transfer (winsys.dxb) and relic-vault (miscsys.dxb) stashes, once — the port of
	/// StashService.LoadTransferStash / LoadRelicVaultStash (same PlayerName strings, used as the
	/// backup prefix). Missing files simply leave the stash unloaded, which hides its tab exactly like
	/// the original (StashPanel.AssignSacks hides a tab whose stash has no sacks).
	/// </summary>
	private void EnsureSysStashes()
	{
		if (_sysStashesLoaded) return;
		_sysStashesLoaded = true;

		_transferStash = LoadSysStash(() => _stashSvc.LoadTransferStash());
		_relicStash = LoadSysStash(() => _stashSvc.LoadRelicVaultStash());
	}

	/// <summary>
	/// Delegated to <see cref="IStashService"/>, which owns both the file paths and the PlayerName
	/// strings ("Transfer Stash" / "Relic Vault") these are backed up under.
	///
	/// This also closes a real hole rather than just removing duplication: loading them by hand left
	/// them out of <see cref="SessionContext"/> entirely, and the search reads its world from there.
	/// So an item sitting in the Transfer Area or the Relic Vault could never be found — the search
	/// reported no match instead of reporting where the item was, which reads as "the tool lost it".
	/// </summary>
	private (Stash, string)? LoadSysStash(Func<StashLoadResult> load)
	{
		try
		{
			var result = load();
			var stash = result?.Stash;
			if (stash?.Sack is null) return null;
			EnsureDbData(stash.Sack);
			return (stash, result.StashFile);
		}
		catch { return null; }
	}

	/// <summary>Transfer Area container (shared winsys.dxb), or null when the file isn't present.</summary>
	public Container GetTransferStash()
		=> SysContainer(ref _transferStashContainer, () => _transferStash, StashType.TransferStash);

	/// <summary>Relic Vault container (shared miscsys.dxb), or null when the file isn't present.</summary>
	public Container GetRelicVaultStash()
		=> SysContainer(ref _relicStashContainer, () => _relicStash, StashType.RelicVaultStash);

	private Container _transferStashContainer;
	private Container _relicStashContainer;

	/// <summary>
	/// <paramref name="stashType"/> is stamped onto the sack because the drop rules need it:
	/// ItemMovementService.IsItemValidForStashType only restricts the Relic Vault, and it can only do
	/// that if the sack says which stash it is. We were leaving it null everywhere, so the check would
	/// have waved everything through even once it was called.
	/// </summary>
	private Container SysContainer(ref Container cached, Func<(Stash Stash, string File)?> source, StashType stashType)
	{
		EnsureSysStashes();
		if (cached is not null) return cached;
		var entry = source();
		if (entry is null) return null;
		var stash = entry.Value.Stash;
		if (stash.Sack is not null) stash.Sack.StashType = stashType;
		cached = new Container
		{
			Title = stash.PlayerName,
			Kind = ContainerKind.Stash,
			Sack = stash.Sack,
			Columns = Math.Max(1, stash.Width),
			Rows = Math.Max(1, stash.Height),
		};
		return cached;
	}

	/// <summary>
	/// Persist the shared stashes if modified (SaveAllModifiedStashes for the sys files): the on-disk
	/// file is backed up first, then written through the byte-exact provider. Returns files written.
	/// </summary>
	public int SaveSysStashes()
	{
		int saved = 0;
		foreach (var entry in new[] { _transferStash, _relicStash })
		{
			if (entry is null || !entry.Value.Stash.IsModified) continue;
			Backup(entry.Value.Stash.PlayerName, entry.Value.File);
			_stashes.Save(entry.Value.Stash, entry.Value.File);
			entry.Value.Stash.Saved();
			saved++;
		}
		return saved;
	}

	#endregion

	/// <summary>
	/// Port of Program.SetUILanguage: the configured UI language wins, otherwise the configured game
	/// language when auto-detection is off, otherwise the OS culture is left alone. The lookup is the
	/// original's — match a neutral culture by its ENGLISH name, since that is what the settings
	/// combo stores ("French", not "fr").
	///
	/// Without this the Language section of the settings dialog only affected game text, never the
	/// application's own strings, so picking a language did half of what it says.
	/// </summary>
	public void ApplyUILanguage()
	{
		string settingsCulture = null;
		if (!string.IsNullOrEmpty(Settings.UILanguage))
			settingsCulture = Settings.UILanguage;
		else if (!Settings.AutoDetectLanguage)
			settingsCulture = Settings.TQLanguage;

		if (string.IsNullOrEmpty(settingsCulture)) return;

		string myCulture = null;
		foreach (var ci in System.Globalization.CultureInfo.GetCultures(System.Globalization.CultureTypes.NeutralCultures))
		{
			if (ci.EnglishName.Equals(settingsCulture, StringComparison.InvariantCultureIgnoreCase))
			{
				myCulture = ci.TextInfo.CultureName;
				break;
			}
		}
		if (string.IsNullOrEmpty(myCulture)) return;

		try
		{
			var culture = new System.Globalization.CultureInfo(myCulture);
			// CurrentThread in the original; the defaults cover the UI thread and everything the
			// async load work runs on, which is the same intent on a threaded UI.
			System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
			System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
			System.Threading.Thread.CurrentThread.CurrentCulture = culture;
			System.Threading.Thread.CurrentThread.CurrentUICulture = culture;
		}
		catch (ArgumentException) { /* as the original: an unusable culture is ignored */ }
	}

	/// <summary>
	/// The startup debug dump the original writes when DebugEnabled is on (MainForm.cs:219-231),
	/// verbatim in content. It is the only consumer of ItemAttributesDebugLevel — the other levels
	/// are read by the core parsers, this one only ever appeared here.
	/// </summary>
	public string DebugSummary()
		=> $@"Current TQVault Version: {typeof(SaveGameService).Assembly.GetName().Version}
Debug Enabled: {Settings.DebugEnabled}
LootTable Debug Enabled: {Settings.LootTableDebugEnabled}
ARCFile Debug Level: {Settings.ARCFileDebugLevel}
Database Debug Level: {Settings.DatabaseDebugLevel}
Item Attributes Debug Level: {Settings.ItemAttributesDebugLevel}
Item Debug Level: {Settings.ItemDebugLevel}
";

	/// <summary>
	/// The game's icon catalogue for the bag-tab picker — <see cref="IIconService"/>, which on Linux
	/// is our own implementation because the Windows one validates entries by decoding a
	/// System.Drawing bitmap.
	/// </summary>
	public IReadOnlyList<IconInfo> IconCatalogue()
	{
		try { return _icons.GetIconDatabase(); }
		catch { return Array.Empty<IconInfo>(); }
	}

	private ItemEditLogic _itemEdit;
	private AdvancedSearchLogic _advancedSearch;
	private SearchQueryStore _searchQueries;

	/// <summary>Saved searches, in the original's own SearchQueries.json in the vault config folder.</summary>
	public SearchQueryStore SearchQueries => _searchQueries ??= new SearchQueryStore(_paths, _json);

	/// <summary>
	/// The advanced search — the filter categories and the AND/OR rule from the original's search
	/// window, over the reused item database and its ExecuteAdvancedSearch engine.
	/// </summary>
	public AdvancedSearchLogic AdvancedSearch
		=> _advancedSearch ??= new AdvancedSearchLogic(_itemDb);

	/// <summary>
	/// The item context-menu operations (affixes, set pieces, artifact crafting), built over the
	/// reused <see cref="IItemProvider"/>. Lives in <see cref="ItemEditLogic"/> so the rules can be
	/// checked without a window, the same way the forge rules are.
	/// </summary>
	public ItemEditLogic ItemEdit => _itemEdit ??= new ItemEditLogic(_items, _db, _tr, Settings);

	/// <summary>
	/// The in-game name of the "of the Tinkerer" suffix, which the forge's Relax-mode tooltip quotes.
	/// The original pulls the same tag (ForgePanel.cs:189).
	/// </summary>
	public string OfTheTinkererName => _tr?.TranslateXTag("x3tagSuffix01");

	/// <summary>
	/// An item's level requirement — the KEY_LEVELREQ the original's forge compares donors on
	/// (ForgePanel.GameModePrefixSuffixMustHaveLevelRequirementLowerThanEqualThanBaseItem). 0 when the
	/// item has no such requirement, which is how the original treats a missing key too.
	/// </summary>
	public int LevelRequirementOf(Item item)
	{
		if (item is null) return 0;
		var reqs = _items.GetRequirementVariables(item);
		return reqs is not null && reqs.TryGetValue(Variable.KEY_LEVELREQ, out var v) ? v.GetInt32(0) : 0;
	}

	/// <summary>
	/// The delimiter character for CSV export — port of VaultPanel.GetCSVDelimiter. The original
	/// reads it off the <c>CsvDelimiter</c> enum's [Description] attributes, but that enum is
	/// <c>internal</c> to the WinForms project, so the same five mappings are spelled out here;
	/// the values are its, not chosen. Anything unrecognised falls back to a comma, as it does.
	/// </summary>
	private char CsvDelimiterChar() => Settings.CSVDelimiter switch
	{
		"Tab" => '\t',
		"Pipe" => '|',
		"Colon" => ':',
		"Semicolon" => ';',
		_ => ',',
	};

	/// <summary>
	/// Export a loaded vault as CSV — port of VaultPanel.ExportVaultCSVToClipboard. The row format
	/// is NOT rebuilt here: <c>CsvRow</c> and <c>CsvRow.GetCSVHeader</c> already live in the reused
	/// Application layer, so this is the same handful of lines the original's handler is, over the
	/// same type. Wiring it also gives the CSV Delimiter setting its first consumer — it was being
	/// stored and never read, because nothing exported CSV at all.
	/// </summary>
	public string ExportVaultCsv(string vaultName)
	{
		if (!_loadedVaults.TryGetValue(vaultName, out var vault)) return null;

		char delim = CsvDelimiterChar();
		var rows = vault.Sacks
			.SelectMany((sack, idx) => sack.Select(itm => (itm, bagid: idx + 1, vaultname: vault.PlayerName)))
			.Select((vt, idx) =>
			{
				var fnr = _items.GetFriendlyNames(vt.itm, FriendlyNamesExtraScopes.Requirements);
				return new CsvRow(vt.vaultname, vt.bagid, fnr, idx, delim).ToString();
			})
			.ToList();

		rows.Insert(0, CsvRow.GetCSVHeader(delim));
		return string.Join(Environment.NewLine, rows);
	}

	/// <summary>
	/// Export ONE bag as CSV — the original's ExportBagCSVToClipboard, which differs from the vault
	/// export only in taking a single sack and stamping every row with that bag's number.
	/// </summary>
	public string ExportBagCsv(string vaultName, int bagIndex)
	{
		if (!_loadedVaults.TryGetValue(vaultName, out var vault)) return null;
		var sack = vault.GetSack(bagIndex);
		if (sack is null) return null;

		char delim = CsvDelimiterChar();
		var rows = sack
			.Select((itm, idx) =>
			{
				var fnr = _items.GetFriendlyNames(itm, FriendlyNamesExtraScopes.Requirements);
				return new CsvRow(vault.PlayerName, bagIndex + 1, fnr, idx, delim).ToString();
			})
			.ToList();

		rows.Insert(0, CsvRow.GetCSVHeader(delim));
		return string.Join(Environment.NewLine, rows);
	}

	/// <summary>
	/// Port of MainForm.LoadAllFiles — the "Pre-Load All Vault And Character Files" setting.
	///
	/// It reads every character, every personal stash and every vault up front. The point is the
	/// SEARCH: matching walks what is loaded, so without this a search only reaches what has been
	/// opened this session, and a user who searches for an item sitting in a vault they have not
	/// clicked on gets told it does not exist. That is why the original ties this setting to the
	/// search, and it is why the setting was worth wiring up rather than leaving stored-but-ignored.
	///
	/// The loads go through the same services as a normal open, so a file read here is cached and
	/// opening it later costs nothing.
	///
	/// <paramref name="askOnPreviousFailure"/> is the original's crash guard: it clears
	/// <c>LoadAllFilesCompleted</c> before starting and sets it again at the end, so a run that dies
	/// midway leaves the flag down. On the next launch it offers to turn the setting off instead of
	/// dying the same way again — a file that crashes the loader would otherwise make the app
	/// unstartable, with the setting that causes it unreachable behind the crash.
	/// </summary>
	/// <returns>How many files were read, or -1 when the user chose to disable the setting.</returns>
	public int PreloadAllFiles(Func<bool> askOnPreviousFailure = null)
	{
		if (!Settings.LoadAllFiles) return 0;

		if (!Settings.LoadAllFilesCompleted && askOnPreviousFailure is not null && askOnPreviousFailure())
		{
			Settings.LoadAllFilesCompleted = true;
			Settings.LoadAllFiles = false;
			Settings.Save();
			return -1;
		}

		var saves = _playerSvc.GetPlayerSaveList() ?? Array.Empty<PlayerSave>();
		var vaults = ListVaults();
		if (saves.Length == 0 && vaults.Count == 0) return 0;

		Settings.LoadAllFilesCompleted = false;
		Settings.Save();

		int count = 0;
		// Parallel.Invoke as the original does; the session dictionaries are concurrent and each
		// service caches atomically, so the only shared mutable state here is the counter.
		var work = saves.Select(s => (Action)(() =>
		{
			try { _playerSvc.LoadPlayer(s); System.Threading.Interlocked.Increment(ref count); }
			catch { /* a broken save must not take the whole preload down */ }
		}))
		.Concat(vaults.Select(v => (Action)(() =>
		{
			try { _vaults.LoadVault(v); System.Threading.Interlocked.Increment(ref count); }
			catch { }
		})))
		.ToArray();

		System.Threading.Tasks.Parallel.Invoke(work);

		// The shared stashes are part of "all files" for search purposes too.
		EnsureSysStashes();

		Settings.LoadAllFilesCompleted = true;
		Settings.Save();
		return count;
	}

	/// <summary>
	/// Write out EVERYTHING that has unsaved changes — the original's SaveAllModifiedFiles, delegated
	/// to the three services that own it (<see cref="IPlayerService.SaveAllModifiedPlayers"/>,
	/// <see cref="IVaultService.SaveAllModifiedVaults"/>, <see cref="IStashService.SaveAllModifiedStashes"/>).
	/// Each backs the on-disk file up first and honours <c>DisableLegacyBackup</c>; the character path
	/// also moves Titan Quest's own "Backup" folder aside, without which the game can restore from it
	/// and silently undo what was just written.
	///
	/// This replaces saving the vaults that happen to be ON SCREEN plus the selected character, which
	/// LOST DATA: edit a vault, switch the board to another vault, exit — the first vault was still
	/// modified in memory but no longer named by the save loop, so its changes went nowhere. The
	/// services iterate the session instead, so what gets saved is what is dirty, not what is visible.
	/// </summary>
	public (int Vaults, int Players, int Stashes) SaveAll()
	{
		PlayerCollection vaultOnError = null, playerOnError = null;
		Stash stashOnError = null;

		int vaults = _vaults.SaveAllModifiedVaults(ref vaultOnError);
		bool players = _playerSvc.SaveAllModifiedPlayers(ref playerOnError);
		int stashes = _stashSvc.SaveAllModifiedStashes(ref stashOnError);

		return (vaults, players ? 1 : 0, stashes);
	}

	public bool VaultModified(string name)
		=> _loadedVaults.TryGetValue(name, out var pc) && pc.IsModified;

	public bool CharacterModified(string name)
		=> (_loadedChars.TryGetValue(name, out var c) && c.Player.IsModified)
		|| (_loadedStashes.TryGetValue(name, out var s) && s.Stash.IsModified);

	/// <summary>
	/// Write a modified character (.chr) and/or personal stash (.bst) back to disk, the way the
	/// original PlayerService/StashService do: the on-disk file is ALWAYS backed up first, then
	/// written through the byte-exact providers (CRC intact). Returns how many files were written;
	/// unmodified files are left untouched.
	/// </summary>
	public int SaveCharacter(string name)
	{
		int saved = 0;

		if (_loadedChars.TryGetValue(name, out var c) && c.Player.IsModified)
		{
			Backup(name, c.File, isPlayerFile: true);
			_players.Save(c.Player, c.File);
			c.Player.Saved();
			saved++;
		}

		if (_loadedStashes.TryGetValue(name, out var s) && s.Stash.IsModified)
		{
			Backup(name, s.File);
			_stashes.Save(s.Stash, s.File);
			s.Stash.Saved();
			saved++;
		}

		return saved;
	}

	/// <summary>
	/// Backup before overwriting, exactly as PlayerService.SaveAllModifiedPlayers does
	/// (PlayerService.cs:181-185). Three things this must get right, all of which were previously
	/// missing or wrong here:
	///
	/// 1. It goes through <see cref="IGameFileService.BackupFile"/> rather than a local copy of it.
	///    That copy existed only because the service used to be unreachable behind the WinForms
	///    UIService; it no longer is.
	///
	/// 2. It honours <c>DisableLegacyBackup</c>. Our settings dialog writes that setting, but the
	///    save path ignored it, so the checkbox did nothing.
	///
	/// 3. For a CHARACTER file it also calls <c>BackupStupidPlayerBackupFolder</c>. Titan Quest keeps
	///    its own "Backup" folder beside the save, and if it is left in place the game can restore
	///    from it and silently discard the edit that was just written. The original moves it aside on
	///    every character save; we were not doing that at all, which is the one gap here that could
	///    actually cost a user their changes.
	/// </summary>
	private void Backup(string prefix, string file, bool isPlayerFile = false)
	{
		if (Settings.DisableLegacyBackup) return;

		_gameFiles.BackupFile(prefix, file);
		if (isPlayerFile) _gameFiles.BackupStupidPlayerBackupFolder(file);
	}

	/// <summary>
	/// Persist a loaded vault back to its <c>&lt;name&gt;.vault.json</c> file (original naming).
	/// Backed up first, which it was not before: VaultService.SaveAllModifiedVaults backs vaults up
	/// like everything else (VaultService.cs:109), and a vault holds as much of the user's work as a
	/// character does.
	/// </summary>
	public bool SaveVault(string name)
	{
		if (!_loadedVaults.TryGetValue(name, out var pc)) return false;
		var file = _paths.GetVaultFile(name);
		Backup(name, file);
		_players.Save(pc, file);
		pc.Saved();
		return true;
	}

	/// <summary>
	/// Vault maintenance: create / copy / delete / rename of the <c>&lt;name&gt;.vault.json</c> files.
	///
	/// The work is <see cref="IVaultService"/>'s — create, delete and rename all exist there, cache
	/// invalidation and the "refuse an occupied target name" guard included. These wrappers only add
	/// what the ORIGINAL also keeps in its GUI layer (MainForm.Vault): flushing pending changes
	/// first so a rename cannot strand unsaved item moves, evicting our own loaded-vault
	/// dictionaries, and refusing to delete Main Vault.
	///
	/// This delegation only became possible once <c>UIServiceLinux</c> was registered. The chain is
	/// <c>VaultService → IGameFileService → IUIService</c>, and while the WinForms implementation was
	/// registered it threw "Unable to load image data" on Linux as soon as it was constructed, which
	/// made the whole service unreachable and forced these operations to be written by hand.
	/// </summary>
	public bool CreateVaultFile(string name)
	{
		if (string.IsNullOrWhiteSpace(name)) return false;
		var file = _paths.GetVaultFile(name);
		if (File.Exists(file)) return false;

		var pc = _vaults.CreateVault(name, file);
		EnsureDbData(pc);
		// SaveVault registers it in the session under its file path; adding it here again under the
		// NAME as well used to leave the same vault in the dictionary twice under two keys.
		_vaults.SaveVault(pc, name);

		_loadedVaults[name] = pc;
		return true;
	}

	public bool CopyVaultFile(string from, string to)
	{
		if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to)) return false;
		var src = _paths.GetVaultFile(from);
		var dst = _paths.GetVaultFile(to);

		FlushVault(from);
		if (!File.Exists(src) || File.Exists(dst)) return false;

		File.Copy(src, dst);
		return true;
	}

	public bool DeleteVaultFile(string name)
	{
		if (string.IsNullOrWhiteSpace(name) || name == MainVault) return false;

		FlushVault(name);
		if (!_vaults.DeleteVault(name)) return false;

		// Evict from OUR cache too; the service evicts its own session entry (by file path).
		_loadedVaults.Remove(name);
		return true;
	}

	public bool RenameVaultFile(string from, string to)
	{
		if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to)) return false;

		FlushVault(from);
		if (!_vaults.RenameVault(from, to)) return false;

		_loadedVaults.Remove(from);
		return true;
	}

	/// <summary>Write a vault out if it has unsaved changes — the original's SaveAllModifiedFiles step.</summary>
	private void FlushVault(string name)
	{
		if (VaultModified(name)) SaveVault(name);
	}

	/// <summary>
	/// Drop a vault from both caches and read it back from disk.
	///
	/// This exists because delegating to <see cref="IVaultService.LoadVault"/> made loading CACHED
	/// (<c>GetOrAddAtomic</c>), which is the original's behaviour and right for the UI — but it would
	/// have quietly gutted the save-integrity check, whose whole point is that a second load comes off
	/// the DISK and still shows the move. Without this the check would compare an object with itself
	/// and pass no matter what was written.
	/// </summary>
	public IReadOnlyList<Container> ReloadVault(string name)
	{
		_loadedVaults.Remove(name);
		_session.Vaults.TryRemove(_paths.GetVaultFile(name), out _);
		return LoadVault(name);
	}

	// --- Bag tab export/import + icon copy/paste, and character duplicate/archive ---------------

	/// <summary>Serialize ONE bag as the sharable JSON the original's "Export Tab" produces.</summary>
	public string ExportTabJson(string vaultName, int bagIndex)
	{
		if (!_loadedVaults.TryGetValue(vaultName, out var vault)) return null;
		var sack = vault.GetSack(bagIndex);
		return sack is null ? null : _exchange.SerializeSackCollection(sack, bagIndex);
	}

	/// <summary>Import items from JSON into a bag — the original's "Import Tab from file".</summary>
	public int ImportTabInto(string vaultName, int bagIndex, string json)
	{
		if (!_loadedVaults.TryGetValue(vaultName, out var vault) || string.IsNullOrWhiteSpace(json)) return 0;
		var sack = vault.GetSack(bagIndex);
		if (sack is null) return 0;

		var result = _exchange.ImportFromJson(json);
		var items = result?.Items ?? (result?.SackItems?.Values.SelectMany(v => v).ToList() ?? new List<Item>());
		int placed = 0;
		foreach (var item in items)
		{
			var (x, y) = ItemEditLogic.FindOpenCells(sack, 18, 20, item.Width, item.Height);
			if (x < 0) continue;
			item.PositionX = x; item.PositionY = y;
			sack.AddItem(item);
			placed++;
		}
		if (placed > 0) { EnsureDbData(sack); sack.IsModified = true; }
		return placed;
	}

	/// <summary>Copy a bag's icon config — the original's "Copy Icon".</summary>
	public void CopyBagIcon(string vaultName, int bagIndex)
	{
		if (!_loadedVaults.TryGetValue(vaultName, out var vault)) return;
		var sack = vault.GetSack(bagIndex);
		if (sack?.BagButtonIconInfo is not null) _session.IconInfoCopy = sack.BagButtonIconInfo;
	}

	/// <summary>Whether a "Paste Icon" is available — SessionContext.IconInfoCopied.</summary>
	public bool HasCopiedBagIcon => _session.IconInfoCopied;

	/// <summary>Paste the copied icon config onto a bag — the original's "Paste Icon".</summary>
	public bool PasteBagIcon(string vaultName, int bagIndex)
	{
		if (!_session.IconInfoCopied || !_loadedVaults.TryGetValue(vaultName, out var vault)) return false;
		var sack = vault.GetSack(bagIndex);
		if (sack is null) return false;
		sack.BagButtonIconInfo = _session.IconInfoCopy;
		sack.IsModified = true;
		return true;
	}

	/// <summary>
	/// Duplicate a character on disk — the original's Duplicate Character
	/// (GameFileService.DuplicateCharacterFiles). Refuses a taken name, as it does.
	/// </summary>
	public bool DuplicateCharacter(string name, string newName)
	{
		if (string.IsNullOrWhiteSpace(newName)) return false;
		var save = FindPlayerSave(name);
		if (save is null) return false;
		if (ListCharacters().Any(c => string.Equals(c, newName.Trim(), StringComparison.OrdinalIgnoreCase)))
			return false;

		string newFolder = null;
		try
		{
			newFolder = _gameFiles.DuplicateCharacterFiles(save.Folder, newName.Trim());
			// The copied .chr still carries the ORIGINAL character's name inside it, and that is the
			// name the game reads — so without this the duplicate appears in-game as the character it
			// was copied from. The original renames it in the file immediately after copying
			// (MainForm.Player.cs:370).
			_playerSvc.AlterNameInPlayerFileSave(newName.Trim(), newFolder);
			return true;
		}
		catch
		{
			// Roll the half-made copy back, as the original does, rather than leaving a folder that
			// looks like a character but is not one.
			try { if (newFolder is not null) Directory.Delete(newFolder, true); } catch { }
			return false;
		}
	}

	/// <summary>Archive or unarchive a character — GameFileService.Archive / Unarchive.</summary>
	public bool ArchiveCharacter(string name, bool archive)
	{
		var save = FindPlayerSave(name);
		if (save is null) return false;
		try { return archive ? _gameFiles.Archive(save) : _gameFiles.Unarchive(save); }
		catch { return false; }
	}

	/// <summary>Is this character currently archived? — PlayerSave.IsArchived.</summary>
	public bool IsCharacterArchived(string name) => FindPlayerSave(name)?.IsArchived ?? false;

	/// <summary>
	/// Item import/export (JSON, clipboard, PasteBin) — the reused service the original's export menu
	/// drives. Exposed as-is so the menu can call it directly rather than wrapping every method.
	/// </summary>
	public IItemExchangeService Exchange => _exchange;

	/// <summary>
	/// The Relic Vault restriction, straight from the reused service — artifacts, relics, charms and
	/// formulae only. Exposed so the drop rules can call it without taking a service dependency.
	/// </summary>
	public bool ItemAllowedInStash(Item item, StashType? stashType)
		=> _movement.IsItemValidForStashType(item, stashType);

	/// <summary>
	/// Character tags — the whole feature is <see cref="ITagService"/>'s (config file, assignment
	/// mapping, colours); this only adapts it to the character NAME the combo works with, since the
	/// service keys everything by <c>PlayerSave</c>.
	/// </summary>
	public IReadOnlyList<(string Name, System.Drawing.Color Color)> AllTags()
		=> _tags.Tags.Select(kv => (kv.Key, kv.Value)).ToList();

	/// <summary>Tags currently on a character, or empty when it has none.</summary>
	public IReadOnlyList<string> TagsOf(string characterName)
	{
		var ps = FindPlayerSave(characterName);
		if (ps is null) return Array.Empty<string>();
		_tags.LoadTags(ps);
		return ps.Tags.Keys.ToList();
	}

	public bool AddTag(string tagName) => !string.IsNullOrWhiteSpace(tagName) && _tags.AddTag(tagName.Trim());
	public bool DeleteTag(string tagName) => !string.IsNullOrWhiteSpace(tagName) && _tags.DeleteTag(tagName);

	/// <summary>
	/// Rename a tag and/or repaint it. One call covers both because <see cref="ITagService.UpdateTag"/>
	/// does — the original's colour entry passes the name through unchanged (<c>UpdateTag(text, text, r,
	/// g, b)</c>) and its rename entry keeps the colour, so both are this same call with one half fixed.
	/// The service also rewrites the per-character assignment map on a rename, which is why renaming
	/// must not be done as delete+add.
	/// </summary>
	public bool UpdateTag(string tagNameOld, string tagNameNew, byte r, byte g, byte b)
		=> !string.IsNullOrWhiteSpace(tagNameOld)
		&& !string.IsNullOrWhiteSpace(tagNameNew)
		&& _tags.UpdateTag(tagNameOld, tagNameNew.Trim(), r, g, b);

	public bool SetTag(string characterName, string tagName, bool on)
	{
		var ps = FindPlayerSave(characterName);
		if (ps is null) return false;
		return on ? _tags.AssignTag(ps, tagName) : _tags.UnassignTag(ps, tagName);
	}

	private PlayerSave FindPlayerSave(string characterName)
	{
		if (string.IsNullOrWhiteSpace(characterName)) return null;
		try
		{
			return _playerSvc.GetPlayerSaveList()
				.FirstOrDefault(p => string.Equals(p.Name, characterName, StringComparison.OrdinalIgnoreCase));
		}
		catch { return null; }
	}

	/// <summary>
	/// Re-read an item's database data and drop its cached friendly names — what ForgeItem does after
	/// merging, so the item stops describing what it used to be.
	/// </summary>
	public void RefreshItem(Item item)
	{
		if (item is null) return;
		_items.GetDBData(item);
		_items.InvalidateFriendlyNamesCache(item);
	}

	/// <summary>An empty PlayerInfo — the character editor builds its result on one, as the original does.</summary>
	public PlayerInfo NewPlayerInfo() => new PlayerInfo(_pathIO);

	/// <summary>
	/// The character editor's Masteries group text — port of CharacterEditDialog's mastery fill loop:
	/// one line per active mastery, "&lt;name&gt; : N skills, M points". Built here because it needs the
	/// translation and skill lookups the dialog has no access to (it takes only a PlayerInfo).
	/// </summary>
	public IReadOnlyList<string> MasteryLines(string characterName)
	{
		var result = new List<string>();
		if (!_loadedChars.TryGetValue(characterName, out var c)) return result;
		var pi = c.Player.PlayerInfo;
		if (pi?.ActiveMasteriesRecordNames is null) return result;

		foreach (var rec in pi.ActiveMasteriesRecordNames)
		{
			try
			{
				var recId = rec.ToRecordId();
				var skills = pi.GetSkillsByBaseRecordName(recId);
				int points = skills.Sum(sk => sk.skillLevel);
				var info = _db.GetInfo(recId);
				var name = _tr.TranslateXTag(info.DescriptionTag);
				result.Add($"{name} : {skills.Count()} skills, {points} points");
			}
			catch { /* a mastery that will not resolve is skipped, not shown broken */ }
		}
		return result;
	}

	/// <summary>
	/// Write edited character values back, through the provider's CommitPlayerInfo — the same call
	/// the original's UpdatePlayerInfo makes. Mastery reset is applied first when asked for, with the
	/// released skill points folded back in exactly as the original does.
	/// </summary>
	public bool ApplyCharacterEdit(string characterName, PlayerInfo edited, bool resetMasteries)
	{
		if (edited is null || !_loadedChars.TryGetValue(characterName, out var c)) return false;

		edited.MasteriesResetRequiered = resetMasteries;
		if (edited.MustResetMasteries)
		{
			edited.ResetMasteries();
			edited.SkillPoints += edited.ReleasedSkillPoints;
			edited.Class = string.Empty;
		}

		_players.CommitPlayerInfo(c.Player, edited);
		_loadedCharInfo[characterName] = c.Player.PlayerInfo;
		return true;
	}

	/// <summary>The loaded collection behind a vault name, for export. Null when it was never loaded.</summary>
	public PlayerCollection GetLoadedVault(string name)
		=> name is not null && _loadedVaults.TryGetValue(name, out var pc) ? pc : null;

	/// <summary>
	/// Port of SackPanel.PlayerMeetRequierements: pull the item's requirement variables and ask the
	/// current character whether it satisfies them. An item with no requirements, or no loaded
	/// character to compare against, counts as usable — as it does in the original.
	/// </summary>
	public bool PlayerMeetsRequirements(Item item)
	{
		if (item is null) return true;

		var reqs = _items.GetFriendlyNames(item, FriendlyNamesExtraScopes.Requirements).RequirementVariables;
		var player = _session.CurrentPlayer;
		if (player is null || reqs is null || reqs.Count == 0) return true;

		return player.IsPlayerMeetRequierements(reqs);
	}

	#endregion

	/// <summary>Full tooltip data for an item (name + stat lines). Requires the DB to be loaded.</summary>
	public ToFriendlyNameResult GetFriendlyNames(Item item)
		=> _items.GetFriendlyNames(item, FriendlyNamesExtraScopes.ItemFullDisplay);

	/// <summary>
	/// The same call with the "Filter Extra Info" switch the properties window offers — the original
	/// passes the checkbox straight through to GetFriendlyNames (ItemProperties.LoadProperties).
	/// </summary>
	public ToFriendlyNameResult GetFriendlyNames(Item item, bool filterExtraInfo)
		=> _items.GetFriendlyNames(item, FriendlyNamesExtraScopes.ItemFullDisplay, filterExtraInfo);

	/// <summary>
	/// A relic/charm just reached completion by stacking: roll its completion bonus from the loot
	/// table and refresh the DB data (port of the doStackRelics completion block in SackPanel).
	/// </summary>
	public void CompleteRelic(Item relic)
	{
		// Single implementation, in ItemEditLogic — the context menu completes relics the same way.
		ItemEdit.RollCompletionBonus(relic);
		_items.GetDBData(relic);
	}

	/// <summary>
	/// Drop cached data for items whose contents changed — a stack merge or a forge rewrites the
	/// lines an item shows, and the friendly-name cache lives in the reused item provider.
	/// </summary>
	public void InvalidateSearchText(params Item[] items)
	{
		foreach (var it in items)
			if (it is not null) _items.InvalidateFriendlyNamesCache(it);
	}

	/// <summary>
	/// Put a newly placed or newly created item into the search index — the original's
	/// <c>ItemDatabaseService.TryAddItemToDatabase</c>, called at the end of every put-down
	/// (SackPanel.cs:957, EquipmentPanel.cs:471). Without it an item made by Copy/Duplicate, a set
	/// piece, a crafted artifact or an import could not be found until the whole file was reloaded.
	/// </summary>
	public void RegisterItem(Item item)
	{
		if (item is null) return;
		try { _itemDb.TryAddItemToDatabase(item); } catch { /* the index is a convenience, not the data */ }
	}

	/// <summary>
	/// Take a deleted item out of the search index — the original does this inside DeleteItem
	/// (SackPanel.ContextMenuHandlers.cs:43). Without it the advanced search kept offering items that
	/// no longer exist, and "go to result" jumped to where the item used to be.
	/// </summary>
	public void UnregisterItem(Item item)
	{
		if (item is null) return;
		try { _itemDb.RemoveItemFromDatabase(item); } catch { }
	}

	/// <summary>
	/// Port of SackPanel.UpdateItemLocation (SackPanel.cs:1694): stamp onto <c>Item.Place</c> where the
	/// item now lives, so a search result reports its CURRENT container rather than the one it was
	/// indexed in at load time.
	///
	/// The original knows its own panel's identity; here the sack is looked up among the loaded
	/// collections instead, which keeps every caller down to "item + the sack it landed in".
	/// </summary>
	public void StampPlace(Item item, SackCollection sack)
	{
		if (item?.Place is null || sack is null) return;

		foreach (var entry in _loadedVaults)
		{
			var pc = entry.Value;
			for (int i = 0; i < pc.NumberOfSacks; i++)
			{
				if (!ReferenceEquals(pc.GetSack(i), sack)) continue;
				Stamp(item, SackType.Vault, _paths.GetVaultFile(entry.Key), pc.PlayerName ?? entry.Key, sack.StashType, i);
				return;
			}
		}

		foreach (var entry in _loadedChars)
		{
			var pc = entry.Value.Player;
			if (pc.EquipmentSack is not null && ReferenceEquals(pc.EquipmentSack, sack))
			{
				Stamp(item, SackType.Equipment, entry.Value.File, pc.PlayerName ?? entry.Key,
					sack.StashType, BagIdConstants.BAGID_EQUIPMENTPANEL);
				return;
			}

			for (int i = 0; i < pc.NumberOfSacks; i++)
			{
				if (!ReferenceEquals(pc.GetSack(i), sack)) continue;
				Stamp(item, SackType.Player, entry.Value.File, pc.PlayerName ?? entry.Key, sack.StashType, i);
				return;
			}
		}

		foreach (var entry in _loadedStashes)
		{
			var st = entry.Value.Stash;
			if (!ReferenceEquals(st.Sack, sack)) continue;
			Stamp(item, SackType.Stash, entry.Value.File, st.PlayerName ?? entry.Key, sack.StashType,
				sack.StashType.HasValue ? (int)sack.StashType.Value : 0);
			return;
		}

		foreach (var entry in new[] { _transferStash, _relicStash })
		{
			if (entry is null || !ReferenceEquals(entry.Value.Stash.Sack, sack)) continue;
			var st = entry.Value.Stash;
			Stamp(item, SackType.Stash, entry.Value.File, st.PlayerName, sack.StashType,
				sack.StashType.HasValue ? (int)sack.StashType.Value : 0);
			return;
		}
	}

	private static void Stamp(Item item, SackType sackType, string path, string name, StashType? stashType, int sackNumber)
	{
		item.Place.SackType = sackType;
		item.Place.Path = path ?? string.Empty;
		item.Place.Name = name ?? string.Empty;
		item.Place.StashType = stashType;
		item.Place.SackNumber = sackNumber;
	}

	/// <summary>Make sure every item in a collection has its DB data (icon bytes, info) resolved.</summary>
	private void EnsureDbData(IEnumerable<SackCollection> sacks)
	{
		foreach (var sack in sacks)
			if (sack is not null)
				EnsureDbData(sack);
	}

	private void EnsureDbData(SackCollection sack)
	{
		foreach (var item in sack)
		{
			if (item.baseItemInfo is null)
			{
				try { _items.GetDBData(item); } catch { /* skip unresolved */ }
			}
		}
	}

	#region Demo data (self-contained test vault, no external save needed)

	/// <summary>
	/// Build a real vault file from live database items and write it to <see cref="VaultFolder"/>.
	/// Lets us exercise the full load → grid → icons → tooltips path with zero external save files.
	/// Returns the vault name.
	/// </summary>
	public string SynthesizeDemoVault(string vaultName = "Demo Vault", int itemCount = 60, int skip = 0)
	{
		var picked = PickDisplayableItems(itemCount, skip);

		// Simple shelf packer into an 18-wide grid (the original vault sack is 18x20).
		var placed = new List<ItemDto>();
		int cursorX = 0, cursorY = 0, shelfHeight = 0;
		const int cols = 18;
		foreach (var (id, w, h) in picked)
		{
			if (cursorX + w > cols)
			{
				cursorX = 0;
				cursorY += shelfHeight;
				shelfHeight = 0;
			}
			placed.Add(new ItemDto
			{
				baseName = id,
				prefixName = null,
				suffixName = null,
				relicName = null,
				relicBonus = null,
				relicName2 = null,
				relicBonus2 = null,
				seed = 0,
				stackSize = 1,
				pointX = cursorX,
				pointY = cursorY,
				width = w,
				height = h,
			});
			cursorX += w;
			shelfHeight = Math.Max(shelfHeight, h);
		}

		// A real vault has 12 bags; put the demo items in bag 1 and leave the rest empty so the
		// vault's bag-tab row matches the original.
		var sacks = new List<SackDto> { new() { iconinfo = null, items = placed } };
		while (sacks.Count < 12) sacks.Add(new SackDto { iconinfo = null, items = new List<ItemDto>() });

		var dto = new VaultDto
		{
			disabledtooltip = new List<int>(),
			currentlyFocusedSackNumber = 0,
			currentlySelectedSackNumber = 0,
			sacks = sacks,
		};

		File.WriteAllText(_paths.GetVaultFile(vaultName), JsonSerializer.Serialize(dto, _json), Encoding.UTF8);
		return vaultName;
	}

	/// <summary>
	/// Pick a VARIED set of real items for the demo vault: group item records by category
	/// (<c>records\item\&lt;category&gt;\…</c> — weapons, armour, rings, potions, relics, charms,
	/// scrolls, artifacts…) and round-robin across categories so the vault looks like a real mixed
	/// stash, not one type. Only the chosen candidates get their texture decoded (fast).
	/// </summary>
	private List<(string Id, int W, int H)> PickDisplayableItems(int max, int skip = 0)
	{
		var result = new List<(string, int, int)>();
		var db = (Database)_db;
		var arz = db.ArzFileIT ?? db.ArzFile;
		if (arz is null) return result;

		// 1) Bucket candidate record ids by category (no decoding yet).
		var byCategory = new Dictionary<string, List<RecordId>>(StringComparer.OrdinalIgnoreCase);
		foreach (var key in arz.Keys)
		{
			var norm = key.Normalized;
			if (!norm.StartsWith("records\\item", StringComparison.OrdinalIgnoreCase)) continue;
			if (norm.Contains("\\default\\", StringComparison.OrdinalIgnoreCase)) continue;
			var segs = norm.Split('\\');
			if (segs.Length < 4) continue;
			var category = segs[2];
			if (!byCategory.TryGetValue(category, out var list)) { list = new(); byCategory[category] = list; }
			if (list.Count < 60) list.Add(key);
		}

		// 2) Round-robin across categories → an interleaved, varied candidate order.
		var cats = byCategory.Keys.OrderBy(c => c).ToList();
		var candidates = new List<RecordId>();
		for (int i = 0; ; i++)
		{
			bool any = false;
			foreach (var c in cats)
			{
				var list = byCategory[c];
				if (i < list.Count) { candidates.Add(list[i]); any = true; }
			}
			if (!any) break;
		}

		// 3) Decode candidates in order, keeping the ones with a real icon.
		int found = 0;
		foreach (var key in candidates)
		{
			if (result.Count >= max) break;
			try
			{
				var item = new Item { BaseItemId = key };
				_items.GetDBData(item);
				if (item.baseItemInfo is null || item.TexImage is not { Length: > 0 })
					continue;

				using var img = AvaloniaImageConverter.DecodeTex(item.TexImage);
				if (img is null) continue;
				int w = Math.Max(1, (int)Math.Round(img.Width / (double)ItemIconRenderer.ItemUnitSize));
				int h = Math.Max(1, (int)Math.Round(img.Height / (double)ItemIconRenderer.ItemUnitSize));

				if (found++ < skip) continue; // page past earlier picks for a different-looking vault
				result.Add((key.Raw, w, h));
			}
			catch { /* skip */ }
		}
		return result;
	}

	#endregion
}
