using TQVaultAE.Avalonia.Scaling;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using ImageMagick;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Avalonia.SaveGame;
using TQVaultAE.Domain.Entities;
using TQVaultAE.Domain.Helpers;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// One item grid (sack). Rendering is a 1:1 port of the original SackPanel.Rendering.cs paint
/// pipeline: border → shade under items (ItemStyle color + alpha, accent, focus/highlight bumps) →
/// shade under drag → interior grid lines → items (icon + relic overlay + stack number).
/// All colors/alphas/order come from SackPanel.cs / SackPanel.Rendering.cs.
/// </summary>
public sealed class SackPanelControl : Control
{
	/// <summary>
	/// Size of one grid cell in design space. The original computes
	/// UIService.ItemUnitSize = ITEMUNITSIZE * Scale because its GDI drawing happens in device
	/// pixels; our whole tree is scaled once by MainWindow's LayoutTransform (the port of
	/// VaultForm.ScaleForm's `this.Scale(SizeF)`), so here the cell stays ITEMUNITSIZE and reaches
	/// the screen at ITEMUNITSIZE * Scale — the same number. Multiplying by Scale again would
	/// square it. The effective device-space value is <see cref="UIScale.ItemUnitSize"/>.
	/// </summary>
	public const int CellSize = UIScale.ITEMUNITSIZE;
	/// <summary>Border pen width (original BorderWidth = max(4*scale,1); the *scale is the tree transform).</summary>
	public const int Border = 4;

	// SackPanel.cs InitializeComponent colors (exact ARGB).
	private static readonly IBrush BackBrush = new SolidColorBrush(Color.FromRgb(46, 41, 31));
	private static readonly Pen GridPen = new(new SolidColorBrush(Color.FromRgb(142, 140, 129)), 1);
	private static readonly Pen BorderPen = new(new SolidColorBrush(Color.FromRgb(223, 188, 97)), Border);
	private static readonly Color DefaultItemBackgroundColor = Color.FromRgb(220, 220, 220);
	private static readonly Color HighlightValidItemColor = Color.FromRgb(23, 149, 15);
	private static readonly Color HighlightInvalidItemColor = Color.FromRgb(153, 28, 28);
	// HighlightService: search color = TQColor.Indigo, border = TQColor.Red, pen width 4.
	private static readonly Color HighlightSearchItemColor = ToAv(TQColor.Indigo.Color());
	private static readonly Pen HighlightSearchItemBorder = new(new SolidColorBrush(ToAv(TQColor.Red.Color())), 4);

	// USettings.ItemBGColorOpacity default = 15, clamped at 127 (SackPanel.UserAlpha). Mutable so
	// the settings dialog's Item BG Alpha slider takes effect live (original re-reads USettings).
	private static int _userAlpha = 15;
	internal static int UserAlpha
	{
		get => _userAlpha;
		set => _userAlpha = Math.Min(127, Math.Max(0, value));
	}

	/// <summary>USettings.EnableItemRequirementRestriction, kept in sync by the settings dialog.</summary>
	internal static bool RequirementRestriction { get; set; }

	/// <summary>
	/// "Can the current character use this item" — the original's SackPanel.PlayerMeetRequierements,
	/// which needs the item provider and the current player. Both live outside this control, so it is
	/// injected as a predicate rather than reaching into services from the render path.
	/// </summary>
	internal static Func<Item, bool> MeetsRequirements { get; set; }

	// ItemStyles that use their style color as the background shade (SackPanel.ItemStyleBackGroundColorEnable).
	private static readonly HashSet<ItemStyle> StyleColorEnabled = new()
	{
		ItemStyle.Epic, ItemStyle.Legendary, ItemStyle.Rare, ItemStyle.Common, ItemStyle.Relic,
		ItemStyle.Artifact, ItemStyle.Quest, ItemStyle.Scroll, ItemStyle.Formulae, ItemStyle.Parchment,
	};

