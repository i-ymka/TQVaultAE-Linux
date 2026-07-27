using System;
using System.Collections.Generic;
using System.Linq;
using TQVaultAE.Application.Contracts.Providers;
using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Domain.Entities;
using TQVaultAE.Domain.Helpers;

namespace TQVaultAE.Avalonia.SaveGame;

/// <summary>
/// The item context-menu operations, kept out of the UI so they can be checked headlessly — the
/// same split ForgeLogic uses.
///
/// Nothing here reimplements game rules. The affix tables, the set-piece list, artifact crafting
/// and relic removal all come from <see cref="IItemProvider"/>; applying an affix is what the
/// original's handlers do (SackPanel.ContextMenuHandlers.cs:352-437): set the id, take the Info
/// from the database, mark item and sack modified, drop the cached names.
/// </summary>
public sealed class ItemEditLogic
{
	private readonly IItemProvider _items;
	private readonly IDatabase _db;
	private readonly ITranslationService _tr;
	private readonly TQVaultAE.Config.UserSettings _settings;

	public ItemEditLogic(IItemProvider items, IDatabase db, ITranslationService tr, TQVaultAE.Config.UserSettings settings)
	{
		_items = items;
		_db = db;
		_tr = tr;
		_settings = settings;
	}

	/// <summary>
	/// One affix on offer. <paramref name="Text"/> is the by-NAME label; the pieces are kept
	/// alongside it so the menu can relabel and regroup by EFFECT without going back to the database
	/// (the original's BuildAffixesMenuItems does the same projection over the same fields).
	/// </summary>
	public sealed record AffixChoice(RecordId Id, string Text, bool Unknown,
		string Name = null, string Effect = null, string Number = null,
		double WeightPercent = 0, string DlcSuffix = null)
	{
		/// <summary>The by-effect label: "Effect : (n) Name (weight) Dlc" — ContextMenu.cs:648-655.</summary>
		public string EffectText => string.Format("{0} : ({1}) {2} ({3:p2}) {4}",
			Effect, Number, Name, WeightPercent, DlcSuffix).TrimEnd();
	}

	/// <summary>
	/// Group the affix menus by effect instead of by name — the original's
	/// "Display affixes by effect / by name" toggle (SackPanel.ContextMenu.cs:592-616). Static there
	/// and static here: it is a view preference that applies to every menu, not to one item.
	/// </summary>
	public static bool DisplayAffixesByEffect { get; set; }

	/// <summary>
	/// Prefixes and suffixes offered for an item, exactly as AddPrefixSuffixMenuItems decides:
	/// only armour, weapons/shields and jewellery have affixes at all, and with
	/// <c>EnableEpicLegendaryAffixes</c> an epic or legendary item is offered EVERY affix its gear
	/// type can carry instead of only the ones its own record lists.
	/// </summary>
	/// <remarks>
	/// BROKEN is a third group, not a curiosity: the provider returns Broken / Prefix / Suffix and the
	/// original builds a menu for each (ContextMenu.cs:499-537), applying a Broken affix through the
	/// same handler as a prefix — a broken affix IS a prefix, so all three groups are returned.
	/// </remarks>
	public (IReadOnlyList<AffixChoice> Broken, IReadOnlyList<AffixChoice> Prefix, IReadOnlyList<AffixChoice> Suffix) AffixesFor(Item item)
	{
		var none = (Array.Empty<AffixChoice>() as IReadOnlyList<AffixChoice>,
					Array.Empty<AffixChoice>() as IReadOnlyList<AffixChoice>,
					Array.Empty<AffixChoice>() as IReadOnlyList<AffixChoice>);
		if (item is null) return none;
		if (!(item.IsArmor || item.IsWeaponShield || item.IsJewellery)) return none;

		ItemAffixes affixes;
		if (_settings.EnableEpicLegendaryAffixes && (item.Rarity == Rarity.Epic || item.Rarity == Rarity.Legendary))
			affixes = _items.GetAllAvailableAffixes(item.GearType);
		else
			affixes = _items.GetItemAffixes(item.BaseItemId);

		if (affixes is null) return none;

		return (Flatten(affixes.Broken), Flatten(affixes.Prefix), Flatten(affixes.Suffix));
	}

