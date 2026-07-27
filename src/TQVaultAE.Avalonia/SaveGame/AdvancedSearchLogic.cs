using System;
using System.Collections.Generic;
using System.Linq;
using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Application.DTOs;
using TQVaultAE.Application.Results;
using TQVaultAE.Domain.Entities;
using TQVaultAE.Domain.Helpers;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia.SaveGame;

/// <summary>
/// The advanced search: the sixteen filter categories the original's SearchDialogAdvanced offers,
/// and the rule that turns the ticked ones into results.
///
/// The search ENGINE is not rebuilt. <see cref="IItemDatabaseService.ItemDatabase"/> is the flat
/// list of every item across every loaded vault, character and stash — filled while those load —
/// and <see cref="IItemDatabaseService.ExecuteAdvancedSearch"/> applies the quick filters and the
/// requirement ranges. What lives here is only what lived inside the original's window: the
/// grouping that builds each category's list, and the AND/OR combination.
///
/// Each category is a straight port of the matching Populate* method, including which items it
/// considers, which field it groups by and how that field is cleaned — those differ per category
/// (some use RemoveAllTQTags, prefix names use TQCleanup) and they are kept as written.
/// </summary>
public sealed class AdvancedSearchLogic
{
	private readonly IItemDatabaseService _db;

	public AdvancedSearchLogic(IItemDatabaseService db) => _db = db;

	/// <summary>How ticked filters combine — the original's Operator combo.</summary>
	public enum Combine { And, Or }

	/// <summary>One tickable value inside a category, with the items it matches.</summary>
	public sealed record FilterValue(string Display, IReadOnlyList<SearchResult> Matches)
	{
		public override string ToString() => $"{Display} ({Matches.Count})";
	}

	/// <summary>One category of filters, e.g. "Rarity" or "Vaults".</summary>
	public sealed record FilterCategory(string Title, IReadOnlyList<FilterValue> Values);

	/// <summary>
	/// The search-term filter — port of MakeSearchTermBoxItem. The typed text becomes one more
	/// filter alongside the ticked ones, combined by the same operator, so text and facets narrow
	/// together in one dialog. Regex is detected the original's way (IsTQVaultSearchRegEx) and the
	/// matching itself is <see cref="IItemDatabaseService.FullTextSearch"/>, reused as-is.
	/// </summary>
	public FilterValue TextFilter(string text)
	{
		text = text?.Trim();
		if (string.IsNullOrWhiteSpace(text)) return null;

		var (isRegex, _, _, regexIsValid) = StringHelper.IsTQVaultSearchRegEx(text);
		var hits = _db.FullTextSearch(text, isRegex && regexIsValid);
		return new FilterValue(text, hits.ToList());
	}

	/// <summary>Total items the search can see — the original prints this beside its Apply button.</summary>
	public int ItemCount => _db.ItemDatabase.Count;

	/// <summary>
	/// Every item in the database needs its friendly names resolved before it can be grouped by
	/// them. The original does this on a background worker behind a progress bar (InitItemDatabase),
	/// in parallel, and then drops entries whose name came back empty — "zombies", its word, records
	/// that no longer resolve. Same here.
	/// </summary>
	public int Prepare()
	{
		var items = _db.ItemDatabase.ToList();
		System.Threading.Tasks.Parallel.ForEach(items, item =>
		{
			try { item.LazyLoad(); } catch { /* a broken record must not stop the rest */ }
		});

		var valid = items.Where(i => !string.IsNullOrWhiteSpace(i.ItemName)).ToList();
		_db.ResetAllItemDatabase(valid);
		return valid.Count;
	}