	private static readonly Bitmap Medallion = UiAssets.Img("tqmedallion.JPG");

	private readonly ItemIconRenderer _icons;
	private readonly int _defaultCols, _defaultRows;   // original: the panel size is fixed at creation
	private Container _container;
	private Item _hover;                       // focusedItem (LastCellWithFocus) equivalent
	private HashSet<Item> _highlight;          // HighlightService.HighlightedItems equivalent (null = off)
	private HashSet<Item> _selected;           // selectedItems (ctrl-click / shift rubber band)
	private Rect? _rubberBand;                 // mouseDraw rectangle (start..current)

	private bool _dropActive;
	private int _dropCol, _dropRow, _dropW, _dropH;
	private bool _dropOk;
	private Item _dragHidden;                  // DragInfo.Item: hidden while being dragged (original skips it)

	/// <summary>
	/// <paramref name="defaultCols"/>/<paramref name="defaultRows"/> give the panel its fixed grid
	/// size like the original SackPanel constructor does — with them set, a null container renders
	/// the tqmedallion placeholder at that size ("Draw the medallion if the sack is not created").
	/// </summary>
	public SackPanelControl(ItemIconRenderer icons, int defaultCols = 0, int defaultRows = 0)
	{
		_icons = icons;
		_defaultCols = defaultCols;
		_defaultRows = defaultRows;
	}

	public Container Container
	{
		get => _container;
		set
		{
			_container = value;
			_hover = null;
			InvalidateMeasure();
			InvalidateVisual();
		}
	}

	public Item HoverItem => _hover;
	public int Columns => _container?.Columns ?? _defaultCols;
	public int Rows => _container?.Rows ?? _defaultRows;

	protected override Size MeasureOverride(Size availableSize)
	{
		if (Columns == 0 || Rows == 0) return new Size(0, 0);
		// Original: size = 2*borderPen.Width + ItemUnitSize*n.
		return new Size(Border * 2 + Columns * CellSize, Border * 2 + Rows * CellSize);
	}

	#region Hit testing / placement (unchanged logic)

	public (int Col, int Row) CellAt(Point p)
	{
		if (_container is null) return (-1, -1);
		int col = (int)((p.X - Border) / CellSize);
		int row = (int)((p.Y - Border) / CellSize);
		if (col < 0 || row < 0 || col >= Columns || row >= Rows) return (-1, -1);
		return (col, row);
	}

	public Item ItemAt(Point p)
	{
		var (col, row) = CellAt(p);
		if (col < 0) return null;
		return ItemAtCell(col, row);
	}

	public Item ItemAtCell(int col, int row)
	{
		if (_container is null) return null;
		foreach (var item in _container.Sack)
		{
			if (item.IsInWeaponSlot) continue;
			// "Skip over empty items" (SackPanel.FindItem, SackPanel.cs:630). A sack can carry empty
			// placeholder entries; without this test one of them answers a hit test and can be picked
			// up as if it were an item.
			if (RecordId.IsNullOrEmpty(item.BaseItemId)) continue;
			if (col >= item.PositionX && col < item.PositionX + Math.Max(1, item.Width)
			 && row >= item.PositionY && row < item.PositionY + Math.Max(1, item.Height))
				return item;
		}
		return null;
	}

	public bool CanPlace(Item moving, int col, int row)
		=> FitsInBounds(moving, col, row) && ItemsUnder(moving, col, row).Count == 0;

	/// <summary>Bounds check for a drop footprint (the original "cells under us" non-empty test).</summary>
	public bool FitsInBounds(Item moving, int col, int row)
		=> DragLogic.FitsInBounds(_container, moving, col, row);

	/// <summary>Items intersecting the drop footprint, excluding <paramref name="moving"/> itself
	/// (original ItemsUnderDragItem: a drop is legal when this has at most one entry).</summary>
	public List<Item> ItemsUnder(Item moving, int col, int row)
		=> DragLogic.ItemsUnder(_container, moving, col, row);

