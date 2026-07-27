using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Domain.Entities;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// The character equipment paperdoll — port of the original EquipmentPanel (16x14 cells over the
/// <c>equipment_bg_and_char.png</c> art):
/// - every slot is shaded under its item like SackPanel (ItemStyle color, alpha 15, hover bump),
///   with the weapon boxes drawn as the original CROSS shape (vertical 1x5 strip + horizontal 2x4
///   box, ShadeAreaUnderItem override) and the amulet box widened to the full 2x1 slot;
/// - weapons are centered inside their 2x5 box (WeaponTopLeft) and amulets centered in their slot;
/// - search highlight = Indigo shade + red border (same as SackPanel), cross-shaped on weapons;
/// - FindItem hit-testing handles weapon boxes (incl. the 2H shadow slot) and the amulet box.
/// No grid lines or border (the background art provides the frame).
/// </summary>
public sealed class EquipmentPanel : Control
{
	private const int Cols = 16;
	private const int Rows = 14;
	private const int Cell = SackPanelControl.CellSize;  // ItemUnitSize 32
	private const int Half = Cell / 2;                   // HalfUnitSize 16
	private const int Border = SackPanelControl.Border;  // 4

	private static readonly Bitmap Bg = UiAssets.Img("equipment_bg_and_char.png");

	private readonly ItemIconRenderer _icons;
	private SackCollection _sack;
	private HashSet<Item> _highlight;
	private Item _hover;

	public EquipmentPanel(ItemIconRenderer icons)
	{
		_icons = icons;
	}

	public SackCollection Sack
	{
		get => _sack;
		set { _sack = value; _hover = null; InvalidateVisual(); }
	}

	/// <summary>
	/// In the original, the StashPanel paints equipment_bg_and_char over its background rect and the
	/// EquipmentPanel itself draws only the items (grid/border off). When hosted that way, turn the
	/// panel's own background off.
	/// </summary>
	public bool DrawBackground { get; set; } = true;

	/// <summary>Search highlight set: matching items get the Indigo shade + red border. Null clears.</summary>
	public void SetHighlight(HashSet<Item> matches)
	{
		_highlight = matches;
		InvalidateVisual();
	}

	/// <summary>Focused (hovered) item — bumps its background shade alpha as the original does.</summary>
	public bool SetHover(Item item)
	{
		if (ReferenceEquals(item, _hover)) return false;
		_hover = item;
		InvalidateVisual();
		return true;
	}

	public Item HoverItem => _hover;

	private bool _dropActive;
	private int _dropSlot = -1;
	private bool _dropOk;

	/// <summary>
	/// Paint the slot under a dragged item green or red — the original's
	/// EquipmentPanel.PaintAreaUnderDragItem (EquipmentPanel.cs:842-901), which colours the target
	/// slot by whether the item may go there.
	/// </summary>
	public void SetDropPreview(int slot, bool ok)
	{
		if (_dropActive && _dropSlot == slot && _dropOk == ok) return;
		_dropActive = slot >= 0;
		_dropSlot = slot;
		_dropOk = ok;
		InvalidateVisual();
	}

	public void ClearDropPreview()
	{
		if (!_dropActive) return;
		_dropActive = false;
		_dropSlot = -1;
		InvalidateVisual();
	}

	protected override Size MeasureOverride(Size availableSize)
		=> new(Border * 2 + Cols * Cell, Border * 2 + Rows * Cell);

	#region Hit testing — port of EquipmentPanel.FindItem / IsInsideWeaponBox / IsInsideAmuletBox

	public (int Col, int Row) CellAt(Point p)
	{
		int col = (int)((p.X - Border) / Cell);
		int row = (int)((p.Y - Border) / Cell);
		if (col < 0 || row < 0 || col >= Cols || row >= Rows) return (-1, -1);
		return (col, row);
	}