	/// <summary>
	/// Flatten the DLC → loot-table → entry nesting the provider returns into a plain list, and
	/// label each entry the way the original does: the translated affix name, its variant number
	/// and the DLC suffix, so two affixes with the same name stay distinguishable.
	/// </summary>
	private IReadOnlyList<AffixChoice> Flatten(
		System.Collections.ObjectModel.ReadOnlyDictionary<GameDlc, System.Collections.ObjectModel.ReadOnlyCollection<LootTableCollection>> byDlc)
	{
		var result = new List<AffixChoice>();
		if (byDlc is null) return result;

		foreach (var (dlc, tables) in byDlc)
		{
			foreach (var table in tables)
			{
				foreach (var entry in table)
				{
					var id = entry.Key;
					var value = entry.Value;
					// Label format straight from the original's affix projection
					// (SackPanel.ContextMenu.cs:483-489): translated name, the record's pretty file
					// name, the roll weight as a percentage, then the DLC suffix. The weight is the
					// point — it is how the user tells a common affix from a rare one.
					var text = string.Format("{0} : {1} ({2:p2}) {3}"
						, value.LootRandomizer.Translation
						, id.PrettyFileName
						, value.WeightPercent
						, id.Dlc.GetSuffix());

					var exploded = id.PrettyFileNameExploded;
					result.Add(new AffixChoice(id, text.TrimEnd(), value.LootRandomizer.Unknown,
						Name: value.LootRandomizer.Translation,
						Effect: exploded.Effect,
						Number: exploded.Number,
						WeightPercent: value.WeightPercent,
						DlcSuffix: id.Dlc.GetSuffix()));
				}
			}
		}

		return result
			.GroupBy(a => a.Id.Raw)
			.Select(g => g.First())
			.OrderBy(a => a.Text, StringComparer.CurrentCultureIgnoreCase)
			.ToList();
	}

	/// <summary>Set or clear an item's prefix — ChangePrefixItemClicked / RemovePrefixItemClicked.</summary>
	public bool SetPrefix(Item item, SackCollection sack, RecordId affix)
	{
		if (item is null) return false;
		if (item.prefixID == affix) return false;

		item.prefixID = affix;
		item.prefixInfo = affix == RecordId.Empty ? null : _db.GetInfo(affix);
		Touch(item, sack);
		return true;
	}

	/// <summary>Set or clear an item's suffix — ChangeSuffixItemClicked / RemoveSuffixItemClicked.</summary>
	public bool SetSuffix(Item item, SackCollection sack, RecordId affix)
	{
		if (item is null) return false;
		if (item.suffixID == affix) return false;

		item.suffixID = affix;
		item.suffixInfo = affix == RecordId.Empty ? null : _db.GetInfo(affix);
		Touch(item, sack);
		return true;
	}