	#endregion

	#region Autosort — 1:1 port of SackPanel.SackManagement.Autosort()

	// Original SackPanel.sortVertical: toggled on every sort so repeated clicks alternate layout.
	private bool _sortVertical;

	/// <summary>
	/// Sorts the items in this sack (SackPanel.SackManagement.cs:32-147): order by size desc, group
	/// desc, id, relic-completeness desc; place greedily row- or column-major (direction alternates per
	/// click); on failure restore the backup sack unchanged. The caller guards against an active drag.
	/// </summary>
	public void Autosort()
	{
		if (_container?.Sack is null) return;
		var sack = _container.Sack;

		// Sort the items and put them in a temporary sack.
		SackCollection tempSack = new SackCollection();
		var autoSortQuery = from Item item in sack
							orderby (((item.Height * 3) + item.Width) * 100) descending, item.ItemGroup descending, item.BaseItemId, item.IsRelicComplete descending
							select item;

		foreach (Item item in autoSortQuery)
			tempSack.AddItem(item);

		if (tempSack == null || tempSack.IsEmpty)
			return;

		SackCollection backUpSack = sack.Duplicate();

		sack.EmptySack();
		// Toggle sorting direction.
		_sortVertical = !_sortVertical;

		int param1 = Rows;
		int param2 = Columns;
		if (_sortVertical)
		{
			param1 = Columns;
			param2 = Rows;
		}

		foreach (Item tempItem in tempSack)
		{
			bool itemPlaced = false;
			int offset;

			if (_sortVertical)
				offset = tempItem.Width - 1;
			else
				offset = tempItem.Height - 1;

			for (int j = 0; j < param1 - offset; ++j)
			{
				for (int k = 0; k < param2; ++k)
				{
					List<Item> foundItems;
					if (_sortVertical)
					{
						foundItems = FindAllItems(j, k, tempItem.Width, tempItem.Height);
						if ((foundItems == null || foundItems.Count == 0) && tempItem.Width + j <= Columns)
						{
							if (k + tempItem.Height <= Rows)
							{
								tempItem.PositionX = j;
								tempItem.PositionY = k;
								sack.AddItem(tempItem);
								itemPlaced = true;
							}

							break;
						}
						else
							k += foundItems[0].Height - 1;
					}
					else
					{
						foundItems = FindAllItems(k, j, tempItem.Width, tempItem.Height);
						if ((foundItems == null || foundItems.Count == 0) && tempItem.Height + j <= Rows)
						{
							if (k + tempItem.Width <= Columns)
							{
								tempItem.PositionX = k;
								tempItem.PositionY = j;
								sack.AddItem(tempItem);
								itemPlaced = true;
							}

							break;
						}
						else
							k += foundItems[0].Width - 1;
					}
				}

				if (itemPlaced)
					break;
			}

			if (!itemPlaced)
			{
				// Could not fit everything back: restore the original layout untouched.
				_sortVertical = !_sortVertical;
				sack.EmptySack();

				foreach (Item item in backUpSack)
					sack.AddItem(item.Clone());

				sack.IsModified = false;
				InvalidateVisual();
				return;
			}
		}

		InvalidateVisual();
	}

	/// <summary>Find all items intersecting a cell rectangle (SackPanel.FindAllItems port).</summary>
	private List<Item> FindAllItems(int cellX, int cellY, int cellW, int cellH)
	{
		var items = new List<Item>();
		int maxX = cellX + cellW;
		int maxY = cellY + cellH;

		for (int x = cellX; x < maxX; ++x)
		{
			for (int y = cellY; y < maxY; ++y)
			{
				Item item = ItemAtCell(x, y);
				if (item != null)
				{
					if (!items.Contains(item))
						items.Add(item);

					// Skip to the bottom cell of the found item (original: y = this.CellBottom(item)).
					y = item.PositionY + Math.Max(1, item.Height) - 1;
				}
			}
		}

		return items;
	}

