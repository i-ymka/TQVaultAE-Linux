using TQVaultAE.Avalonia.Scaling;
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Avalonia.SaveGame;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// Exact port of the original PlayerPanel geometry (PlayerPanel.cs): the character's main inventory
/// (12x5) on the left and a bag panel (8x5) on the right, side by side, with the numbered bag buttons
/// above the bag panel and two auto-sort buttons above each grid.
///
/// Geometry (scale = 1, BorderPad = 2):
///   panel = ((mainW+bagW)*32 + 24,  max(mainH,bagH)*32 + 58)  = (664, 218) for 12x5 + 8x5
///   main sack (8 + 12*32) at (2, H - mainSackH - 2)
///   bag  sack (8 +  8*32) at (main.Right + 2, H - bagSackH - 2)
///   bag buttons above bag sack (scale = (bagSackW/47)/(numBags*2))
///   autosort[0] above main @(main.X, main.Y-27); autosort[1] above bag @(bag.Right-92, bag.Y-27)
/// </summary>
public sealed class PlayerPanelControl : Canvas, IItemBoard
{
	private const int Cell = UIScale.ITEMUNITSIZE;   // design-space cell; scaled once by the root transform
	private const int BorderPad = 2;

	private readonly ItemIconRenderer _icons;
	private readonly int _numBags;
	private readonly double _bagW;
	private readonly List<BagTabButton> _bagButtons = new();

	private readonly SackPanelControl _main;
	private readonly SackPanelControl _bag;
	private readonly List<SkinButton> _autoSortButtons = new();   // [0]=main, [1]=bag
	private IReadOnlyList<Container> _bagContainers = Array.Empty<Container>();
	private bool _hasPlayer;
	private int _selectedBag = -1;

	public IReadOnlyList<SackPanelControl> Sacks { get; }

	/// <summary>Autosort button clicked (original PlayerPanel.AutoSortButtonClick: 0=main, 1=bag).</summary>
	public event Action<SackPanelControl> AutosortRequested;
	/// <summary>Bag tab hovered — show the bag-contents tooltip (original BagButtonTooltip).</summary>
	public event Action<Control, TQVaultAE.Domain.Entities.SackCollection> BagTipRequested;
	public event Action BagTipHidden;

	public PlayerPanelControl(ItemIconRenderer icons, int mainCols, int mainRows, int bagCols, int bagRows, int numBags)
	{
		_icons = icons;
		_numBags = numBags;

		Width = (mainCols + bagCols) * Cell + 24;
		Height = Math.Max(mainRows, bagRows) * Cell + 58;

		double mainW = 8 + mainCols * Cell, mainH = 8 + mainRows * Cell;
		double bagW = 8 + bagCols * Cell, bagH = 8 + bagRows * Cell;
		_bagW = bagW;

		// Fixed grid sizes as the original SackPanel constructor: a missing sack renders the
		// tqmedallion placeholder instead of collapsing.
		_main = new SackPanelControl(_icons, mainCols, mainRows);
		SetLeft(_main, BorderPad);
		SetTop(_main, Height - mainH - BorderPad);
		Children.Add(_main);

		double bagX = BorderPad + mainW + BorderPad;
		double bagY = Height - bagH - BorderPad;
		_bag = new SackPanelControl(_icons, bagCols, bagRows);
		SetLeft(_bag, bagX);
		SetTop(_bag, bagY);
		Children.Add(_bag);

		// Auto-sort buttons (non-rotated 92x27): one above the main grid, one above the bag grid.
		AddAutoSort(BorderPad, Height - mainH - BorderPad, () => _main);          // over main (button 0)
		var asImg = UiAssets.Img("autosortup01.png");
		double asW = asImg?.Size.Width ?? 92;
		AddAutoSort(bagX + bagW - asW, bagY, () => _bag);                         // over bag (button 1)

		// Bag tab buttons 1..numBags exist from creation (original CreateBagButtons in the ctor);
		// tabs whose sack is absent in the save select an empty (medallion) grid.
		const float slotWidth = 43f + 2f * 2f;                       // 47
		float scale = (float)(bagW / slotWidth) / (numBags * 2);     // GetBagButtonScale (player: *2)
		if (scale <= 0) scale = 0.7f;
		float bagSlotWidth = scale * slotWidth;

		for (int i = 0; i < numBags; i++)
		{
			int idx = i;
			double bw = Math.Round(scale * 43), bh = Math.Round(scale * 38);
			var btn = new BagTabButton((i + 1).ToString()) { Width = bw, Height = bh };
			double offset = bagSlotWidth * i + (bagSlotWidth - bw) / 2.0;
			SetLeft(btn, bagX + Math.Round(offset));
			SetTop(btn, bagY - bh);
			btn.Click += (_, _) => SelectBag(idx);
			// Bag-contents tooltip on hover (original BagButtonTooltip; null sack = no tooltip).
			btn.PointerEntered += (_, _) => BagTipRequested?.Invoke(btn, idx < _bagContainers.Count ? _bagContainers[idx].Sack : null);
			btn.PointerExited += (_, _) => BagTipHidden?.Invoke();
			_bagButtons.Add(btn);
			Children.Add(btn);
		}

		Sacks = new[] { _main, _bag };

		Load(null);   // no player yet: bag tabs + autosort hidden, both grids show the medallion
	}