	/// <summary>
	/// The other set pieces this item belongs to, for the original's "create the rest of the set"
	/// submenu (AddItemSetMenuItems). The current piece is left out, as it is there.
	/// </summary>
	public IReadOnlyList<(RecordId Id, string Name)> SetPieces(Item item)
	{
		var result = new List<(RecordId, string)>();
		if (item is null) return result;

		var set = _items.GetSetItems(item);
		if (set?.setMembers is null) return result;

		foreach (var piece in set.setMembers)
		{
			var id = piece.Key.ToRecordId();
			if (item.BaseItemId == id) continue;
			if (piece.Value is null) continue;

			string name;
			try { name = _tr.TranslateXTag(piece.Value.DescriptionTag); }
			catch { name = piece.Key; }
			result.Add((id, string.IsNullOrWhiteSpace(name) ? piece.Key : name));
		}

		return result.OrderBy(p => p.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
	}

	/// <summary>
	/// Build another piece of the set — NewSetItemClicked. The original makes a fresh item from the
	/// chosen record and fills it from the database; it does not clone the focused one.
	/// </summary>
	public Item CreateSetPiece(Item focusedItem, RecordId pieceId)
	{
		if (focusedItem is null || pieceId == RecordId.Empty) return null;
		// MakeEmptyCopy, as NewSetItemClicked does — a fresh piece derived from the focused item,
		// not a clone of it.
		var newItem = focusedItem.MakeEmptyCopy(pieceId);
		_items.GetDBData(newItem);
		return newItem;
	}

	/// <summary>
	/// Pull a socketed relic/charm back out of an item — ItemProvider.RemoveRelic1 / RemoveRelic2,
	/// which return the relic so the caller can put it in the hand, as the original does.
	/// </summary>
	public Item RemoveRelic(Item item, SackCollection sack, int slot)
	{
		if (item is null) return null;
		var relic = slot == 1 ? _items.RemoveRelic1(item) : _items.RemoveRelic2(item);
		Touch(item, sack);
		return relic;
	}

	/// <summary>
	/// Roll a completion bonus off the item's loot table — the weighted walk the original does in
	/// three places (relic/charm completion, artifact crafting, and stack completion). One copy
	/// here; SaveGameService.CompleteRelic calls into it rather than keeping a second.
	/// </summary>
	public void RollCompletionBonus(Item item, bool alsoSetInfo = false)
	{
		if (item is null) return;
		try
		{
			float randPercent = (float)Item.GenerateSeed() / 0x7fff;
			var table = _items.BonusTableRelicOrArtifact(item);
			if (table is null || table.Length == 0) return;

			int i = table.Length;
			foreach (var e1 in table)
			{
				i--;
				if (randPercent <= e1.Value.WeightPercent || i == 0)
				{
					item.RelicBonusId = e1.Key;
					if (alsoSetInfo)
					{
						item.RelicBonusInfo = _db.GetInfo(e1.Key);
						item.IsModified = true;
					}
					break;
				}
				randPercent -= e1.Value.WeightPercent;
			}
		}
		catch { /* the bonus is best-effort; the item itself is already correct */ }
	}

	/// <summary>
	/// "Complete Relic" / "Complete Charm" — the original fills the stack to 10 and rolls the
	/// completion bonus (SackPanel.ContextMenuHandlers.cs:634-660). 10 is its number, not a guess.
	/// </summary>
	public void CompleteRelicOrCharm(Item item, SackCollection sack)
	{
		if (item is null) return;
		item.Number = 10;
		RollCompletionBonus(item);
		_items.GetDBData(item);
		Touch(item, sack);
	}

	/// <summary>
	/// "Craft Artifact" — ItemProvider.CraftArtifact plus the completion-bonus roll the original
	/// runs on the result (SackPanel.ContextMenuHandlers.cs:668-690).
	/// </summary>
	public Item CraftArtifact(Item formula)
	{
		if (formula is null) return null;
		var artifact = _items.CraftArtifact(formula);
		RollCompletionBonus(artifact, alsoSetInfo: true);
		return artifact;
	}

	/// <summary>
	/// Port of SackPanel.FindOpenCells (SackPanel.Geometry.cs:24-43): the first cell where an item of
	/// this size fits, scanning columns outer and rows inner, skipping past the height of whatever
	/// blocks a cell. Returns (-1,-1) when there is no room, which is the original's sentinel.
	/// </summary>
	public static (int X, int Y) FindOpenCells(SackCollection sack, int cols, int rows, int width, int height)
	{
		for (int j = 0; j < cols - width + 1; ++j)
		{
			for (int k = 0; k < rows; ++k)
			{
				var found = ItemsIn(sack, j, k, width, height);
				if (found.Count == 0 && width + j <= cols)
				{
					if (k + height <= rows) return (j, k);
				}
				else if (found.Count > 0)
					k += found[0].Height - 1;
			}
		}
		return (-1, -1);
	}

	/// <summary>Items intersecting a cell rectangle — SackPanel.FindAllItems, on a bare sack.</summary>
	private static List<Item> ItemsIn(SackCollection sack, int x, int y, int w, int h)
	{
		var hits = new List<Item>();
		if (sack is null) return hits;

		foreach (var item in sack)
		{
			if (item is null) continue;
			if (item.PositionX + item.Width <= x || item.PositionX >= x + w) continue;
			if (item.PositionY + item.Height <= y || item.PositionY >= y + h) continue;
			hits.Add(item);
		}
		return hits;
	}

	/// <summary>
	/// "Merge Bag" — port of SackPanel.MergeSack plus the placement half of the auto-move it drives
	/// (MainForm.AutoMoveItemToPanel): every item of the source sack, ordered by
	/// <c>((height*3 + width)*100) + ItemGroup</c> DESCENDING as the original orders them, is offered
	/// to the destination; each one goes wherever <see cref="FindOpenCells"/> says it fits, and one
	/// that does not fit stays where it is — the original cancels that item's move rather than
	/// dropping it.
	///
	/// The big-items-first ordering is the reason this packs at all: place the small ones first and
	/// the large ones have nowhere left to go.
	/// </summary>
	/// <returns>How many items moved, and how many had to stay behind.</returns>
	public (int Moved, int Left) MergeSack(SackCollection source, SackCollection destination, int cols, int rows)
	{
		if (source is null || destination is null || ReferenceEquals(source, destination)) return (0, 0);

		var ordered = source
			.Where(i => i is not null)
			.OrderByDescending(i => (((i.Height * 3) + i.Width) * 100) + i.ItemGroup)
			.ToList();

		int moved = 0, left = 0;
		foreach (var item in ordered)
		{
			if (!AllowedIn(item, destination)) { left++; continue; }

			var (x, y) = FindOpenCells(destination, cols, rows, item.Width, item.Height);
			if (x < 0) { left++; continue; }

			source.RemoveItem(item);
			item.PositionX = x;
			item.PositionY = y;
			destination.AddItem(item);
			item.IsModified = true;
			moved++;
		}

		if (moved > 0)
		{
			source.IsModified = true;
			destination.IsModified = true;
		}
		return (moved, left);
	}

	/// <summary>
	/// Split a stack — port of the Split handler: pull all but one out into a new item for the hand
	/// (Item.PopAllButOneItem), leaving one behind. Only stacks with more than one do anything.
	/// </summary>
	public Item Split(Item item, SackCollection sack)
	{
		if (item is null || !item.DoesStack || item.Number <= 1) return null;
		var popped = item.PopAllButOneItem();
		Touch(item, sack);
		return popped;
	}

	/// <summary>One choice on a "change bonus" submenu: the bonus record and its readable name.</summary>
	public sealed record BonusChoice(RecordId Id, string Text);

	private IReadOnlyList<BonusChoice> BonusList(LootTableCollection table)
	{
		var result = new List<BonusChoice>();
		if (table is null) return result;
		foreach (var entry in table)
		{
			var id = entry.Key;
			var name = entry.Value?.LootRandomizer?.Translation;
			if (string.IsNullOrWhiteSpace(name)) name = id.PrettyFileName;
			result.Add(new BonusChoice(id, $"{name} ({entry.Value.WeightPercent:p2})"));
		}
		return result
			.GroupBy(b => b.Id.Raw).Select(g => g.First())
			.OrderBy(b => b.Text, StringComparer.CurrentCultureIgnoreCase).ToList();
	}

	/// <summary>
	/// The completion bonuses a relic or artifact can take — the original's "Change Bonus" menu
	/// (BonusTableRelicOrArtifact). Empty when the item has no such table.
	/// </summary>
	public IReadOnlyList<BonusChoice> RelicArtifactBonuses(Item item)
		=> item is null ? Array.Empty<BonusChoice>() : BonusList(_items.BonusTableRelicOrArtifact(item));

	/// <summary>Set a relic/artifact's completion bonus — ChangeBonusItemClicked.</summary>
	public bool SetRelicArtifactBonus(Item item, SackCollection sack, RecordId bonus)
	{
		if (item is null || item.RelicBonusId == bonus) return false;
		item.RelicBonusId = bonus;
		item.RelicBonusInfo = _db.GetInfo(bonus);
		Touch(item, sack);
		return true;
	}

	/// <summary>
	/// The two socketed-relic bonus tables (slot 1 and slot 2) — the original's per-socket "Change
	/// Bonus" menus (BonusTableSocketedRelic). Either list is empty when that slot has no table.
	/// </summary>
	public (IReadOnlyList<BonusChoice> Slot1, IReadOnlyList<BonusChoice> Slot2) SocketedBonuses(Item item)
	{
		if (item is null || !_items.BonusTableSocketedRelic(item, out var t1, out var t2))
			return (Array.Empty<BonusChoice>(), Array.Empty<BonusChoice>());
		return (BonusList(t1), BonusList(t2));
	}

	/// <summary>Set a socketed relic's completion bonus — ChangeSocketedBonusItemClicked (slot 1 or 2).</summary>
	public bool SetSocketedBonus(Item item, SackCollection sack, int slot, RecordId bonus)
	{
		if (item is null) return false;
		if (slot == 1)
		{
			if (item.RelicBonusId == bonus) return false;
			item.RelicBonusId = bonus;
			item.RelicBonusInfo = _db.GetInfo(bonus);
		}
		else
		{
			if (item.RelicBonus2Id == bonus) return false;
			item.RelicBonus2Id = bonus;
			item.RelicBonus2Info = _db.GetInfo(bonus);
		}
		Touch(item, sack);
		return true;
	}

	/// <summary>
	/// Move one item into another sack — the item half of the original's Auto Move. It lands wherever
	/// <see cref="FindOpenCells"/> says it fits (same placement Merge Bag uses); if it does not fit,
	/// nothing moves and false is returned, rather than dropping it.
	/// </summary>
	public bool MoveItemTo(Item item, SackCollection from, SackCollection to, int cols, int rows)
	{
		if (item is null || from is null || to is null || ReferenceEquals(from, to)) return false;
		if (!AllowedIn(item, to)) return false;

		var (x, y) = FindOpenCells(to, cols, rows, item.Width, item.Height);
		if (x < 0) return false;

		from.RemoveItem(item);
		item.PositionX = x;
		item.PositionY = y;
		to.AddItem(item);
		item.IsModified = true;
		from.IsModified = true;
		to.IsModified = true;
		return true;
	}

	/// <summary>
	/// May this item live in that sack? Today the only restriction is the Relic Vault (artifacts,
	/// relics, charms and formulae), and it must hold for EVERY route an item can take, not just
	/// drag and drop — the original validates it in the auto-move path too
	/// (MainForm.Panel.cs:293, IsItemValidForPlacement). The check runs for "Move to → Relic Vault",
	/// the quick-move keys and Merge Bag as well as the <see cref="DragLogic"/> path, so a sword
	/// cannot end up in the relic vault.
	///
	/// The rule itself is the reused ItemMovementService's, reached through the same delegate
	/// DragLogic uses, so there is one wiring point and one implementation.
	/// </summary>
	private static bool AllowedIn(Item item, SackCollection sack)
		=> DragLogic.StashTypeCheck is null || DragLogic.StashTypeCheck(item, sack?.StashType);

	private void Touch(Item item, SackCollection sack)
	{
		item.IsModified = true;
		if (sack is not null) sack.IsModified = true;
		_items.GetDBData(item);
		_items.InvalidateFriendlyNamesCache(item);
	}
}
