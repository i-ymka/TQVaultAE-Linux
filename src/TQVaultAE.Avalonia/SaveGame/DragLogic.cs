using System;
using System.Collections.Generic;
using TQVaultAE.Domain.Entities;

namespace TQVaultAE.Avalonia.SaveGame;

/// <summary>
/// The pure put-down rules of the original SackPanel.TryToPutdownItem, extracted so they can be
/// verified headless (--verify-dnd) and shared by the UI drag controller:
/// - a drop is legal when the footprint is inside the grid and covers at most ONE other item;
/// - stackables merge (doStackPotions), relic shards merge up to completion with leftovers staying
///   in the hand (doStackRelics);
/// - a single covered item is swapped into the hand;
/// - dropping an item back onto its own spot cancels the drag.
/// The dragged item is expected to still LIVE in its source sack (hidden), as in the original.
/// </summary>
public static class DragLogic
{
	/// <summary>
	/// USettings.DisableAutoStacking. The original reads it inline in both merge conditions
	/// (SackPanel.cs:1009 and :1086), so setting it makes potions and relic shards stop merging and
	/// simply refuse the drop instead. Mirrored as a static that MainWindow keeps in sync with the
	/// settings dialog, the same way SackPanelControl.UserAlpha is handled.
	/// </summary>
	public static bool DisableAutoStacking { get; set; }

	/// <summary>
	/// IItemMovementService.IsItemValidForStashType, injected rather than referenced so this static
	/// helper keeps no service dependency. MainWindow wires it at startup.
	/// </summary>
	public static Func<Item, StashType?, bool> StashTypeCheck { get; set; }

	public enum Outcome
	{
		Refused,     // footprint out of bounds or >1 item under: the item stays in hand
		Cancelled,   // dropped back onto itself: nothing changed
		Placed,      // placed (or fully merged into a stack): the hand is empty
		Swapped,     // placed and the covered item (or relic leftover) is now in hand
	}

	public readonly record struct Result(Outcome Outcome, Item InHand);

	public static bool FitsInBounds(Container c, Item moving, int col, int row)
	{
		if (c is null || moving is null) return false;
		int w = Math.Max(1, moving.Width), h = Math.Max(1, moving.Height);
		return col >= 0 && row >= 0 && col + w <= c.Columns && row + h <= c.Rows;
	}

	/// <summary>Items intersecting the drop footprint, excluding <paramref name="moving"/> itself.</summary>
	public static List<Item> ItemsUnder(Container c, Item moving, int col, int row)
	{
		var result = new List<Item>();
		if (c is null || moving is null) return result;
		int w = Math.Max(1, moving.Width), h = Math.Max(1, moving.Height);

		foreach (var it in c.Sack)
		{
			if (ReferenceEquals(it, moving) || it.IsInWeaponSlot) continue;
			if (RecordId.IsNullOrEmpty(it.BaseItemId)) continue;
			int iw = Math.Max(1, it.Width), ih = Math.Max(1, it.Height);
			bool overlap = col < it.PositionX + iw && col + w > it.PositionX
						&& row < it.PositionY + ih && row + h > it.PositionY;
			if (overlap) result.Add(it);
		}
		return result;
	}

	/// <param name="source">
	/// Container that still holds the (hidden) dragged item, or NULL when the item came off the
	/// equipment paperdoll — that path takes the item out of its slot as it picks it up, so there is
	/// no source sack left to remove it from. A null source is accepted, so an item unequipped from
	/// the character can be put down like any other.
	/// </param>
	/// <param name="completeRelic">Called when a relic stack reaches completion (bonus roll).</param>
	public static Result TryPutdown(
		Container source, Item dragItem, bool canCancel,
		Container target, int col, int row,
		Action<Item> completeRelic = null)
	{
		if (target is null || dragItem is null)
			return new Result(Outcome.Refused, dragItem);
		if (!FitsInBounds(target, dragItem, col, row))
			return new Result(Outcome.Refused, dragItem);

		// The Relic Vault only takes artifacts, relics, charms and formulae. The rule is the reused
		// ItemMovementService.IsItemValidForStashType — not reimplemented here — and it works because
		// SaveGameService now stamps StashType onto the sys stash sacks. Without both halves this
		// panel silently accepted any item at all.
		if (StashTypeCheck is not null && !StashTypeCheck(dragItem, target.Sack?.StashType))
			return new Result(Outcome.Refused, dragItem);

		var itemsUnder = ItemsUnder(target, dragItem, col, row);
		if (itemsUnder.Count > 1)
			return new Result(Outcome.Refused, dragItem);

		Item itemUnderUs = itemsUnder.Count == 1 ? itemsUnder[0] : null;

		// Putting the item back onto its own spot → just cancel.
		if (canCancel && source is not null && itemUnderUs is null && ReferenceEquals(target, source)
			&& col == dragItem.PositionX && row == dragItem.PositionY)
			return new Result(Outcome.Cancelled, null);

		// MarkPlaced: remove from the old sack. Nothing to remove when the item was unequipped —
		// the paperdoll already cleared its slot.
		source?.Sack?.RemoveItem(dragItem);

		// doStackPotions
		if (!DisableAutoStacking
			&& dragItem.DoesStack && itemUnderUs is not null && itemUnderUs.DoesStack
			&& dragItem.BaseItemId.Equals(itemUnderUs.BaseItemId))
		{
			itemUnderUs.StackSize += dragItem.StackSize;
			itemUnderUs.IsModified = true;
			target.Sack.IsModified = true;
			return new Result(Outcome.Placed, null);
		}

		// doStackRelics
		if (!DisableAutoStacking
			&& dragItem.IsRelicOrCharm && itemUnderUs is not null && itemUnderUs.IsRelicOrCharm
			&& !itemUnderUs.IsRelicComplete && !dragItem.IsRelicComplete
			&& dragItem.BaseItemId.Equals(itemUnderUs.BaseItemId))
		{
			int originalNumber = itemUnderUs.Number;
			itemUnderUs.Number += dragItem.Number;   // setter clamps at the completion level

			if (itemUnderUs.IsRelicComplete)
				completeRelic?.Invoke(itemUnderUs);

			itemUnderUs.IsModified = true;

			// The target sack changed either way (its relic grew, possibly to completion), so it must
			// be marked modified before every return — saving is gated on SackCollection.IsModified.
			target.Sack.IsModified = true;

			int adjustedNumber = itemUnderUs.Number - originalNumber;
			if (adjustedNumber != dragItem.Number)
			{
				// Leftover shards stay in the hand; the completed relic stays in the sack.
				dragItem.Number -= adjustedNumber;
				dragItem.IsModified = true;
				return new Result(Outcome.Swapped, dragItem);
			}

			return new Result(Outcome.Placed, null);
		}

		// Plain placement.
		dragItem.PositionX = col;
		dragItem.PositionY = row;
		target.Sack.AddItem(dragItem);

		// Swap the covered item into the hand.
		if (itemUnderUs is not null && !RecordId.IsNullOrEmpty(itemUnderUs.BaseItemId))
			return new Result(Outcome.Swapped, itemUnderUs);

		return new Result(Outcome.Placed, null);
	}
}