	/// <summary>
	/// The sixteen categories, in the original's own order of population. A category with no values
	/// is dropped rather than shown empty.
	/// </summary>
	public IReadOnlyList<FilterCategory> BuildCategories()
	{
		var all = _db.ItemDatabase.ToList();

		var categories = new List<FilterCategory>
		{
			// Characters: player and equipment sacks, grouped by the character they belong to.
			Group("Characters", all.Where(i => i.SackType is SackType.Player or SackType.Equipment),
				i => i.ContainerName),

			Group(TQRes.GlobalType, all,
				i => (i.FriendlyNames?.BaseItemInfoClass ?? i.FriendlyNames?.Item?.ItemClass).Clean()),

			// Rarity is offered for equipment only — the original lists the six styles explicitly.
			Group(TQRes.GlobalRarity,
				all.Where(i => EquipmentOnly.Contains(i.ItemStyle)),
				i => i.FriendlyNames?.BaseItemRarity.Clean()),

			Group(TQRes.GlobalStyle, all, i => i.FriendlyNames?.BaseItemInfoStyle.Clean()),
			Group(TQRes.ResultsQuality, all, i => i.FriendlyNames?.BaseItemInfoQuality.Clean()),

			// Vaults: vault sacks grouped by vault name.
			Group(TQRes.GlobalVaults, all.Where(i => i.SackType == SackType.Vault), i => i.ContainerName),

			// Socketed relics / charms: an item can hold two, and which of the pair is a charm
			// rather than a relic decides which category it lands in — the original's
			// PopulateWithRelic / PopulateWithCharm conditions, kept as written.
			Flatten(TQRes.SearchHavingRelic,
				all.Where(i => Socketed(i, charm: false)),
				i => RelicDescriptions(i)),
			Flatten(TQRes.SearchHavingCharm,
				all.Where(i => Socketed(i, charm: true)),
				i => RelicDescriptions(i)),

			Group(TQRes.GlobalOrigin, all, i => i.Item?.BaseItemId.Dlc.ToString()),

			// Set items, grouped by the translated set name.
			Group(TQRes.SearchSetItem, all.Where(i => i.FriendlyNames?.ItemSet is not null),
				i => SetName(i)),

			// Attribute categories: one item can carry many, so these flatten first.
			Flatten(ItemAttributeTitle, all, i => i.FriendlyNames?.AttributesAll),
			Flatten(TQRes.GlobalBaseAttribute, all, i => i.FriendlyNames?.BaseAttributes),

			Group(TQRes.GlobalPrefixName, all, i => i.FriendlyNames?.PrefixInfoDescription.CleanPrefix()),
			Flatten(TQRes.GlobalPrefix, all, i => i.FriendlyNames?.PrefixAttributes),

			Group(TQRes.GlobalSuffixName, all, i => i.FriendlyNames?.SuffixInfoDescription.Clean()),
			Flatten(TQRes.GlobalSuffix, all, i => i.FriendlyNames?.SuffixAttributes),
		};

		return categories.Where(c => c.Values.Count > 0).ToList();
	}

	private static readonly ItemStyle[] EquipmentOnly =
	{
		ItemStyle.Broken, ItemStyle.Mundane, ItemStyle.Common,
		ItemStyle.Rare, ItemStyle.Epic, ItemStyle.Legendary,
	};

	/// <summary>"Item Attribute" — the category has no string of its own in the resources.</summary>
	private const string ItemAttributeTitle = "Item Attribute";

	/// <summary>
	/// Does this item hold a socketed CHARM (or, with <paramref name="charm"/> false, a relic)?
	/// Straight from PopulateWithRelic / PopulateWithCharm: either slot counts, and the slot's own
	/// IsRelicNCharm flag decides which of the two it is.
	/// </summary>
	private static bool Socketed(SearchResult r, bool charm)
	{
		var itm = r.FriendlyNames?.Item;
		if (itm is null) return false;
		return (itm.HasRelicOrCharmSlot1 && itm.IsRelic1Charm == charm)
			|| (itm.HasRelicOrCharmSlot2 && itm.IsRelic2Charm == charm);
	}

	private static IEnumerable<string> RelicDescriptions(SearchResult r)
	{
		var fn = r.FriendlyNames;
		if (fn is null) yield break;
		yield return fn.RelicInfo1Description;
		yield return fn.RelicInfo2Description;
	}

	private static string SetName(SearchResult r)
	{
		var set = r.FriendlyNames?.ItemSet;
		if (set is null) return null;
		return set.Translations.TryGetValue(set.setName, out var t) ? t.RemoveAllTQTags() : null;
	}

