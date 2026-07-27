using TQVaultAE.Avalonia.Scaling;
using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Avalonia.SaveGame;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// Exact port of the original VaultPanel geometry (VaultPanel.cs): a fixed-size panel holding one
/// <see cref="SackPanelControl"/> at the bottom, a row of numbered bag buttons directly above it, and
/// a (rotated) auto-sort button on the left. Bag buttons switch which sack the single grid shows.
///
/// Geometry (scale = 1, ITEMUNITSIZE = 32, BorderPad = 2):
///   panel   = (cols*32 + 10 + autosortOffset + 2,  rows*32 + 56 + 2)
///   sack    = (8 + cols*32,  8 + rows*32),  at (autosortOffset+2,  panelH - sackH - 2)
///   bag btn = slot = sackW / numBags; size scale = (sackW/47)/numBags; at (sackX + slot*n + (slot-w)/2, sackY - h)
///   autosort at (sackX - autosortW, sackY)
/// </summary>
public sealed class BagPanelControl : Canvas, IItemBoard
{
	private const int Cell = UIScale.ITEMUNITSIZE;   // design-space cell; scaled once by the root transform
	private const int BorderPad = 2;

	private readonly ItemIconRenderer _icons;
	private readonly int _cols, _rows, _autosortOffset;
	private readonly List<BagTabButton> _bagButtons = new();

	/// <summary>Right-click on a bag tab — the host builds the menu (control, bag index).</summary>
	public event Action<global::Avalonia.Controls.Control, int> BagMenuRequested;

	/// <summary>
	/// Per-bag tooltip suppression. The original keeps this list on the vault itself
	/// (PlayerCollection.DisabledTooltipBagId) and checks it before showing a bag tooltip
	/// (BagButtonBase.cs:255), so it travels with the vault rather than being a global setting.
	/// </summary>
	public Func<int, bool> BagTooltipDisabled { get; set; }

	/// <summary>Decode a game resource id to a bitmap — used for custom bag-tab icons.</summary>
	public Func<TQVaultAE.Domain.Entities.RecordId, global::Avalonia.Media.Imaging.Bitmap> DecodeIcon { get; set; }

	/// <summary>
	/// Re-apply every tab's saved appearance (BagButtonIconInfo lives on the sack, so it arrives
	/// with the vault). Called after a load and after the settings dialog changes one.
	/// </summary>
	public void RefreshTabAppearance()
	{
		for (int i = 0; i < _bagButtons.Count && i < _containers.Count; i++)
			_bagButtons[i].ApplyIconInfo(_containers[i].Sack?.BagButtonIconInfo, DecodeIcon);
	}

	private IReadOnlyList<Container> _containers = Array.Empty<Container>();
	private int _selected = -1;
	private bool _restoringTab;

	/// <summary>
	/// Which bag to open when a vault is loaded, and where to record the user's choice.
	///
	/// The original stores this ON THE VAULT — currentlySelectedSackNumber for the main board,
	/// currentlyFocusedSackNumber for the second one — writes it whenever CurrentBag changes
	/// (VaultPanel.cs:346-358) and restores it in AssignSacks (:453-459), marking sack 0 modified so
	/// it is saved. So a vault reopens on the bag you left it on. This panel always opened bag 1.
	/// </summary>
	public Func<int> InitialTab { get; set; }

	/// <summary>Called when the user changes tab, so the choice can be stored on the vault.</summary>
	public Action<int> TabSelected { get; set; }

	public SackPanelControl Panel { get; }
	public IReadOnlyList<SackPanelControl> Sacks { get; }
	public Container Current => _selected >= 0 && _selected < _containers.Count ? _containers[_selected] : null;

	/// <summary>Autosort button clicked (original AutoSortButtonClick → BagSackPanel.Autosort()).</summary>
	public event Action<SackPanelControl> AutosortRequested;
	/// <summary>Bag tab hovered — show the bag-contents tooltip (original BagButtonTooltip).</summary>
	public event Action<Control, TQVaultAE.Domain.Entities.SackCollection> BagTipRequested;
	public event Action BagTipHidden;

