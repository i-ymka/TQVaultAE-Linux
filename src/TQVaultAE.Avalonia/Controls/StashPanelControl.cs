using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Application;
using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Avalonia.SaveGame;
using TQVaultAE.Domain.Entities;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// Exact port of the original StashPanel (StashPanel.cs, panelSize 17x16, 4 tabs, no autosort).
///
/// Geometry (scale = 1, BorderPad = 2, ITEMUNITSIZE = 32, HalfUnitSize = 16):
///   panel      = (17*32 + 10 + 2, 16*32 + 60 + 2) = (556, 574)
///   tabs       = StashTab skins at y = 15 (initial sackY 48 - tabH 33); slot = sackW(552)/4/162*162
///                = 138, width = round(0.852*158) = 135, height 33 (not scaled)
///   background = equipment_bg_and_char (Equipment) / caravan_bg (storage tabs), stretched into
///                GetBackgroundRect() = (2, 48, 552, 524)
///   equipment  = 16x14 grid (520x456, items only) at (offsetX 16, tabs.Bottom + offsetY 32) = (16, 80)
///   stash grid = at (2, tabs.Bottom + 16) = (2, 64)
///   stats      = 186x480 at (Right-17-186, tabH+16+25) = (353, 74); Edit button 137x30 in row 0
/// </summary>
public sealed class StashPanelControl : Canvas, IItemBoard
{
	private const double PanelW = 556, PanelH = 574;
	private const double TabY = 15, TabH = 33, TabW = 135, TabSlot = 138;
	private static readonly global::Avalonia.Rect BgRect = new(2, 48, 552, 524);

	private readonly Image _bg;
	private readonly StashTabButton[] _tabs = new StashTabButton[4];
	private static readonly string[] TabNames = { "Equipment", "Transfer Area", "Storage Area", "Relic Vault" };

	private readonly EquipmentPanel _equip;
	private readonly SackPanelControl _stashGrid;
	private readonly Border _statsHost;

	// DisplayPlayerInfo: the Edit button (137x30 MainButton skin, row 0 of the stats table) exists
	// only when AllowCharacterEdit is on (false by default). MainWindow toggles it after the
	// settings dialog (original: stashPanel.UpdatePlayerInfo on EnableCharacterEditChanged).
	private bool _allowCharacterEdit;
	private PlayerInfo _pi;
	private ITranslationService _tr;
	public event Action EditRequested;

	// Containers behind the storage tabs (original stash / transferStash / relicVaultStash fields).
	private Container _stashContainer;     // personal stash (.bst) — per character
	private Container _transferContainer;  // shared winsys.dxb
	private Container _relicContainer;     // shared miscsys.dxb
	private int _current = -1;

	// Original stash-grid placement: maxPanelSize (17x16 units) minus the stash size, in half-units,
	// from (BorderPad, tabs.Bottom) — see StashPanel.CurrentBag setter.
	private const int MaxUnitsW = 17, MaxUnitsH = 16, HalfUnit = 16, BorderPad = 2, TabsBottom = 48;

	public IReadOnlyList<SackPanelControl> Sacks { get; }
	public EquipmentPanel Equipment => _equip;

	/// <summary>Stash tab hovered — show the sack-contents tooltip (original BagButtonTooltip; the
	/// Transfer/Relic tabs have no loaded sack and thus no tooltip, as when the original Sack is null).</summary>
	public event Action<Control, SackCollection> BagTipRequested;
	public event Action BagTipHidden;

	/// <summary>
	/// Per-tab tooltip suppression, by tab index (0 Equipment, 1 Transfer, 2 Storage, 3 Relic Vault).
	/// The original gives each of these four tabs its own switch — DisableTooltipEquipment /
	/// Transfer / Stash / Relic, checked in BagButtonBase.cs:246-249 — and toggles them from the
	/// tab's own context menu. All four were being written by the settings dialog and read by
	/// nobody, so the tooltips came up regardless.
	/// </summary>
	public Func<int, bool> TabTooltipDisabled { get; set; }

	public StashPanelControl(ItemIconRenderer icons)
	{
		Width = PanelW;
		Height = PanelH;

		// Background: painted by the stash panel over its background rect (PaintCallback →
		// GetBackgroundRect), the equipment art on the Equipment tab, caravan on storage tabs.
		_bg = new Image { Width = BgRect.Width, Height = BgRect.Height, Stretch = Stretch.Fill };
		SetLeft(_bg, BgRect.X);
		SetTop(_bg, BgRect.Y);
		Children.Add(_bg);

		// Equipment paperdoll: items only, the composite art above is the backdrop.
		_equip = new EquipmentPanel(icons) { DrawBackground = false };
		SetLeft(_equip, 16);
		SetTop(_equip, 80);
		Children.Add(_equip);

		// Stash grid (storage tabs). Position from the original: (BorderPad, tabs.Bottom + HalfUnit).
		_stashGrid = new SackPanelControl(icons);
		SetLeft(_stashGrid, 2);
		SetTop(_stashGrid, 64);
		Children.Add(_stashGrid);

		// Character stats block: 186x480 at (353, 74), Edit button on top (row 0, both columns).
		_statsHost = new Border { Width = 186, Height = 480 };
		SetLeft(_statsHost, 353);
		SetTop(_statsHost, 74);
		Children.Add(_statsHost);

		// The 4 stash-area tabs. slot = 138, x = 2 + slot*n + (slot - width)/2.
		for (int i = 0; i < 4; i++)
		{
			int idx = i;
			var tab = new StashTabButton(TabNames[i]) { Width = TabW, Height = TabH };
			SetLeft(tab, 2 + Math.Round(TabSlot * i + (TabSlot - TabW) / 2.0));
			SetTop(tab, TabY);
			tab.Click += (_, _) => SelectTab(idx);
			tab.PointerEntered += (_, _) =>
			{
				if (TabTooltipDisabled?.Invoke(idx) == true) return;
				BagTipRequested?.Invoke(tab, TabSack(idx));
			};
			tab.PointerExited += (_, _) => BagTipHidden?.Invoke();
			_tabs[i] = tab;
			Children.Add(tab);
		}

		// Nothing loaded yet: only the Equipment tab shows (AssignSacks hides sack-less tabs).
		_tabs[1].IsVisible = _tabs[2].IsVisible = _tabs[3].IsVisible = false;

		Sacks = new[] { _stashGrid };
		SelectTab(0);
	}

