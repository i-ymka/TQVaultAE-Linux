using System;
using System.Collections.Generic;
using TQVaultAE.Domain.Entities;

namespace TQVaultAE.Avalonia.SaveGame;

/// <summary>
/// The selection half of SackPanel — Ctrl+A / Ctrl+S / Alt+WASD — as pure logic, so it can be
/// checked headless the way DragLogic and ItemEditLogic are. The control keeps the pixels; the
/// rules live here.
///
/// Ported from SackPanel.Selection.cs (SelectAllItems:47, SelectAllHighlightedItems:64,
/// MoveSelectedItemsInSack:83).
/// </summary>
public static class SelectionLogic
{
	/// <summary>True for a real item — the empty/placeholder entries the sack carries are skipped
	/// everywhere in the original's iteration, as are the halves of a two-handed weapon.</summary>
	private static bool IsSelectable(Item item)
		=> item is not null && !RecordId.IsNullOrEmpty(item.BaseItemId) && !item.IsInWeaponSlot;

	/// <summary>Port of SelectAllItems — every item of the sack, or null when there is nothing.</summary>
	public static HashSet<Item> SelectAll(SackCollection sack)
	{
		if (sack is null || sack.IsEmpty) return null;

		HashSet<Item> selected = null;
		foreach (var item in sack)
			if (IsSelectable(item)) (selected ??= new HashSet<Item>()).Add(item);

		return selected;
	}

	/// <summary>
	/// Port of SelectAllHighlightedItems — the intersection of the highlight filter's matches with
	/// this sack. A null/empty highlight selects nothing, as the original iterates an empty list.
	/// </summary>
	public static HashSet<Item> SelectHighlighted(SackCollection sack, HashSet<Item> highlighted)
	{
		if (sack is null || sack.IsEmpty || highlighted is null) return null;

		HashSet<Item> selected = null;
		foreach (var item in sack)
			if (IsSelectable(item) && highlighted.Contains(item)) (selected ??= new HashSet<Item>()).Add(item);

		return selected;
	}

	/// <summary>
	/// Port of MoveSelectedItemsInSack — nudge the whole selection one cell. ALL-OR-NOTHING: if any
	/// selected item would leave the grid or land on an item that is not itself moving, nothing moves
	/// at all. That is the original's behaviour (it returns early, before the mutation loop), and it
	/// is what keeps a blocked nudge from half-shuffling a careful layout.
	/// </summary>
	/// <returns>true when the items were moved.</returns>
	public static bool MoveSelection(SackCollection sack, ICollection<Item> selected, int cols, int rows, int offsetX, int offsetY)
	{
		if (sack is null || sack.IsEmpty || selected is null || selected.Count == 0) return false;
		if (offsetX == 0 && offsetY == 0) return false;

		foreach (var item in selected)
		{
			int left = item.PositionX + offsetX, top = item.PositionY + offsetY;
			int right = left + Math.Max(1, item.Width) - 1, bottom = top + Math.Max(1, item.Height) - 1;

			if (left < 0 || top < 0 || right >= cols || bottom >= rows) return false;

			foreach (var other in sack)
			{
				if (!IsSelectable(other) || selected.Contains(other)) continue;

				int oLeft = other.PositionX, oTop = other.PositionY;
				int oRight = oLeft + Math.Max(1, other.Width) - 1, oBottom = oTop + Math.Max(1, other.Height) - 1;

				bool overlaps = left <= oRight && right >= oLeft && top <= oBottom && bottom >= oTop;
				if (overlaps) return false;
			}
		}

		foreach (var item in selected)
		{
			item.PositionX += offsetX;
			item.PositionY += offsetY;
		}
		sack.IsModified = true;
		return true;
	}
}