	public Item ItemAt(Point p)
	{
		var (col, row) = CellAt(p);
		if (col < 0 || _sack is null) return null;

		int itemSlot = -1;
		foreach (Item item in _sack)
		{
			++itemSlot;

			int x = item.PositionX;
			int y = item.PositionY;

			if (item.IsInWeaponSlot)
			{
				if (IsInsideWeaponBox(col, row, y))
				{
					// Over an empty weapon box: a 2H weapon in the paired slot owns both boxes.
					if (RecordId.IsNullOrEmpty(item.BaseItemId))
					{
						Item item2H = GetItemFromShadowSlot(itemSlot - 7);
						if (item2H is not null && !RecordId.IsNullOrEmpty(item2H.BaseItemId) && item2H.Is2HWeapon)
							return item2H;
						continue;
					}
					return item;
				}
				continue;
			}
			else if (item.IsAmulet && IsInsideAmuletBox(col, row))
				return item;
			else if (RecordId.IsNullOrEmpty(item.BaseItemId))
				continue;

			if (x <= col && x + Math.Max(1, item.Width) - 1 >= col
			 && y <= row && y + Math.Max(1, item.Height) - 1 >= row)
				return item;
		}

		return null;
	}

	/// <summary>
	/// Port of EquipmentPanel.FindEquipmentSlot(Point): which equipment slot a grid cell belongs to,
	/// or -1 outside all of them. Weapon slots are the exception — their hit box is the paired weapon
	/// box, not the slot's own size.
	/// </summary>
	public int SlotAt(Point p)
	{
		var (col, row) = CellAt(p);
		if (col < 0 || _sack is null) return -1;

		for (int slot = 0; slot < _sack.NumberOfSlots; ++slot)
		{
			var size = SackCollection.GetEquipmentLocationSize(slot);
			var ul = SackCollection.GetEquipmentLocationOffset(slot);
			if (SackCollection.IsWeaponSlot(slot))
			{
				size = SackCollection.WeaponLocationSize;
				ul = SackCollection.GetWeaponLocationOffset(ul.Y);
			}

			if (col >= ul.X && col <= ul.X + size.Width - 1 && row >= ul.Y && row <= ul.Y + size.Height - 1)
				return slot;
		}

		return -1;
	}

	/// <summary>
	/// Port of EquipmentPanel.CheckItemType: whether an item may go into a given slot at all. The
	/// two-handed rule is the original's — a 2H weapon needs one of the two paired weapon slots free,
	/// because it will occupy both.
	/// </summary>
	public bool AcceptsInSlot(Item item, int slot)
	{
		if (item is null || _sack is null || slot < 0 || slot > _sack.NumberOfSlots) return false;

		switch (slot)
		{
			case 0: return item.IsHelm;
			case 1: return item.IsAmulet;
			case 2: return item.IsTorsoArmor;
			case 3: return item.IsGreave;
			case 4: return item.IsBracer;
			case 5:
			case 6: return item.IsRing;
			case 7:
			case 8:
			case 9:
			case 10:
				if (!item.IsWeaponShield) return false;
				if (!item.Is2HWeapon) return true;
				{
					int paired = ((slot / 2) * 2) == slot ? slot - 1 : slot + 1;
					return RecordId.IsNullOrEmpty(_sack.GetItem(paired).BaseItemId)
						|| RecordId.IsNullOrEmpty(_sack.GetItem(slot).BaseItemId);
				}
			case 11: return item.IsArtifact;
			default: return false;
		}
	}

	/// <summary>The item sitting in a slot, or null when the slot holds only its empty placeholder.</summary>
	public Item ItemInSlot(int slot)
	{
		if (_sack is null || slot < 0 || slot >= _sack.Count) return null;
		var it = _sack.GetItem(slot);
		return RecordId.IsNullOrEmpty(it?.BaseItemId) ? null : it;
	}