	/// <summary>Group items by one value each — the shape of most Populate* methods.</summary>
	private static FilterCategory Group(string title, IEnumerable<SearchResult> items, Func<SearchResult, string> key)
	{
		var values = items
			.Select(i => (Key: Safe(key, i), Item: i))
			.Where(p => !string.IsNullOrWhiteSpace(p.Key))
			.GroupBy(p => p.Key)
			.OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
			.Select(g => new FilterValue(g.Key, g.Select(p => p.Item).Distinct().ToList()))
			.ToList();

		return new FilterCategory(title, values);
	}

	/// <summary>Group items by MANY values each (attribute lists) — the "from att in ..." shape.</summary>
	private static FilterCategory Flatten(string title, IEnumerable<SearchResult> items,
		Func<SearchResult, IEnumerable<string>> keys)
	{
		var pairs = new List<(string Key, SearchResult Item)>();
		foreach (var item in items)
		{
			IEnumerable<string> attributes;
			try { attributes = keys(item); } catch { continue; }
			if (attributes is null) continue;

			foreach (var att in attributes)
			{
				if (string.IsNullOrWhiteSpace(att)) continue;
				pairs.Add((att.RemoveAllTQTags().Trim(), item));
			}
		}

		var values = pairs
			.Where(p => !string.IsNullOrWhiteSpace(p.Key))
			.GroupBy(p => p.Key)
			.OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
			.Select(g => new FilterValue(g.Key, g.Select(p => p.Item).Distinct().ToList()))
			.ToList();

		return new FilterCategory(title, values);
	}

	private static string Safe(Func<SearchResult, string> key, SearchResult item)
	{
		try { return key(item); } catch { return null; }
	}

	/// <summary>
	/// Combine the ticked filters and run the engine — the original's Sync_SelectedFilters tail.
	/// AND intersects every filter's matches, OR unions them; then the quick filters and the
	/// requirement ranges are applied by <see cref="IItemDatabaseService.ExecuteAdvancedSearch"/>,
	/// which is the reused implementation and is not duplicated here.
	/// </summary>
	public IReadOnlyList<SearchResult> Run(IReadOnlyList<FilterValue> selected, Combine op, AdvancedSearchRequest quick)
	{
		if (selected is null || selected.Count == 0) return Array.Empty<SearchResult>();

		IReadOnlyList<SearchResult> initial;
		if (op == Combine.And)
		{
			var set = new HashSet<SearchResult>(selected[0].Matches);
			foreach (var f in selected.Skip(1)) set.IntersectWith(f.Matches);
			initial = set.ToList();
		}
		else
			initial = selected.SelectMany(f => f.Matches).Distinct().ToList();

		return _db.ExecuteAdvancedSearch(new AdvancedSearchRequest
		{
			InitialResults = initial,
			HasPrefix = quick.HasPrefix,
			HasSuffix = quick.HasSuffix,
			HasRelic = quick.HasRelic,
			HasCharm = quick.HasCharm,
			IsSetItem = quick.IsSetItem,
			MinLevel = quick.MinLevel,
			MaxLevel = quick.MaxLevel,
			MinStrength = quick.MinStrength,
			MaxStrength = quick.MaxStrength,
			MinDexterity = quick.MinDexterity,
			MaxDexterity = quick.MaxDexterity,
			MinIntelligence = quick.MinIntelligence,
			MaxIntelligence = quick.MaxIntelligence,
		});
	}
}

internal static class SearchTextHelpers
{
	/// <summary>RemoveAllTQTags + Trim, the cleaning most categories use.</summary>
	public static string Clean(this string s)
		=> string.IsNullOrWhiteSpace(s) ? null : s.RemoveAllTQTags().Trim();

	/// <summary>Prefix names use TQCleanup in the original, not RemoveAllTQTags.</summary>
	public static string CleanPrefix(this string s)
		=> string.IsNullOrWhiteSpace(s) ? null : s.TQCleanup().Trim();
}