	/// <summary>Show a character: equipment sack for the paperdoll, PlayerInfo for the stats, the
	/// personal stash (Storage Area) and the shared transfer / relic-vault stashes.</summary>
	public void Load(SackCollection equipment, PlayerInfo pi, ITranslationService tr,
		Container stash, Container transfer, Container relicVault)
	{
		_equip.Sack = equipment;
		_stashContainer = stash;
		_transferContainer = transfer;
		_relicContainer = relicVault;

		_pi = pi;
		_tr = tr;
		RebuildStats();

		// StashPanel.AssignSacks: a tab whose stash isn't loaded (no sacks) is hidden — with no
		// character the Storage Area tab disappears; a missing sys file hides Transfer/Relic.
		_tabs[1].IsVisible = _transferContainer is not null;
		_tabs[2].IsVisible = _stashContainer is not null;
		_tabs[3].IsVisible = _relicContainer is not null;

		SelectTab(_current >= 0 && _tabs[_current].IsVisible ? _current : 0);
	}

	public void SelectTab(int idx)
	{
		if (idx < 0 || idx >= 4) return;
		_current = idx;
		for (int i = 0; i < 4; i++) _tabs[i].IsSelectedTab = i == idx;

		bool equipmentTab = idx == 0;
		_equip.IsVisible = equipmentTab;
		_statsHost.IsVisible = equipmentTab;
		_bg.Source = UiAssets.Img(equipmentTab ? "equipment_bg_and_char.png" : "caravan_bg.jpg");

		var container = TabContainer(idx);
		_stashGrid.IsVisible = container is not null;
		_stashGrid.Container = container;

		if (container is not null)
		{
			// Original centering (StashPanel.CurrentBag): offset = (maxPanel - stash) in half-units;
			// the Storage Area tab clamps the height term at 15 units.
			int h = idx == 2 ? Math.Max(15, container.Rows) : container.Rows;
			double offsetX = Math.Max(0, (MaxUnitsW - container.Columns) * HalfUnit);
			double offsetY = Math.Max(0, (MaxUnitsH - h) * HalfUnit);
			SetLeft(_stashGrid, BorderPad + offsetX);
			SetTop(_stashGrid, TabsBottom + offsetY);
		}
	}

	/// <summary>The container shown by a storage tab (null on Equipment / when not loaded).</summary>
	private Container TabContainer(int idx) => idx switch
	{
		1 => _transferContainer,
		2 => _stashContainer,
		3 => _relicContainer,
		_ => null,
	};

	/// <summary>The sack behind a stash tab, for the hover tooltip (original GetSackToolTip).</summary>
	private SackCollection TabSack(int idx)
		=> idx == 0 ? _equip.Sack : TabContainer(idx)?.Sack;

	/// <summary>
	/// Refresh just the stats column after the character editor commits. The sacks and containers are
	/// untouched, so a full Load would be wasteful and would also reset the selected tab.
	/// </summary>
	public void RefreshPlayerInfo(PlayerInfo pi)
	{
		_pi = pi;
		RebuildStats();
	}

	public void SetCharacterEditAllowed(bool allowed)
	{
		if (_allowCharacterEdit == allowed) return;
		_allowCharacterEdit = allowed;
		RebuildStats();
	}

	private void RebuildStats()
	{
		if (_pi is null)
		{
			_statsHost.Child = null;
			return;
		}

		var stats = new PlayerStatsPanel(_pi, _tr);
		if (!_allowCharacterEdit)
		{
			_statsHost.Child = stats;
			return;
		}

		// Edit button 137x30 (MainButton skins) in row 0, stat rows below (DisplayPlayerInfo).
		var edit = new SkinButton(
			UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
			"Edit", fontSize: 16, font: UiAssets.AlbertusMTLight)
		{ Width = 137, Height = 30, HorizontalAlignment = HorizontalAlignment.Center };
		edit.Click += (_, _) => EditRequested?.Invoke();

		var host = new DockPanel();
		DockPanel.SetDock(edit, Dock.Top);
		host.Children.Add(edit);
		host.Children.Add(stats);
		_statsHost.Child = host;
	}

	public void RefreshCounts() { }
}