	/// <summary>
	/// Empty a slot, the original's way: equipment slots are index-addressed and must always hold
	/// something, so the item is replaced by a dummy at the slot's own location rather than removed
	/// (EquipmentPanel.cs:390-393).
	/// </summary>
	public void ClearSlot(int slot, Item template)
	{
		if (_sack is null || slot < 0 || slot >= _sack.Count) return;

		var empty = template.MakeEmptyItem();
		var ul = SackCollection.GetEquipmentLocationOffset(slot);
		empty.Location = ul;
		_sack.RemoveAtItem(slot);
		_sack.InsertItem(slot, empty);
		_sack.IsModified = true;
		InvalidateVisual();
	}

	/// <summary>
	/// The right-hand (weapon) slot of the pair a weapon slot belongs to. A two-handed weapon always
	/// lives here and its partner slot holds a placeholder — the original derives it the same way
	/// (EquipmentPanel.cs:370).
	/// </summary>
	public static int RightHandOf(int slot) => ((slot + 1) / 2) * 2;

	/// <summary>The slot paired with this one, i.e. the other half of a weapon set.</summary>
	public static int PairedWith(int slot)
	{
		int rh = RightHandOf(slot);
		return slot == rh ? slot - 1 : rh;
	}

	/// <summary>True when the slot is one of the four weapon/shield slots.</summary>
	public static bool IsWeaponSlotIndex(int slot) => slot >= 7 && slot <= 10;

	/// <summary>
	/// The two-handed weapon that owns this slot, when the slot is the placeholder half of a pair.
	/// Returns null otherwise, so a caller can tell "empty" from "occupied by its partner".
	/// </summary>
	public Item TwoHandedOwnerOf(int slot)
	{
		if (_sack is null || !IsWeaponSlotIndex(slot)) return null;
		int rh = RightHandOf(slot);
		if (rh == slot || rh < 0 || rh >= _sack.Count) return null;
		var owner = _sack.GetItem(rh);
		return owner is not null && !RecordId.IsNullOrEmpty(owner.BaseItemId) && owner.Is2HWeapon ? owner : null;
	}

	/// <summary>Put an item into a slot, replacing whatever placeholder or item was there.</summary>
	public void PlaceInSlot(int slot, Item item)
	{
		if (_sack is null || slot < 0 || slot >= _sack.Count || item is null) return;

		item.Location = SackCollection.GetEquipmentLocationOffset(slot);
		item.IsModified = true;
		_sack.RemoveAtItem(slot);
		_sack.InsertItem(slot, item);
		_sack.IsModified = true;
		InvalidateVisual();
	}

	private static bool IsInsideWeaponBox(int col, int row, int weaponSlot)
	{
		var ul = SackCollection.GetWeaponLocationOffset(weaponSlot);
		return ul.X <= col && ul.X + SackCollection.WeaponLocationSize.Width - 1 >= col
			&& ul.Y <= row && ul.Y + SackCollection.WeaponLocationSize.Height - 1 >= row;
	}

	private static bool IsInsideAmuletBox(int col, int row)
	{
		var ul = SackCollection.GetEquipmentLocationOffset(1);
		var size = SackCollection.GetEquipmentLocationSize(1);
		return ul.X <= col && ul.X + size.Width - 1 >= col
			&& ul.Y <= row && ul.Y + size.Height - 1 >= row;
	}

	/// <summary>Item occupying the other weapon box of the pair (7/8 or 9/10).</summary>
	private Item GetItemFromShadowSlot(int weaponSlot)
	{
		int offset = weaponSlot + 7;
		if (!(offset > 6 && offset < 11)) return null;
		offset = (offset % 2) == 1 ? offset + 1 : offset - 1;
		return _sack.GetItem(offset);
	}

	/// <summary>Slot index containing a cell (EquipmentPanel.FindEquipmentSlot(Point)).</summary>
	private int FindEquipmentSlot(int col, int row)
	{
		if (_sack is null) return -1;
		for (int slot = 0; slot < _sack.NumberOfSlots; ++slot)
		{
			var size = SackCollection.GetEquipmentLocationSize(slot);
			var ul = SackCollection.GetEquipmentLocationOffset(slot);
			if (SackCollection.IsWeaponSlot(slot))
			{
				size = SackCollection.WeaponLocationSize;
				ul = SackCollection.GetWeaponLocationOffset(ul.Y);
			}
			if (col < ul.X || col > ul.X + size.Width - 1 || row < ul.Y || row > ul.Y + size.Height - 1)
				continue;
			return slot;
		}
		return -1;
	}

