using System;
using TQVaultAE.Application;
using TQVaultAE.Domain.Entities;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia.SaveGame;

/// <summary>
/// The forge rules from the original's ForgePanel, extracted so they can be asserted headlessly
/// (--verify-forge) instead of only through the UI.
///
/// The original keeps these inside the WinForms panel — there is no forge service to reuse, which is
/// why this is a port rather than a delegation. Everything here mirrors ForgePanel.cs:
/// StrictModeMustBeRelic, RelaxModeMustHaveRelic, StrictRelaxEnforceRelicGearConstraint,
/// MergeItemProperties and HardcoreDeleteMaterialItems.
/// </summary>
public static class ForgeLogic
{
	/// <summary>
	/// The original's four radio modes. Game and Strict behave identically for donor validation;
	/// they are kept apart because the original distinguishes them.
	/// </summary>
	public enum Mode { Game, Strict, Relax, God }

	/// <summary>Which property of a donor is taken. Only God mode may cross the wires.</summary>
	public enum Source { Base, Prefix, Suffix, Relic1, Relic2 }

	public readonly record struct Rejection(bool Rejected, string Reason)
	{
		public static readonly Rejection None = new(false, null);
		public static Rejection Because(string reason) => new(true, reason);
	}

	/// <summary>
	/// What the forge currently holds. The rules are not per-item — the relic-2 constraint reads the
	/// suffix slot, and every prefix/suffix rule compares against the base item — so validation needs
	/// the whole bench, exactly as the original's ForgePanel reads its own fields.
	/// </summary>
	public readonly record struct Bench(Item BaseItem, Item Prefix, Item Suffix, Item Relic1, Item Relic2);