	public BagPanelControl(ItemIconRenderer icons, int cols, int rows, int numAutosort, bool rotatedAutosort)
	{
		_icons = icons;
		_cols = cols;
		_rows = rows;
		_autosortOffset = numAutosort > 0 ? 27 : 0;   // 27px reserved for the (rotated) autosort button

		Width = cols * Cell + 10 + _autosortOffset + BorderPad;
		Height = rows * Cell + 56 + BorderPad;

		double sackW = 8 + cols * Cell;
		double sackH = 8 + rows * Cell;
		double sackX = _autosortOffset + BorderPad;
		double sackY = Height - sackH - BorderPad;

		Panel = new SackPanelControl(_icons);
		SetLeft(Panel, sackX);
		SetTop(Panel, sackY);
		Children.Add(Panel);
		Sacks = new[] { Panel };

		if (numAutosort > 0)
		{
			// Working autosort button (AutoSortButton: Off=up01, Over=over01, On=down01 skins).
			string prefix = rotatedAutosort ? "rotatedautosort" : "autosort";
			var up = UiAssets.Img($"{prefix}up01.png");
			if (up is not null)
			{
				var btn = new SkinButton(up, UiAssets.Img($"{prefix}over01.png"), UiAssets.Img($"{prefix}down01.png"));
				btn.Click += (_, _) => AutosortRequested?.Invoke(Panel);
				SetLeft(btn, sackX - up.Size.Width);
				SetTop(btn, sackY);
				Children.Add(btn);
			}
		}
	}

	public void Load(IReadOnlyList<Container> containers)
	{
		_containers = containers ?? Array.Empty<Container>();

		foreach (var b in _bagButtons) Children.Remove(b);
		_bagButtons.Clear();
		_selected = -1;

		if (_containers.Count == 0)
		{
			Panel.Container = null;
			return;
		}

		double sackW = 8 + _cols * Cell;
		double sackX = GetLeft(Panel);
		double sackY = GetTop(Panel);

		int numBags = _containers.Count;
		const float slotWidth = 43f + 2f * 2f;                 // inventorybag 43 + 2*pad(2) = 47
		float scale = (float)(sackW / slotWidth) / numBags;    // GetBagButtonScale: fills the sack width
		float bagSlotWidth = scale * slotWidth;

		for (int i = 0; i < _containers.Count; i++)
		{
			int idx = i;
			double bw = Math.Round(scale * 43);
			double bh = Math.Round(scale * 38);
			var btn = new BagTabButton((i + 1).ToString()) { Width = bw, Height = bh };

			double offset = bagSlotWidth * i + (bagSlotWidth - bw) / 2.0;
			SetLeft(btn, sackX + Math.Round(offset));
			SetTop(btn, sackY - bh);
			btn.Click += (_, _) => SelectTab(idx);
			// Bag-contents tooltip on hover (original BagButtonTooltip, shown under the button).
			btn.PointerEntered += (_, _) =>
			{
				// A tab with a custom label shows it — BagButtonBase.MouseEnterCallback raises the
				// label tooltip BEFORE the contents one, and independently of the per-bag switch.
				var label = _containers[idx].Sack?.BagButtonIconInfo?.Label;
				global::Avalonia.Controls.ToolTip.SetTip(btn,
					TQVaultAE.Avalonia.Controls.ItemTooltipBuilder.BuildLabelTooltip(label));

				if (BagTooltipDisabled?.Invoke(idx) == true) return;
				BagTipRequested?.Invoke(btn, _containers[idx].Sack);
			};
			btn.PointerExited += (_, _) => BagTipHidden?.Invoke();
			// Right-click opens the bag menu (VaultPanel.BagButtonClick, e.Button == Right).
			btn.PointerPressed += (_, e) =>
			{
				if (e.GetCurrentPoint(btn).Properties.IsRightButtonPressed)
				{
					BagMenuRequested?.Invoke(btn, idx);
					e.Handled = true;
				}
			};

			_bagButtons.Add(btn);
			Children.Add(btn);
		}

		// Reopen on the bag this vault was left on, without writing that choice straight back.
		int initial = 0;
		try { initial = InitialTab?.Invoke() ?? 0; } catch { initial = 0; }
		if (initial < 0 || initial >= _containers.Count) initial = 0;

		_restoringTab = true;
		try { SelectTab(initial); }
		finally { _restoringTab = false; }

		RefreshTabAppearance();
	}

	public void SelectTab(int idx)
	{
		if (idx < 0 || idx >= _containers.Count) return;

		bool changed = idx != _selected;
		_selected = idx;
		Panel.Container = _containers[idx];
		for (int i = 0; i < _bagButtons.Count; i++)
			_bagButtons[i].IsSelectedTab = i == idx;

		if (!changed || _restoringTab) return;

		// The original clears the selection when the bag changes (VaultPanel.cs:533). A selection left
		// behind on a bag that is no longer on screen still answers Ctrl+A, the arrow moves and the
		// multi-item menus — invisibly.
		Panel.ClearSelection();
		TabSelected?.Invoke(idx);
	}

	public void RefreshCounts() { /* bag tooltips are built on hover, so they are always current */ }
}