	#endregion

	#region Rendering

	public override void Render(DrawingContext ctx)
	{
		double w = Border * 2 + Cols * Cell;
		double h = Border * 2 + Rows * Cell;

		if (DrawBackground && Bg is not null)
			ctx.DrawImage(Bg, new Rect(Bg.Size), new Rect(0, 0, w, h));

		if (_sack is null) return;

		// Which item, if any, already sits in the slot the drag is over. The original splits its drop
		// feedback on exactly this: PaintAreaUnderDragItem fills the SLOT only when nothing is under
		// the drag (EquipmentPanel.cs:854), and when something IS under it, PaintAreaUnderItem tints
		// THAT ITEM's own background instead (:789-807), with the alpha bump rather than opaque.
		var dropOccupant = _dropActive && _dropSlot >= 0
			? ItemInSlot(_dropSlot) ?? TwoHandedOwnerOf(_dropSlot)
			: null;

		// 1) Shade the area under the slot ITEMS (PaintAreaUnderItem + ShadeAreaUnderItem override).
		// The original shades ONLY occupied slots (EquipmentPanel.cs:813 — !IsNullOrEmpty(BaseItemId));
		// empty slots keep the raw (darker) background art. The one exception is the paired empty box
		// of an equipped 2H weapon, handled below.
		foreach (var item in _sack)
		{
			if (RecordId.IsNullOrEmpty(item.BaseItemId))
				continue;

			int alpha = SackPanelControl.DefaultUserAlpha;
			var backgroundColor = SackPanelControl.GetItemBackgroundColor(item);
			bool showAccent = true;

			bool highlight = false;
			if (_highlight is not null && _highlight.Contains(item))
			{
				highlight = true;
				backgroundColor = SackPanelControl.SearchHighlightColor;
				alpha = SackPanelControl.AdjustAlpha(alpha);
			}

			// The item under the drag takes the valid/invalid colour with the alpha bump — not the
			// opaque slot fill, which the original reserves for an empty slot.
			if (ReferenceEquals(item, dropOccupant))
			{
				backgroundColor = _dropOk
					? Color.FromRgb(23, 149, 15)     // HighlightValidItemColor
					: Color.FromRgb(153, 28, 28);    // HighlightInvalidItemColor
				alpha = SackPanelControl.AdjustAlpha(alpha);
			}

			if (ReferenceEquals(item, _hover))
				alpha = SackPanelControl.AdjustAlpha(alpha);

			var brush = new SolidColorBrush(Color.FromArgb((byte)alpha, backgroundColor.R, backgroundColor.G, backgroundColor.B));

			if (item.IsInWeaponSlot)
			{
				// Weapon box CROSS shape: vertical 1x5 strip centered + horizontal 2x4 box. The
				// original fills the cross as ONE GDI Region — the overlap must not be shaded twice
				// (double alpha-15 makes the strip visibly lighter).
				var boxUL = SackCollection.GetWeaponLocationOffset(item.PositionY);
				double bx = Border + boxUL.X * Cell;
				double by = Border + boxUL.Y * Cell;

				var vertical = new Rect(bx + Half, by, Cell, 5 * Cell);
				var horizontal = new Rect(bx, by + Half, 2 * Cell, 4 * Cell);
				var cross = new CombinedGeometry(GeometryCombineMode.Union,
					new RectangleGeometry(vertical), new RectangleGeometry(horizontal));
				ctx.DrawGeometry(brush, null, cross);
				if (highlight)
				{
					ctx.DrawRectangle(null, SackPanelControl.SearchHighlightBorder, vertical);
					ctx.DrawRectangle(null, SackPanelControl.SearchHighlightBorder, horizontal);
					// Cover the inner borders so the cross reads as one shape (original does the same).
					var inner = new CombinedGeometry(GeometryCombineMode.Union,
						new RectangleGeometry(vertical.Deflate(4)), new RectangleGeometry(horizontal.Deflate(4)));
					ctx.DrawGeometry(brush, null, inner);
				}

				if (showAccent && SackPanelControl.HasItemBackgroundColor(item))
				{
					// Accent in the center 2x4 area of the weapon box.
					var accentRect = new Rect(bx, by + Half, 2 * Cell, 4 * Cell);
					var accent = SackPanelControl.GetTintedAccent(backgroundColor, SackPanelControl.AdjustAlpha(alpha));
					if (accent is not null) ctx.DrawImage(accent, new Rect(accent.Size), accentRect);
				}

				// An equipped 2H weapon also shades its EMPTY paired box (EquipmentPanel.cs:820-833) —
				// via the RECT variant of ShadeAreaUnderItem, i.e. the full 2x5 box, not the cross.
				if (item.Is2HWeapon)
				{
					var shadow = GetItemFromShadowSlot(item.PositionY);
					if (shadow is not null && RecordId.IsNullOrEmpty(shadow.BaseItemId))
					{
						var sUL = SackCollection.GetWeaponLocationOffset(shadow.PositionY);
						ctx.FillRectangle(brush, new Rect(Border + sUL.X * Cell, Border + sUL.Y * Cell, 2 * Cell, 5 * Cell));
					}
				}
			}
			else
			{
				var rect = SlotRect(item);
				ctx.FillRectangle(brush, rect);
				if (highlight)
					ctx.DrawRectangle(null, SackPanelControl.SearchHighlightBorder, rect);

				if (showAccent && SackPanelControl.HasItemBackgroundColor(item))
				{
					var accent = SackPanelControl.GetTintedAccent(backgroundColor, SackPanelControl.AdjustAlpha(alpha));
					if (accent is not null) ctx.DrawImage(accent, new Rect(accent.Size), rect);
				}
			}
		}

		// 2) The slot under the drag item, opaque green/red (PaintAreaUnderDragItem). Drawn after the
		// item shading and before the items, which is the original's order — and ONLY for an EMPTY
		// slot; an occupied one was tinted through its own item above.
		if (_dropActive && _dropSlot >= 0 && dropOccupant is null)
		{
			var dropBrush = new SolidColorBrush(_dropOk
				? Color.FromRgb(23, 149, 15)      // HighlightValidItemColor
				: Color.FromRgb(153, 28, 28));    // HighlightInvalidItemColor

			if (SackCollection.IsWeaponSlot(_dropSlot))
			{
				// The weapon slot is the CROSS, not a rectangle: the original fills the 2x4 box and
				// then the 1x5 strip on top of it (EquipmentPanel.cs:885-896).
				var boxUL = SackCollection.GetWeaponLocationOffset(
					SackCollection.GetEquipmentLocationOffset(_dropSlot).Y);
				double bx = Border + boxUL.X * Cell;
				double by = Border + boxUL.Y * Cell;
				var cross = new CombinedGeometry(GeometryCombineMode.Union,
					new RectangleGeometry(new Rect(bx + Half, by, Cell, 5 * Cell)),
					new RectangleGeometry(new Rect(bx, by + Half, 2 * Cell, 4 * Cell)));
				ctx.DrawGeometry(dropBrush, null, cross);
			}
			else
			{
				var ul = SackCollection.GetEquipmentLocationOffset(_dropSlot);
				var size = SackCollection.GetEquipmentLocationSize(_dropSlot);
				ctx.FillRectangle(dropBrush,
					new Rect(Border + ul.X * Cell, Border + ul.Y * Cell, size.Width * Cell, size.Height * Cell));
			}
		}

		// 3) Items (PaintItems → DrawItem: weapons centered in their box, amulets centered in the slot).
		foreach (var item in _sack)
		{
			if (RecordId.IsNullOrEmpty(item.BaseItemId))
			{
				DrawTwoHandedGhost(ctx, item);
				continue;
			}

			var bmp = _icons.GetBitmap(item);
			if (bmp is null) continue;

			double iw = Math.Max(1, item.Width) * Cell;
			double ih = Math.Max(1, item.Height) * Cell;
			var pos = ItemTopLeft(item);
			ctx.DrawImage(bmp, new Rect(bmp.Size), new Rect(pos.X, pos.Y, iw, ih));
		}
	}