	/// <summary>
	/// Can <paramref name="donor"/> be dropped onto the <paramref name="slot"/> slot?
	///
	/// THE SLOT MATTERS. The original runs a DIFFERENT chain per picture box
	/// (ForgePanel.cs:700-975): the relic slots demand a relic, while the prefix and suffix slots
	/// demand gear that matches the base item on five counts. Each slot is validated with its own
	/// chain, so a legal prefix/suffix donor is not rejected in Game and
	/// Strict mode with "you must select a relic".
	///
	/// <paramref name="levelOf"/> supplies the item's level requirement
	/// (ItemProvider.GetRequirementVariables / KEY_LEVELREQ); when it is null that one Game-mode rule
	/// is skipped rather than guessed.
	/// </summary>
	public static Rejection CanUseAsDonor(Bench bench, Item donor, Mode mode, Source slot, Func<Item, int> levelOf = null)
	{
		if (donor is null)
			return Rejection.Because(TQRes.ForgeMustSelectItemToMerge);

		bool god = mode == Mode.God;
		bool strictish = mode == Mode.Strict || mode == Mode.Game;   // "IsStrictMode || IsGameMode"
		var baseItem = bench.BaseItem;

		// StrictModeNoEpicLegendaryItem — applies to every slot, base included.
		if (strictish && donor.Rarity > Rarity.Rare)
			return Rejection.Because(TQRes.ForgeNoEpicLegendaryAllowed);

		// The base slot's other rules only reset the prefix/suffix slots; they do not refuse the drop
		// (ForgePanel.cs:700-716, where the base branch calls Notify(reset: true) and falls through).
		if (slot == Source.Base)
			return Rejection.None;

		// BaseItemFirst — every non-base slot needs something to forge onto.
		if (baseItem is null)
			return Rejection.Because(TQRes.ForgeMustSelectBaseItemFirst);

		if (slot == Source.Prefix || slot == Source.Suffix)
		{
			// GameModePrefixSuffixMustBeSameBaseItem
			if (mode == Mode.Game)
			{
				var baseId = RecordId.IsNullOrEmpty(baseItem.BaseItemId) ? RecordId.Empty : baseItem.BaseItemId;
				var donorId = RecordId.IsNullOrEmpty(donor.BaseItemId) ? RecordId.Empty : donor.BaseItemId;
				if (donorId != baseId)
					return Rejection.Because(TQRes.ForgeCantUsePrefixSuffixOfAnotherBaseItem);

				// GameModePrefixSuffixMustHaveLevelRequirementLowerThanEqualThanBaseItem
				if (levelOf is not null && levelOf(donor) > levelOf(baseItem))
					return Rejection.Because(TQRes.ForgeCantUsePrefixSuffixHavingGreaterReqLevelThanBaseItem);
			}

			// StrictModePrefixSuffixMustBeSameType — compared as the original does, with a blank class
			// normalised to "NoClass" so two unclassified items count as the same type.
			if (strictish)
			{
				string baseClass = string.IsNullOrWhiteSpace(baseItem.ItemClass) ? "NoClass" : baseItem.ItemClass;
				string donorClass = string.IsNullOrWhiteSpace(donor.ItemClass) ? "NoClass" : donor.ItemClass;
				if (donorClass != baseClass)
					return Rejection.Because(TQRes.ForgeCantUsePrefixSuffixOfAnotherGearType);

				// StrictModeCantUsePrefixSuffixOfHigherLevelThanBaseItem
				if (baseItem.Rarity < donor.Rarity)
					return Rejection.Because(TQRes.ForgeCantUsePrefixSuffixBetterThanBase);
			}

			// The donor must actually carry the property being taken.
			if (!god && slot == Source.Prefix && !donor.HasPrefix)
				return Rejection.Because(TQRes.ForgeMustHavePrefixOutsideOfGodMode);
			if (!god && slot == Source.Suffix && !donor.HasSuffix)
				return Rejection.Because(TQRes.ForgeMustHaveSuffixOutsideOfGodMode);

			// Only Weapon/Armor/Jewellery allowed.
			if (!god && !(donor.IsWeaponShield || donor.IsArmor || donor.IsJewellery))
				return Rejection.Because(TQRes.ForgeMustSelectArmorOrWeaponOrJewellery);

			return Rejection.None;
		}

		// --- the two relic slots -----------------------------------------------------------------

		// StrictModeMustBeRelic
		if (strictish && !donor.IsRelicOrCharm)
			return Rejection.Because(TQRes.ForgeMustBeRelicInStrictMode);

		// RelaxModeMustHaveRelic
		if (mode == Mode.Relax && !(donor.IsRelicOrCharm || donor.HasRelicOrCharmSlot1))
			return Rejection.Because(TQRes.ForgeMustHaveRelicInRelaxMode);

		// StrictRelaxEnforceRelicGearConstraint — God mode ignores what the gear will accept.
		if (!god)
		{
			if (donor.IsRelicOrCharm && !baseItem.IsRelicAllowed(donor))
				return Rejection.Because(TQRes.ForgeRelicNotAllowed);

			if (donor.HasRelicOrCharmSlot1 && !baseItem.IsRelicAllowed(donor.relicID))
				return Rejection.Because(TQRes.ForgeRelicNotAllowed);
		}

		// The second relic needs an "of the Tinkerer" suffix to hang on — the base item's own when no
		// suffix is being forged, otherwise the incoming suffix's (ForgePanel.cs:933-947).
		if (slot == Source.Relic2 && strictish)
		{
			bool tinkered = bench.Suffix is null
				? baseItem.AcceptExtraRelic
				: bench.Suffix.AcceptExtraRelic;
			if (!tinkered)
				return Rejection.Because(TQRes.ForgeMustHaveTinkeredSuffix);
		}

		// Only Weapon/Armor/Jewellery WITH a relic slot, or a bare relic.
		if (!god && !((donor.IsWeaponShield || donor.IsArmor || donor.IsJewellery) && donor.HasRelicOrCharmSlot1)
			&& !donor.IsRelicOrCharm)
			return Rejection.Because(TQRes.ForgeMustSelectRelicOrItemWithRelic);

		return Rejection.None;
	}

	/// <summary>
	/// The property id a donor contributes. Outside God mode the original always takes the matching
	/// property (a prefix donor gives its prefix); God mode lets any of the five be chosen.
	/// </summary>
	public static RecordId Take(Item donor, Source source) => source switch
	{
		Source.Prefix => donor.prefixID,
		Source.Suffix => donor.suffixID,
		Source.Relic1 => donor.relicID,
		Source.Relic2 => donor.relic2ID,
		_ => donor.BaseItemId,
	};