	#endregion

	#region State setters

	/// <summary>Hide the item being dragged out of this sack (original: paint skips DragInfo.Item).</summary>
	public void SetDragSource(Item item)
	{
		_dragHidden = item;
		InvalidateVisual();
	}

	public void ClearDragSource()
	{
		if (_dragHidden is null) return;
		_dragHidden = null;
		InvalidateVisual();
	}

	/// <summary>Area under the drag item (PaintAreaUnderDragItem): valid green / invalid red, opaque.</summary>
	public void SetDropPreview(Item moving, int col, int row, bool ok)
	{
		_dropActive = true;
		_dropCol = col; _dropRow = row;
		_dropW = Math.Max(1, moving?.Width ?? 1); _dropH = Math.Max(1, moving?.Height ?? 1);
		_dropOk = ok;
		InvalidateVisual();
	}

	public void ClearDropPreview()
	{
		if (!_dropActive) return;
		_dropActive = false;
		InvalidateVisual();
	}

	public bool SetHover(Item item)
	{
		if (ReferenceEquals(item, _hover)) return false;
		_hover = item;
		InvalidateVisual();
		return true;
	}

	/// <summary>The selected set (ctrl-click / rubber band), or null when nothing is selected.</summary>
	public IReadOnlyCollection<Item> SelectedItems => _selected;

	/// <summary>Toggle one item in the selection — AddFocusedItemToSelectedItems.</summary>
	public void ToggleSelected(Item item)
	{
		if (item is null) return;
		_selected ??= new HashSet<Item>();
		if (!_selected.Remove(item)) _selected.Add(item);
		if (_selected.Count == 0) _selected = null;
		InvalidateVisual();
	}

	/// <summary>
	/// Port of SackPanel.SelectAllItems (Selection.cs:47) — Ctrl+A. Replaces whatever was selected.
	/// </summary>
	public void SelectAll()
	{
		if (_container?.Sack is null) return;
		_selected = SelectionLogic.SelectAll(_container.Sack);
		InvalidateVisual();
	}

	/// <summary>
	/// Port of SackPanel.SelectAllHighlightedItems (Selection.cs:64) — Ctrl+S. Selects the items of
	/// THIS sack that the highlight filter currently matches; the original intersects
	/// HighlightService.HighlightedItems with its own sack the same way.
	/// </summary>
	public void SelectAllHighlighted()
	{
		if (_container?.Sack is null) return;
		_selected = SelectionLogic.SelectHighlighted(_container.Sack, _highlight);
		InvalidateVisual();
	}

	/// <summary>
	/// Port of SackPanel.MoveSelectedItemsInSack (Selection.cs:83) — Alt+W/A/S/D. Nudges the whole
	/// selection one cell, and moves NOTHING unless every selected item can move: anything blocked by
	/// an unselected item or by the sack edge cancels the entire operation, exactly as the original.
	/// </summary>
	/// <returns>true when the items were moved.</returns>
	public bool MoveSelectionBy(int offsetX, int offsetY)
	{
		if (_container?.Sack is null) return false;
		if (!SelectionLogic.MoveSelection(_container.Sack, _selected, Columns, Rows, offsetX, offsetY)) return false;
		InvalidateVisual();
		return true;
	}

	/// <summary>Clear the selection — OnClearAllItemsSelected.</summary>
	public void ClearSelection()
	{
		if (_selected is null && _rubberBand is null) return;
		_selected = null;
		_rubberBand = null;
		InvalidateVisual();
	}