	/// <summary>
	/// Port of EquipmentPanel.DrawItemShaded (EquipmentPanel.cs:1250-1300): the EMPTY half of a weapon
	/// pair shows a dimmed copy of the two-handed weapon that owns both boxes, so it is visible that
	/// the slot is taken rather than free. The dimming is the original's colour matrix — RGB x0.80 and
	/// alpha x0.60 — applied to the texture itself by <see cref="ItemIconRenderer.GetDimmedBitmap"/>,
	/// because plain transparency reproduces the alpha half but not the darkening.
	/// </summary>
	private void DrawTwoHandedGhost(DrawingContext ctx, Item emptySlotItem)
	{
		if (!emptySlotItem.IsInWeaponSlot) return;

		var owner = GetItemFromShadowSlot(emptySlotItem.PositionY);
		if (owner is null || RecordId.IsNullOrEmpty(owner.BaseItemId) || !owner.Is2HWeapon) return;

		// Footprint comes from the normal decode (it is what sets Width/Height); the dimmed copy is
		// only the pixels.
		_icons.GetBitmap(owner);
		var ghost = _icons.GetDimmedBitmap(owner);
		if (ghost is null) return;

		var boxUL = SackCollection.GetWeaponLocationOffset(emptySlotItem.PositionY);
		int ow = Math.Max(1, owner.Width), oh = Math.Max(1, owner.Height);
		int offsetX = (SackCollection.WeaponLocationSize.Width - ow) * Cell / 2;
		int offsetY = (SackCollection.WeaponLocationSize.Height - oh) * Cell / 2;

		ctx.DrawImage(ghost, new Rect(ghost.Size),
			new Rect(Border + boxUL.X * Cell + offsetX, Border + boxUL.Y * Cell + offsetY, ow * Cell, oh * Cell));
	}