	/// <summary>
	/// Port of MergeItemProperties: each supplied donor writes one id onto the base item, and the
	/// cached info object for that slot is dropped so it is rebuilt from the new id.
	/// </summary>
	public static void Merge(
		Item baseItem,
		(Item Donor, Source From)? prefix,
		(Item Donor, Source From)? suffix,
		(Item Donor, Source From)? relic1,
		(Item Donor, Source From)? relic2,
		bool god = false)
	{
		if (baseItem is null) return;

		if (prefix is { } p)
		{
			baseItem.prefixInfo = null;
			baseItem.prefixID = god ? Take(p.Donor, p.From) : p.Donor.prefixID;
		}

		if (suffix is { } s)
		{
			baseItem.suffixInfo = null;
			baseItem.suffixID = god ? Take(s.Donor, s.From) : s.Donor.suffixID;
		}

		// A relic carries THREE things, not one: the id, the bonus roll and the completion count, and
		// which of the donor's three you get depends on the mode and, in God mode, on the picked
		// source. The original spells every combination out (ForgePanel.cs:349-461) and they do NOT
		// agree: taking a prefix or suffix as a "relic" clears the bonus and sets the count to 1,
		// while taking the donor's SECOND relic pulls its second bonus and Var2. Each combination is
		// carried across individually rather than collapsed into "always the donor's
		// RelicBonusId/Var1".
		//
		// Outside God mode BOTH slots take the donor's FIRST socket (`relicID`) — the second slot
		// does not read `relic2ID`. That is the original's code, not a slip.
		if (relic1 is { } r1)
		{
			baseItem.RelicInfo = baseItem.RelicBonusInfo = null;

			if (!god)
			{
				baseItem.relicID = r1.Donor.IsRelicOrCharm ? r1.Donor.BaseItemId : r1.Donor.relicID;
				baseItem.RelicBonusId = r1.Donor.RelicBonusId;
				baseItem.Var1 = r1.Donor.Var1;
			}
			else
			{
				switch (r1.From)
				{
					case Source.Prefix:
						baseItem.relicID = r1.Donor.prefixID;
						baseItem.RelicBonusId = null;
						baseItem.Var1 = 1;
						break;
					case Source.Suffix:
						baseItem.relicID = r1.Donor.suffixID;
						baseItem.RelicBonusId = null;
						baseItem.Var1 = 1;
						break;
					case Source.Relic1:
						baseItem.relicID = r1.Donor.relicID;
						baseItem.RelicBonusId = r1.Donor.RelicBonusId;
						baseItem.Var1 = r1.Donor.Var1;
						break;
					case Source.Relic2:
						baseItem.relicID = r1.Donor.relic2ID;
						baseItem.RelicBonusId = r1.Donor.RelicBonus2Id;
						baseItem.Var1 = r1.Donor.Var2;
						break;
					default:
						baseItem.relicID = r1.Donor.BaseItemId;
						baseItem.RelicBonusId = r1.Donor.RelicBonusId;
						baseItem.Var1 = r1.Donor.Var1;
						break;
				}
			}
		}

		if (relic2 is { } r2)
		{
			baseItem.Relic2Info = baseItem.RelicBonus2Info = null;

			if (!god)
			{
				baseItem.relic2ID = r2.Donor.IsRelicOrCharm ? r2.Donor.BaseItemId : r2.Donor.relicID;
				baseItem.RelicBonus2Id = r2.Donor.RelicBonusId;
				baseItem.Var2 = r2.Donor.Var1;
			}
			else
			{
				switch (r2.From)
				{
					case Source.Prefix:
						baseItem.relic2ID = r2.Donor.prefixID;
						baseItem.RelicBonus2Id = null;
						baseItem.Var2 = 1;
						break;
					case Source.Suffix:
						baseItem.relic2ID = r2.Donor.suffixID;
						baseItem.RelicBonus2Id = null;
						baseItem.Var2 = 1;
						break;
					case Source.Relic1:
						baseItem.relic2ID = r2.Donor.relicID;
						baseItem.RelicBonus2Id = r2.Donor.RelicBonusId;
						baseItem.Var2 = r2.Donor.Var1;
						break;
					case Source.Relic2:
						baseItem.relic2ID = r2.Donor.relic2ID;
						baseItem.RelicBonus2Id = r2.Donor.RelicBonus2Id;
						baseItem.Var2 = r2.Donor.Var2;
						break;
					default:
						baseItem.relic2ID = r2.Donor.BaseItemId;
						baseItem.RelicBonus2Id = r2.Donor.RelicBonusId;
						baseItem.Var2 = r2.Donor.Var1;
						break;
				}
			}
		}

		baseItem.IsModified = true;
	}

	/// <summary>
	/// Port of HardcoreDeleteMaterialItems: in hardcore mode the donors are consumed. Each is removed
	/// from the sack it actually lives in, which is why the caller passes the pairs rather than just
	/// the items.
	/// </summary>
	public static void ConsumeDonors(bool hardcore, params (SackCollection Sack, Item Item)[] donors)
	{
		if (!hardcore || donors is null) return;

		foreach (var (sack, item) in donors)
		{
			if (sack is null || item is null) continue;
			sack.RemoveItem(item);
			sack.IsModified = true;
		}
	}
}