	/// <summary>
	/// Update the rubber band and select everything it covers — SelectItemsInMouseDraw. The original
	/// only ever ADDS to the selection while dragging; it clears once, when the drag starts.
	/// </summary>
	public void UpdateRubberBand(Rect? band)
	{
		_rubberBand = band;
		if (band is { } r)
		{
			_selected ??= new HashSet<Item>();
			foreach (var item in _container?.Sack ?? Enumerable.Empty<Item>())
			{
				if (item is null || RecordId.IsNullOrEmpty(item.BaseItemId)) continue;
				if (item.IsInWeaponSlot) continue;
				if (ItemRect(item).Intersects(r)) _selected.Add(item);
			}
			if (_selected.Count == 0) _selected = null;
		}
		InvalidateVisual();
	}

	/// <summary>Search-highlight set (HighlightService.HighlightedItems). Null clears.</summary>
	public void SetHighlight(HashSet<Item> matches)
	{
		_highlight = matches;
		InvalidateVisual();
	}

	#endregion

	#region Rendering — 1:1 port of SackPanel.Rendering.cs PaintCallback

	public override void Render(DrawingContext ctx)
	{
		if (_container is null)
		{
			// "Draw the medallion if the sack is not created" (SackPanel.Rendering PaintCallback).
			if (Medallion is not null && Columns > 0 && Rows > 0)
				ctx.DrawImage(Medallion, new Rect(Medallion.Size),
					new Rect(0, 0, Border * 2 + Columns * CellSize, Border * 2 + Rows * CellSize));
			return;
		}

		double w = Border * 2 + Columns * CellSize;
		double h = Border * 2 + Rows * CellSize;

		// Panel background (original panel BackColor #2E291F under the grid).
		ctx.FillRectangle(BackBrush, new Rect(0, 0, w, h));

		// Materialize item bitmaps first: GetBitmap derives Width/Height (cell footprint) as the
		// original UIService.GetBitmap does, and the shading pass below needs those sizes.
		foreach (var item in _container.Sack)
			if (!item.IsInWeaponSlot) _icons.GetBitmap(item);

		// 1) Border — DrawBorder: DrawRectangle(borderPen, 0, 0, Width, Height). GDI centres the
		// 4px pen on the CONTROL EDGE and clips the outer half, so only 2px of gold are visible
		// inside each edge (measured on the running original).
		using (ctx.PushClip(new Rect(0, 0, w, h)))
			ctx.DrawRectangle(null, BorderPen, new Rect(0, 0, w, h));

		// 2) Shade the area under all the items (PaintAreaUnderItem).
		foreach (var item in _container.Sack)
		{
			if (item.IsInWeaponSlot) continue;
			if (ReferenceEquals(item, _dragHidden)) continue;   // do not draw the dragged item

			bool showAccent = true;
			int alpha = UserAlpha;
			Color backgroundColor = GetItemBackgroundColor(item);

			// USettings.EnableItemRequirementRestriction (SackPanel.Rendering.cs:156): when the setting
			// is on and the current character cannot meet the item's requirements, it is shaded with the
			// invalid colour so unusable gear is obvious at a glance.
			if (RequirementRestriction && MeetsRequirements is not null && !MeetsRequirements(item))
			{
				backgroundColor = HighlightInvalidItemColor;
				// "Un-equippable items do not show the accent" — the red shade IS the signal, and the
				// gold accent on top of it reads as a normal item (SackPanel.Rendering.cs:163-167).
				showAccent = false;
				alpha = AdjustAlpha(alpha);
			}

			bool highlight = false;
			if (_highlight is not null && _highlight.Contains(item))
			{
				highlight = true;
				backgroundColor = HighlightSearchItemColor;
				alpha = AdjustAlpha(alpha);
			}

			// Item under the drag footprint → valid/invalid shade (single item = valid color).
			if (_dropActive && ItemIntersectsDrop(item))
			{
				backgroundColor = CountItemsUnderDrop() > 1 ? HighlightInvalidItemColor : HighlightValidItemColor;
				alpha = AdjustAlpha(alpha);
			}

			// Selected items bump the alpha, exactly as the hovered one does — the original applies
			// the same AdjustAlpha for selection (SackPanel.Rendering.cs:171-172) rather than giving
			// selection a colour of its own.
			if (_selected is not null && _selected.Contains(item))
				alpha = AdjustAlpha(alpha);

			// Focused (hovered) item bumps the alpha (original: item == focusedItem).
			if (!_dropActive && ReferenceEquals(item, _hover))
				alpha = AdjustAlpha(alpha);

			var rect = ItemRect(item);
			ctx.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)alpha, backgroundColor.R, backgroundColor.G, backgroundColor.B)), rect);
			if (highlight)
				ctx.DrawRectangle(null, HighlightSearchItemBorder, rect);

			if (showAccent && HasItemBackgroundColor(item))
			{
				var accent = GetTintedAccent(backgroundColor, AdjustAlpha(alpha));
				if (accent is not null)
					ctx.DrawImage(accent, new Rect(accent.Size), rect);
			}
		}

		// 3) Shade the area under the drag item (PaintAreaUnderDragItem): opaque valid/invalid fill.
		if (_dropActive)
		{
			var dr = new Rect(Border + _dropCol * CellSize, Border + _dropRow * CellSize, _dropW * CellSize, _dropH * CellSize);
			ctx.FillRectangle(new SolidColorBrush(_dropOk ? HighlightValidItemColor : HighlightInvalidItemColor), dr);
		}

		// 4) Grid — interior lines only (DrawGrid: x/y from 1 to size-1).
		for (int c = 1; c < Columns; c++)
		{
			double x = Border + c * CellSize + 0.5;
			ctx.DrawLine(GridPen, new Point(x, Border), new Point(x, Border + Rows * CellSize));
		}
		for (int r = 1; r < Rows; r++)
		{
			double y = Border + r * CellSize + 0.5;
			ctx.DrawLine(GridPen, new Point(Border, y), new Point(Border + Columns * CellSize, y));
		}

		// 5) Items (PaintItems → DrawItem: icon, relic overlay, stack number).
		foreach (var item in _container.Sack)
		{
			if (item.IsInWeaponSlot) continue;
			if (ReferenceEquals(item, _dragHidden)) continue;
			if (RecordId.IsNullOrEmpty(item.BaseItemId)) continue;
			DrawItem(ctx, item, ItemRect(item));
		}

		// 6) The rubber band, drawn last so it sits over the items — a plain white outline, which is
		// all the original draws (SackPanel.Rendering.cs:59-60, Pens.White).
		if (_rubberBand is { } band)
			ctx.DrawRectangle(null, new Pen(Brushes.White, 1), band);
	}

	private void DrawItem(DrawingContext ctx, Item item, Rect rect)
	{
		var bmp = _icons.GetBitmap(item);
		if (bmp is not null)
			ctx.DrawImage(bmp, new Rect(bmp.Size), rect);
		else
			ctx.DrawRectangle(null, GridPen, rect);

		// Relic overlay in the bottom-right cell of socketed items.
		if (item.HasRelicOrCharmSlot1 || item.HasRelicOrCharmSlot2)
		{
			var overlay = _icons.RelicOverlay;
			if (overlay is not null)
			{
				double x2 = rect.X + (Math.Max(1, item.Width) - 1) * CellSize;
				double y2 = rect.Y + (Math.Max(1, item.Height) - 1) * CellSize;
				ctx.DrawImage(overlay, new Rect(overlay.Size), new Rect(x2, y2, overlay.Size.Width, overlay.Size.Height));
			}
		}

		// Stack number: Arial 10px White, right-justified along the bottom of the item.
		if (item.HasNumber && !(item.DoesStack && item.Number == 1))
		{
			var ft = new FormattedText(
				item.Number.ToString(CultureInfo.CurrentCulture),
				CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
				new Typeface("Arial"), 10, Brushes.White);
			double fy = rect.Y + Math.Max(1, item.Height) * CellSize - 1 - 0.75 * ft.Height - 1.0;
			double fx = rect.X + Math.Max(1, item.Width) * CellSize - ft.Width - 1;
			ctx.DrawText(ft, new Point(fx, fy));
		}
	}

	private Rect ItemRect(Item item)
	{
		double x = Border + item.PositionX * CellSize;
		double y = Border + item.PositionY * CellSize;
		return new Rect(x, y, Math.Max(1, item.Width) * CellSize, Math.Max(1, item.Height) * CellSize);
	}

	private bool ItemIntersectsDrop(Item item)
	{
		int iw = Math.Max(1, item.Width), ih = Math.Max(1, item.Height);
		return _dropCol < item.PositionX + iw && _dropCol + _dropW > item.PositionX
			&& _dropRow < item.PositionY + ih && _dropRow + _dropH > item.PositionY;
	}

	private int CountItemsUnderDrop()
	{
		int n = 0;
		foreach (var it in _container.Sack)
		{
			if (it.IsInWeaponSlot || ReferenceEquals(it, _dragHidden)) continue;
			if (ItemIntersectsDrop(it)) n++;
		}
		return n;
	}

	#endregion

	#region Original color helpers (SackPanel.cs / SackPanel.Rendering.cs)

	/// <summary>AdjustAlpha: +64, clamped to [127, 255].</summary>
	internal static int AdjustAlpha(int alpha)
	{
		alpha += 64;
		if (alpha < 127) alpha = 127;
		if (alpha > 255) alpha = 255;
		return alpha;
	}

	internal static Color GetItemBackgroundColor(Item item)
		=> HasItemBackgroundColor(item) ? ToAv(item.ItemStyle.Color()) : DefaultItemBackgroundColor;

	internal static bool HasItemBackgroundColor(Item item)
		=> StyleColorEnabled.Contains(item.ItemStyle);

	private static Color ToAv(System.Drawing.Color c) => Color.FromRgb(c.R, c.G, c.B);

	// Shared with EquipmentPanel (same HighlightService colors / user alpha).
	internal static Color SearchHighlightColor => HighlightSearchItemColor;
	internal static IPen SearchHighlightBorder => HighlightSearchItemBorder;
	internal static int DefaultUserAlpha => UserAlpha;

	// ItemAccent.png tinted per (color, alpha) — the original's ColorMatrix channel-multiply,
	// reproduced once per color via ImageMagick and cached.
	private static byte[] _accentPng;
	private static readonly Dictionary<uint, Bitmap> _accentCache = new();

	internal static Bitmap GetTintedAccent(Color color, int alpha)
	{
		uint key = ((uint)alpha << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
		if (_accentCache.TryGetValue(key, out var cached)) return cached;

		Bitmap result = null;
		try
		{
			if (_accentPng is null)
			{
				using var s = AssetLoader.Open(new Uri("avares://TQVaultAE.Avalonia/Assets/Img/ItemAccent.png"));
				using var ms = new MemoryStream();
				s.CopyTo(ms);
				_accentPng = ms.ToArray();
			}

			using var img = new MagickImage(_accentPng);
			// ColorMatrix: Matrix00=R/255, Matrix11=G/255, Matrix22=B/255, Matrix33=alpha/255.
			img.Evaluate(Channels.Red, EvaluateOperator.Multiply, color.R / 255.0);
			img.Evaluate(Channels.Green, EvaluateOperator.Multiply, color.G / 255.0);
			img.Evaluate(Channels.Blue, EvaluateOperator.Multiply, color.B / 255.0);
			img.Alpha(AlphaOption.Set);
			img.Evaluate(Channels.Alpha, EvaluateOperator.Multiply, alpha / 255.0);

			using var outMs = new MemoryStream();
			img.Format = MagickFormat.Png;
			img.Write(outMs);
			outMs.Seek(0, SeekOrigin.Begin);
			result = new Bitmap(outMs);
		}
		catch { result = null; }

		_accentCache[key] = result;
		return result;
	}

	#endregion
}