	private void AddAutoSort(double x, double sackTop, Func<SackPanelControl> target)
	{
		var up = UiAssets.Img("autosortup01.png");
		if (up is null) return;
		var btn = new SkinButton(up, UiAssets.Img("autosortover01.png"), UiAssets.Img("autosortdown01.png"));
		btn.Click += (_, _) => AutosortRequested?.Invoke(target());
		SetLeft(btn, x);
		SetTop(btn, sackTop - up.Size.Height);
		_autoSortButtons.Add(btn);
		Children.Add(btn);
	}

	/// <summary>Load a character: the main sack is the first container; PlayerBag containers map onto
	/// the bag tabs. Visibility follows the original AssignSacks/UnhideAutoSortButtons: no player (or
	/// no sacks) hides every bag tab and both autosort buttons; a player without extra bags keeps only
	/// the main autosort, the bag grid renders the medallion placeholder.</summary>
	public void Load(IReadOnlyList<Container> containers)
	{
		containers ??= Array.Empty<Container>();
		_hasPlayer = containers.Count > 0;
		_main.Container = _hasPlayer ? containers[0] : null;

		_bagContainers = containers.Where(c => c.Kind == ContainerKind.PlayerBag).ToList();
		int numberOfBags = _bagContainers.Count;   // = player.NumberOfSacks - BagPanelOffset(1)

		for (int i = 0; i < _bagButtons.Count; i++)
			_bagButtons[i].IsVisible = _hasPlayer && i < numberOfBags;

		if (_autoSortButtons.Count > 0)
			_autoSortButtons[0].IsVisible = _hasPlayer;
		if (_autoSortButtons.Count > 1)
			_autoSortButtons[1].IsVisible = _hasPlayer && numberOfBags > 0;

		SelectBag(0);
	}

	/// <summary>
	/// Show one of the character's bags. Public because "go to search result" has to be able to open
	/// the bag the hit is in — the original does exactly that (MainForm.Search.cs:124,
	/// <c>playerPanel.CurrentBag = SackNumber - 1</c>) before selecting the item. Without it a hit in
	/// bag 3 selected an item on a bag that was not on screen and nothing appeared to happen.
	/// </summary>
	public void SelectBag(int idx)
	{
		if (idx < 0 || idx >= _numBags) return;

		bool changed = idx != _selectedBag;
		_selectedBag = idx;
		_bag.Container = idx < _bagContainers.Count ? _bagContainers[idx] : null;
		for (int i = 0; i < _bagButtons.Count; i++)
			_bagButtons[i].IsSelectedTab = i == idx;

		// A selection left on a bag that is no longer shown still answers Ctrl+A and the moves
		// (VaultPanel.cs:533 clears it on every bag change).
		if (changed) _bag.ClearSelection();
	}

	public void RefreshCounts() { /* per-bag tooltips are static labels */ }
}