	/// <summary>Screen top-left of an item (DrawItem: WeaponTopLeft centering + amulet centering).</summary>
	private Point ItemTopLeft(Item item)
	{
		double x, y;
		if (item.IsInWeaponSlot)
		{
			var boxUL = SackCollection.GetWeaponLocationOffset(item.PositionY);
			int offsetX = (SackCollection.WeaponLocationSize.Width - Math.Max(1, item.Width)) * Cell / 2;
			int offsetY = (SackCollection.WeaponLocationSize.Height - Math.Max(1, item.Height)) * Cell / 2;
			x = Border + boxUL.X * Cell + offsetX;
			y = Border + boxUL.Y * Cell + offsetY;
		}
		else
		{
			x = Border + item.PositionX * Cell;
			y = Border + item.PositionY * Cell;
			if (item.IsAmulet)
				x += (SackCollection.GetEquipmentLocationSize(1).Width - Math.Max(1, item.Width)) * Half;
		}
		return new Point(x, y);
	}

	/// <summary>The shaded slot rect for a non-weapon item (FindSlotRect: whole slot, amulet box widened).</summary>
	private Rect SlotRect(Item item)
	{
		int slot = FindEquipmentSlot(item.PositionX, item.PositionY);
		if (slot >= 0 && !SackCollection.IsWeaponSlot(slot))
		{
			var ul = SackCollection.GetEquipmentLocationOffset(slot);
			var size = SackCollection.GetEquipmentLocationSize(slot);
			return new Rect(Border + ul.X * Cell, Border + ul.Y * Cell, size.Width * Cell, size.Height * Cell);
		}
		return new Rect(Border + item.PositionX * Cell, Border + item.PositionY * Cell,
			Math.Max(1, item.Width) * Cell, Math.Max(1, item.Height) * Cell);
	}

	#endregion
}
