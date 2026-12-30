using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Avalonia.Scaling;
using TQVaultAE.Avalonia.SaveGame;
using TQVaultAE.Domain.Entities;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// Main window, ported 1:1 (by code) from the original WinForms VaultForm: borderless window with the
/// stone background, decorative border frame, top toolbar (Configure / Show Vault / Search / Save /
/// Exit) on MainButton skins, gold "TQVault" logo, Vault / Character drop-downs, and two side-by-side
/// item boards (character | vault) with a character stats panel. Tooltips and drag &amp; drop are drawn
/// on an in-window overlay so behaviour is identical across Linux WMs / Wayland compositors.
/// </summary>
public sealed class MainWindow : Window
{
	private static readonly IBrush Gold = new SolidColorBrush(Color.FromRgb(216, 195, 112));   // logo #D8C370
	private static readonly IBrush DarkBrown = new SolidColorBrush(Color.FromRgb(51, 44, 28)); // chrome text #332C1C

	private readonly SaveGameService _svc;
	private readonly PlayerPanelControl _left;  // character panel (exact PlayerPanel geometry)
	private readonly BagPanelControl _right;    // vault panel (exact VaultPanel geometry)
	private readonly ComboBox _vaultCombo;
	private readonly CharacterCombo _charCombo;  // custom control (ComboBoxCharacter port)
	private ComboBox _secondaryVaultCombo;   // second vault selector (original has it in the right combo box)
	private readonly StashPanelControl _stash;    // stash panel: 4 area tabs + paperdoll + stats + stash grid

	// The SECOND vault. "Show Vault" swaps the right-hand column between the character (player panel
	// over the stash panel) and a second vault, so items can be moved from one vault straight into
	// another (MainForm.Panel.cs:60-125). It is built hidden and populated on first use, exactly as
	// the original leaves it hidden until the button is pressed.
	private readonly BagPanelControl _second;
	private Canvas _secondarySelector;            // chest + secondary vault combo row
	private Canvas _characterSelector;            // the character combo row it replaces
	private Canvas _rightComboBlock;         // flowLayoutPanelRightComboBox — holds whichever selector is up
	private bool _secondVaultShown;
	private string _secondVaultName;
	private readonly Canvas _popupLayer;     // hit-test-visible layer hosting the character dropdown

	private readonly Canvas _overlay;
	private readonly Border _tip;
	private readonly Border _bagTip;   // bag-contents tooltip shown under a hovered bag/stash tab
	private readonly Image _ghost;
	private readonly TextBlock _status;
	private readonly TextBox _highlightBox;   // "Highlight items having :" search
	private Item _hoverItem;
	private SackPanelControl _hoverSack;   // the panel _hoverItem lives in, for the copy shortcut

	// The panel the keyboard talks to. In the original every SackPanel handles its own keys and takes
	// focus from MouseEnterCallback (`this.Select()`), so "the panel under the pointer" IS the key
	// target — including when the pointer is over an empty cell, which is why this is tracked
	// separately from _hoverSack (that one needs an item under the pointer).
	private SackPanelControl _focusSack;

	private string _rightVaultName;  // non-null when the right board shows a vault (savable)

	private Canvas _toolbarCanvas;     // menu buttons layer, rebuilt when settings change visibility
	private bool _restartRequested;    // Application.Restart port: relaunch after the close-time save

	// First vault-combo entry (original GetVaultList adds Resources.MainFormMaintainVault, which
	// opens the VaultMaintenanceDialog — dialog territory here, so selecting it reverts).
	private const string MaintainVaultEntry = "Maintain Vault Files...";
	private bool _vaultComboReverting;

	// Drag state — mirrors the original ItemDragInfo: the item stays (hidden) in its source sack
	// until placed; pick-up can be click-click (original model) or press-drag-release.
	private bool _dragging;
	private Item _dragItem;
	private SackPanelControl _dragSource;
	private double _grabPxX, _grabPxY;   // where inside the item the pointer grabbed (pixels)
	private bool _canCancel = true;      // DragInfo.CanBeCanceled: false once swapped into the hand
	private Point _pressPos;             // where the pick-up press happened (overlay coords)
	private bool _pressMoved;            // true once the pointer travelled far enough to count as a drag

	// --- scaling (port of VaultForm.ScaleForm / ResizeEndCallback / ButtonScaleTo1) ---
	private LayoutTransformControl _scaleHost;   // the single seam that applies UIScale.Scale
	private Canvas _chromeLayer;                 // unscaled window-button layer
	private SkinButton _closeButton, _maximizeButton, _minimizeButton;
	private SkinButton _scaleTo1Button;          // VaultForm.ButtonScaleTo1, shown only while Scale != 1
	private bool _applyingScale;                 // guards the resize -> scale -> resize feedback loop

	// Maximize is emulated (see UIScale.MaximizedBounds): we never hand the window to the window
	// manager's own maximized state, because that state ignores the locked aspect ratio. Instead the
	// window is resized/moved to the design-ratio rectangle and remembers where to go back to.
	private bool _pseudoMaximized;
	private bool _bouncingMaximize;              // guards the WindowState bounce against re-entry
	private PixelRect? _restoreBounds;

	public MainWindow(SaveGameService svc)
	{
		_svc = svc;

		// Original runtime title (MainForm.cs:270-272): executing assembly name + version — shows
		// "TQVaultAE 5.0.0.0" (assembly name "TQVaultAE", version from Directory.Build.props, which
		// this project inherits too). The Designer's "Titan Quest Item Vault" is overwritten at start.
		var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
		Title = $"TQVaultAE {version}";
		// Sizing is the port of MainForm.Lifecycle.cs:248-256 -> VaultForm.InitialScaling: the design
		// size (MainForm.Designer.cs ClientSize 1350x910) times the persisted UserSettings.Scale,
		// shrunk first if the screen cannot fit the design size. Never a hardcoded 1350x910.
		var client = UIScale.InitialScaling(WorkingAreaSize(), _svc?.Settings);
		Width = client.Width;
		Height = client.Height;

		// FormMinimumSize / FormMaximumSize (MainForm.Lifecycle.cs:262-266): 0.4x .. 2x the design
		// size, i.e. exactly the band the UIService.Scale setter clamps to. Letting the window
		// manager enforce it means a drag can never produce an out-of-range scale.
		MinWidth = UIScale.NORMAL_FORMWIDTH * UIScale.MINSCALE;
		MinHeight = UIScale.NORMAL_FORMHEIGHT * UIScale.MINSCALE;

		// Upper bound is the original's 2x design, but never bigger than the screen: past that the
		// window manager clamps the window itself, and a non-proportional clamp would break the
		// locked aspect ratio (same reasoning as UIScale.FitToWorkingArea).
		var area = WorkingAreaSize();
		MaxWidth = Math.Min(UIScale.NORMAL_FORMWIDTH * UIScale.MAXSCALE, area.Width);
		MaxHeight = Math.Min(UIScale.NORMAL_FORMHEIGHT * UIScale.MAXSCALE, area.Height);

		// The original is resizable (VaultForm.ResizeCustomAllowed = true, ScaleOnResize = true) and
		// rescales its whole UI on resize; ours does the same via OnResized below.
		CanResize = true;

		// Port of the last line of MainForm.Lifecycle.cs:298 — the original centers itself in the
		// working area. Without this a window as tall as the screen can be placed a few pixels down
		// by the window manager and have its bottom edge clipped.
		WindowStartupLocation = WindowStartupLocation.CenterScreen;
		WindowDecorations = global::Avalonia.Controls.WindowDecorations.None;   // original is borderless; we draw our own frame + buttons

		// The original's stone background + game font, applied window-wide.
		var stone = UiAssets.Img("MainForm_NewBackground.jpg");
		Background = stone is not null
			? new ImageBrush(stone) { Stretch = Stretch.Fill }
			: new SolidColorBrush(Color.FromRgb(30, 27, 22));
		FontFamily = UiAssets.AlbertusMTLight;

		var icons = svc?.Icons ?? new ItemIconRenderer();
		_left = new PlayerPanelControl(icons, mainCols: 12, mainRows: 5, bagCols: 8, bagRows: 5, numBags: 4);
		_right = new BagPanelControl(icons, cols: 18, rows: 20, numAutosort: 1, rotatedAutosort: true);
		_second = new BagPanelControl(icons, cols: 18, rows: 20, numAutosort: 1, rotatedAutosort: true) { IsVisible = false };

		// Exact original combos: vaultListComboBox 481x28 (classic flat DropDownList, font 13pt≈17px),
		// comboBoxCharacter 504x32 = custom ComboBoxCharacter port (game-texture icon 25x32 + white
		// name box + HUDMENUSKILLBUTTON tools button + 60px-row white dropdown).
		// Measured on the running original: the combo settles at 481x29 (GDI auto-height for the
		// 13pt font), not the Designer's 28.
		// MinHeight = 0: the Fluent theme's default MinHeight (32) would silently clamp these
		// heights and grow the layout rows below. Border = the classic WinForms combo gray #8D8D8D
		// (measured on the running original), not the dark Fluent brush.
		var comboBorder = new SolidColorBrush(Color.FromRgb(141, 141, 141));
		_vaultCombo = new ComboBox { Width = 481, Height = 29, MinHeight = 0, Background = Brushes.White, Foreground = Brushes.Black, BorderBrush = comboBorder, BorderThickness = new Thickness(1), FontFamily = UiAssets.AlbertusMTLight, FontSize = 17, CornerRadius = new CornerRadius(0), VerticalContentAlignment = VerticalAlignment.Center };
		_charCombo = new CharacterCombo(
			svc is not null ? svc.LoadUiTexture : null,
			svc is not null ? svc.EnsureCharacterInfo : null,
			svc?.Translations);
		_charCombo.ToolsRequested += () => _ = OpenCharacterTags();
		// Tag chips in the dropdown rows — the one place a tag's colour is actually seen, which is
		// why the colour editor was worth having rather than storing a value nothing displays.
		if (svc is not null)
			_charCombo.TagsOf = name =>
			{
				var assigned = new HashSet<string>(svc.TagsOf(name), StringComparer.OrdinalIgnoreCase);
				return svc.AllTags().Where(t => assigned.Contains(t.Name)).ToList();
			};
		_popupLayer = new Canvas();
		_stash = new StashPanelControl(icons);

		_overlay = new Canvas { IsHitTestVisible = false };
		_tip = new Border { IsVisible = false };
		_bagTip = new Border { IsVisible = false };
		_ghost = new Image { IsVisible = false, Opacity = 0.75, Stretch = Stretch.Fill };
		_overlay.Children.Add(_tip);
		_overlay.Children.Add(_bagTip);
		_overlay.Children.Add(_ghost);

		// NotificationText: Albertus Light 11pt Bold (=14.67px), White, inside the gold itemTextPanel
		// (MainForm.cs:187 + Designer itemTextPanel block).
		_status = new TextBlock { Foreground = Brushes.White, FontFamily = UiAssets.AlbertusMTLight, FontSize = 11 * 4.0 / 3, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
		// scalingTextBoxHighlight: Albertus Light 10pt (=13.33px); runtime height is 23 (GDI
		// auto-height), width set later from the runtime column math (469).
		// Border drawn by the wrapper below (WinForms textbox edge: light top/left #ECECEC,
		// gray bottom/right #838383 — measured on the running original); the box itself is borderless.
		_highlightBox = new TextBox { Width = 467, Height = 21, MinHeight = 0, Background = Brushes.White, Foreground = Brushes.Black, BorderThickness = new Thickness(0), FontFamily = UiAssets.AlbertusMTLight, FontSize = 10 * 4.0 / 3, CornerRadius = new CornerRadius(0), VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 0, 4, 0) };
		// TypeAssistant (MainForm.Designer.cs:125): the search waits for typing to stop instead of
		// running on every keystroke. It matters here because the highlight walks every loaded
		// container, which with pre-loading on is every vault and character.
		_typeAssistant.Idled += (_, _) =>
		{
			// Typing here is a plain text search: it replaces whatever the Search dialog set, rather
			// than silently keeping facets the user can no longer see.
			ApplyHighlight(_highlightBox.Text);
		};
		_highlightBox.TextChanged += (_, _) => _typeAssistant.TextChanged();

		_vaultCombo.SelectionChanged += (_, _) =>
		{
			if (_vaultComboReverting || _vaultCombo.SelectedItem is not string name) return;

			if (name == MaintainVaultEntry)
			{
				// The entry is a menu command, not a vault: put the previous selection back straight
				// away (the original does the same) and open the dialog on top of it.
				_vaultComboReverting = true;
				_vaultCombo.SelectedItem = _rightVaultName;
				_vaultComboReverting = false;
				OpenVaultMaintenance();
				return;
			}

			_rightVaultName = name;
			_right.Load(_svc.LoadVault(name));

			// MainForm.Vault.cs:367: with the second vault up, changing the main one re-derives the
			// second list — the vault now on the main board has to leave it, or the same vault ends
			// up on both boards and an item can be dragged onto itself.
			if (_secondVaultShown) RefreshSecondaryVaultList();
		};
		_charCombo.SelectionChanged += name =>
		{
			var containers = _svc.LoadCharacter(name);
			_left.Load(containers);
			if (_svc.LastLoadError is { } loadError)
			{
				// The last character is opened from the constructor, and a dialog cannot be shown over a window that is not visible yet.
				if (IsVisible)
					_ = MessageDialog.ShowOk(this, TQRes.MainFormPlayerReadError, loadError);
				else
					_startupError = loadError;
			}

			Container stashContainer = null;
			foreach (var c in containers)
				if (c.Kind == ContainerKind.Stash) { stashContainer = c; break; }
			_stash.Load(_svc.GetEquipmentSack(name), _svc.GetPlayerInfo(name), _svc.Translations,
				stashContainer, _svc.GetTransferStash(), _svc.GetRelicVaultStash());
		};

		foreach (var sack in AllSacks())
			WireSack(sack);

		// Equipment paperdoll: hover shade + item tooltip (read-only panel).
		_stash.Equipment.PointerMoved += (_, e) =>
		{
			if (_dragging || _svc is null) return;
			var item = _stash.Equipment.ItemAt(e.GetPosition(_stash.Equipment));
			if (ReferenceEquals(item, _stash.Equipment.HoverItem)) return;
			_stash.Equipment.SetHover(item);
			if (item is null) { _tip.IsVisible = false; return; }
			_hoverItem = null;
			foreach (var s in AllSacks()) s.SetHover(null);
			ShowEquipmentTooltip(item);
		};
		_stash.Equipment.PointerExited += (_, _) =>
		{
			if (_stash.Equipment.SetHover(null) && !_dragging) _tip.IsVisible = false;
		};


		// Autosort buttons (original AutoSortButtonClick → SackPanel.Autosort()).
		_right.AutosortRequested += DoAutosort;
		_left.AutosortRequested += DoAutosort;

		// Remembered bag tab, stored on the vault itself as the original stores it: the main board
		// uses currentlySelectedSackNumber, the second vault currentlyFocusedSackNumber, and writing
		// one marks sack 0 modified so the choice survives the session (VaultPanel.cs:346-358, :453-459).
		_right.InitialTab = () => RememberedTab(_rightVaultName, secondary: false);
		_right.TabSelected = idx => RememberTab(_rightVaultName, idx, secondary: false);
		_second.InitialTab = () => RememberedTab(_secondVaultName, secondary: true);
		_second.TabSelected = idx => RememberTab(_secondVaultName, idx, secondary: true);

		// Bag-contents tooltips under the hovered bag/stash tab (original BagButtonTooltip).
		_right.BagTipRequested += ShowBagTooltip;
		_right.BagMenuRequested += ShowBagMenu;
		_right.DecodeIcon = id => _svc?.LoadUiTexture(id?.Raw);
		// PlayerCollection.DisabledTooltipBagId — kept on the vault, so it follows the vault.
		_right.BagTooltipDisabled = idx =>
			_rightVaultName is not null
			&& _svc?.GetLoadedVault(_rightVaultName)?.DisabledTooltipBagId.Contains(idx) == true;
		_right.BagTipHidden += HideBagTooltip;
		_left.BagTipRequested += ShowBagTooltip;
		_left.BagTipHidden += HideBagTooltip;
		_stash.BagTipRequested += ShowBagTooltip;
		_stash.BagTipHidden += HideBagTooltip;

		// THE scaling seam. VaultForm.ScaleForm boils down to `this.Scale(new SizeF(s, s))` - one
		// uniform scale of the whole control tree. LayoutTransformControl is that call's Avalonia
		// equivalent, so everything below stays authored in the original's 1350x910 design
		// coordinates and lands on screen at "Designer value x Scale", which is what the original
		// computes. This is the ONLY place Scale is applied to the layout.
		_scaleHost = new LayoutTransformControl
		{
			LayoutTransform = new ScaleTransform(UIScale.Scale, UIScale.Scale),
			Child = BuildLayout(),
			// Centered so that when the window manager forces a non-design aspect ratio the
			// leftover space is split evenly instead of pooling on one side.
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
		};

		Content = _scaleHost;

		// Re-apply whenever anything moves the scale (resize drag, normalize button, settings).
		UIScale.Changed += OnScaleChanged;
		WireWindowChrome();

		// Startup application of UserSettings the panels consume (original reads USettings directly):
		// the Item BG alpha and the stats Edit button (AllowCharacterEdit).
		if (_svc is not null)
		{
			SackPanelControl.UserAlpha = _svc.Settings.ItemBGColorOpacity;
			SackPanelControl.RequirementRestriction = _svc.Settings.EnableItemRequirementRestriction;
			SackPanelControl.MeetsRequirements = _svc.PlayerMeetsRequirements;
			DragLogic.DisableAutoStacking = _svc.Settings.DisableAutoStacking;
			DragLogic.StashTypeCheck = _svc.ItemAllowedInStash;
			ItemTooltipBuilder.DetailedView = _svc.Settings.EnableDetailedTooltipView;
			_stash.SetCharacterEditAllowed(_svc.Settings.AllowCharacterEdit);
			// The four per-tab tooltip switches (BagButtonBase.cs:246-249), in tab order:
			// Equipment, Transfer Area, Storage Area (= player stash), Relic Vault.
			_stash.TabTooltipDisabled = idx => idx switch
			{
				0 => _svc.Settings.DisableTooltipEquipment,
				1 => _svc.Settings.DisableTooltipTransfer,
				2 => _svc.Settings.DisableTooltipStash,
				3 => _svc.Settings.DisableTooltipRelic,
				_ => false,
			};
		}
		_stash.EditRequested += () => OpenCharacterEditor();

		if (_svc is not null)
		{
			RefreshData();
			_ = PreloadAllFilesIfAsked();
		}
	}

	// Debounce for the highlight box — the original's TypeAssistant, at its own 1000ms default.
	private readonly TypeAssistant _typeAssistant = new();

	/// <summary>The splash, while one is up — it reports the pre-load and then fades out.</summary>
	public SplashScreenWindow Splash { get; set; }

	/// <summary>
	/// "Pre-Load All Vault And Character Files" (MainForm.Loading.cs:258). Runs AFTER the first paint
	/// rather than blocking it: the original hides the wait behind its splash screen, which we do not
	/// have, so blocking here would just look like a slow start. The boards are already usable while
	/// it runs — all it changes is how much the search can reach.
	/// </summary>
	private async System.Threading.Tasks.Task PreloadAllFilesIfAsked()
	{
		if (_svc is null || !_svc.Settings.LoadAllFiles)
		{
			DismissSplash();
			return;
		}

		// The original's crash guard, asked before anything is read (Resources.MainFormDisableLoadAllFiles).
		bool disable = false;
		if (!_svc.Settings.LoadAllFilesCompleted)
			disable = await MessageDialog.ShowYesNo(this,
				"Disable loading all files?",
				"There was an error attempting to load all files in the last run.\nWould you like to disable loading all files?");

		var loaded = await System.Threading.Tasks.Task.Run(() => _svc.PreloadAllFiles(() => disable));

		_status.Text = loaded switch
		{
			-1 => "Pre-loading all files has been turned off after the last run failed.",
			0 => _status.Text,
			_ => $"Pre-loaded {loaded} file{(loaded == 1 ? "" : "s")} — searching now covers every vault and character.",
		};

		DismissSplash();
	}

	private void DismissSplash()
	{
		if (Splash is null) return;
		var splash = Splash;
		Splash = null;
		splash.FadeOutAndClose();
	}

	private Control BuildLayout()
	{
		// Everything is placed at the ORIGINAL design coordinates (MainForm.Designer.cs, 1350x910
		// canvas), so proportions match the WinForms original 1:1. Values are taken from the code,
		// not eyeballed.
		var canvas = new Canvas { Width = UIScale.NORMAL_FORMWIDTH, Height = UIScale.NORMAL_FORMHEIGHT };
		var chest = UiAssets.Img("Majestic Chest_small.png");

		// ---- Toolbar: flowLayoutPanelMenuButtons @(15,18); buttons 137x30, step 143. ----
		// Button set = port of AdjustMenuButtonVisibility over UserSettings: the Forge button needs
		// AllowItemEdit and the Save button needs EnableHotReload (both false by default, so the
		// default toolbar is Configure / Show Vault / Search / Exit). Rebuilt after the settings
		// dialog closes. Without a Save button, saving happens on close (DoCloseStuff), see OnClosing.
		_toolbarCanvas = new Canvas();
		canvas.Children.Add(_toolbarCanvas);
		RebuildToolbar();

		// ---- About button @(1130,21) 48x38 (small chest icon, matching the reference top-right) ----
		var aboutImg = chest;
		var about = new SkinButton(aboutImg, aboutImg, aboutImg) { Width = 48, Height = 38, WinFormsContentInset = true };
		about.Click += (_, _) => _ = new AboutDialog().ShowDialog(this);
		Canvas.SetLeft(about, 1130);
		Canvas.SetTop(about, 21);
		canvas.Children.Add(about);

		// ---- Logo titleLabel @(1180,18), AutoSize label, "TQVault" 24pt Light gold (#D8C370) ----
		var logo = new TextBlock
		{
			Text = "TQVault",
			Foreground = Gold,
			FontFamily = UiAssets.AlbertusMTLight,
			FontSize = 32,           // 24pt = 32px
		};
		Canvas.SetLeft(logo, 1180);
		Canvas.SetTop(logo, 18);
		canvas.Children.Add(logo);

		// ---- Window buttons: close @(1320,0) 26x26, maximize @(1300,0) 15x15, minimize @(1280,0) 15x15
		//      (VaultForm.cs: close.X = Right-(26+sideBorder4); others -5-width to the left).
		//      They go on a layer ABOVE the frame: WinForms child controls always render on top of
		//      the form's own OnPaint border, so the buttons sit ON the golden title strip. ----
		// The window chrome (decorative border + the close/maximize/normalize/minimize buttons) is
		// built OUTSIDE the scaled tree - see BuildChrome for why.

		// ---- tableLayoutPanelMain @(15,60): 4 cols [auto, 5px, auto, 38px], 6 rows (auto x5 + 20px). ----
		var table = new Grid();
		table.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));           // 0: vault
		table.ColumnDefinitions.Add(new ColumnDefinition(5, GridUnitType.Pixel));     // 1: gap
		table.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));           // 2: right panels
		table.ColumnDefinitions.Add(new ColumnDefinition(38, GridUnitType.Pixel));    // 3
		for (int r = 0; r < 5; r++) table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
		table.RowDefinitions.Add(new RowDefinition(20, GridUnitType.Pixel));

		// NOTE: at design time the original decorates every selector panel with Fixed3D borders and
		// the table with cell lines, but at RUNTIME MainForm.cs:287-297 sets all of them to None
		// (DebugLayoutBorderVisible=false) — so there are NO boxes around the selectors.

		// (0,0) vault selector (flowLayoutPanelVaultSelector, cell margin 3): chest picture box
		// @(0,0) 48x38 (margin 0), vaultListComboBox @(51,3) 481x28 (margin 3). Panel = 535x38.
		var vaultSelector = new Canvas { Width = 535, Height = 38, Margin = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		if (chest is not null)
		{
			var pic = new Image { Source = chest, Width = 48, Height = 38 };
			Canvas.SetLeft(pic, 0); Canvas.SetTop(pic, 0);
			vaultSelector.Children.Add(pic);
		}
		Canvas.SetLeft(_vaultCombo, 51); Canvas.SetTop(_vaultCombo, 3);
		vaultSelector.Children.Add(_vaultCombo);

		// Vault export/maintenance button right of the combo (SetupVaultExportButton, MainForm.cs:303
		// + MainForm.Export.cs): HUDMENUSKILLBUTTON game-texture skin at its natural size, flow-placed
		// after the combo with Margin (3,0,0,0) → x = 51+481+3+3 = 538, y = 0. Its context menu
		// Its context menu (maintain / export to file, clipboard, PasteBin / import) is wired below.
		var exUp = _svc?.LoadUiTexture(@"INGAMEUI\HUDMENUSKILLBUTTONUP01.TEX");
		if (exUp is not null)
		{
			var exportBtn = new SkinButton(
				exUp,
				_svc.LoadUiTexture(@"INGAMEUI\HUDMENUSKILLBUTTONOVER01.TEX"),
				_svc.LoadUiTexture(@"INGAMEUI\HUDMENUSKILLBUTTONDOWN01.TEX"))
			{ Width = exUp.Size.Width, Height = exUp.Size.Height, WinFormsContentInset = true };
			// The original hangs a ContextMenuStrip off this button (MainForm.Export.SetupVaultExportButton):
			// maintain vaults, then export tab to file / clipboard / PasteBin, then import from file —
			// with the PasteBin entry disabled while no API key is configured.
			exportBtn.Flyout = BuildVaultExportMenu();
			Canvas.SetLeft(exportBtn, 538); Canvas.SetTop(exportBtn, 0);
			vaultSelector.Width = 538 + exUp.Size.Width;
			vaultSelector.Children.Add(exportBtn);
		}

		Grid.SetColumn(vaultSelector, 0); Grid.SetRow(vaultSelector, 0);
		table.Children.Add(vaultSelector);

		// (2,0) right combo block (flowLayoutPanelRightComboBox, cell margin 3):
		// comboBoxCharacter @(0,0) 504x32 (margin 0), then the secondary vault selector row
		// @(3, 32+3) — chest @(0,0) 48x38 + secondaryVaultListComboBox @(51,3) 481x28.
		// secondaryVaultListComboBox: 481x28, Albertus Light 11pt = 14.67px (MainForm.cs:199).
		_secondaryVaultCombo = new ComboBox { Width = 481, Height = 29, MinHeight = 0, Background = Brushes.White, Foreground = Brushes.Black, BorderBrush = new SolidColorBrush(Color.FromRgb(141, 141, 141)), BorderThickness = new Thickness(1), FontFamily = UiAssets.AlbertusMTLight, FontSize = 11 * 4.0 / 3, CornerRadius = new CornerRadius(0), VerticalContentAlignment = VerticalAlignment.Center };   // measured on the running original: 481x30, taken down to the main selector's 29 so the two line up (see the placement note below)
		// Runtime default (MainForm.Panel.cs:22): the secondary vault selector is HIDDEN until the
		// right panel is switched to the second vault, which is what "Show Vault" does.
		var secondarySelector = new Canvas { Width = 535, Height = 38, IsVisible = false };
		if (chest is not null)
		{
			var pic2 = new Image { Source = chest, Width = 48, Height = 38 };
			Canvas.SetLeft(pic2, 0); Canvas.SetTop(pic2, 0);
			secondarySelector.Children.Add(pic2);
		}
		Canvas.SetLeft(_secondaryVaultCombo, 51); Canvas.SetTop(_secondaryVaultCombo, 3);
		secondarySelector.Children.Add(_secondaryVaultCombo);
		_secondaryVaultCombo.SelectionChanged += (_, _) =>
		{
			if (_secondVaultShown && _secondaryVaultCombo.SelectedItem is string picked
				&& !string.Equals(picked, _secondVaultName, StringComparison.OrdinalIgnoreCase))
				LoadSecondVault(picked);
		};

		// WinForms flow layout EXCLUDES hidden children: with the secondary selector hidden the
		// block is just the 32px character combo, so table row 0 is max(44, 38) = 44 and the whole
		// right column sits where the original puts it. (Showing the second vault would grow this
		// back to 73 — the secondary vault is built but not shown by default, as in the original.)
		var rightCombo = _rightComboBlock = new Canvas { Width = 642, Height = 32, Margin = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		// Wrapped so the whole character row can be hidden while the second vault is up, the way the
		// original hides comboBoxCharacter there (MainForm.Panel.cs:80-108).
		_characterSelector = new Canvas { Width = 535, Height = 32 };
		Canvas.SetLeft(_charCombo, 0); Canvas.SetTop(_charCombo, 0);
		_characterSelector.Children.Add(_charCombo);
		Canvas.SetLeft(_characterSelector, 0); Canvas.SetTop(_characterSelector, 0);
		rightCombo.Children.Add(_characterSelector);
		_secondarySelector = secondarySelector;
		// The Designer puts this block at (3,39) — BELOW the character combo — but a WinForms
		// FlowLayoutPanel lays out only the VISIBLE children, and UpdateTopPanel (MainForm.Panel.cs:73)
		// hides comboBoxCharacter the moment the second vault comes up. So on screen it takes the
		// character combo's place at the top of the block. Kept at y=35 it hung below the block and
		// overlapped the second vault's bag tabs.
		//
		// Its own margin would put it 3px lower than the vault selector on the left (which sits
		// straight in its panel, with no nested block around it) — that 3px is in the original too.
		// Deliberate difference: the two selectors are the same control doing the same job side by
		// side, so they are aligned here (3px, vertical only).
		Canvas.SetLeft(secondarySelector, 3); Canvas.SetTop(secondarySelector, 0);
		rightCombo.Children.Add(secondarySelector);
		Grid.SetColumn(rightCombo, 2); Grid.SetRow(rightCombo, 0);
		table.Children.Add(rightCombo);

		// (0,1) vault panel (VaultPanel 18x20; Anchor Left|Top, Margin 0 — MainForm.Vault.cs:33-35).
		_right.HorizontalAlignment = HorizontalAlignment.Left;
		_right.VerticalAlignment = VerticalAlignment.Top;
		Grid.SetColumn(_right, 0); Grid.SetRow(_right, 1);
		table.Children.Add(_right);

		// (0,2) customMapText: Gold 380x23 centered text; only visible for custom maps
		// (MainForm.Panel.cs:27) — hidden in a "main" campaign session like ours. WinForms keeps the
		// ROW of a hidden control (measured on the running original: the highlight row sits at y=828 = 26px below the
		// vault panel), so it stays in layout with Opacity 0 rather than IsVisible=false, which
		// would collapse the row and pull the highlight + status rows 26px up.
		var customMap = new TextBox
		{
			Width = 380,
			Height = 23,
			MinHeight = 0,
			Background = Brushes.Gold,
			Foreground = Brushes.Black,
			FontFamily = UiAssets.AlbertusMT,
			FontSize = 11.25 * 4 / 3,
			HorizontalContentAlignment = HorizontalAlignment.Center,
			CornerRadius = new CornerRadius(0),
			IsReadOnly = true,
			Opacity = 0,
			IsHitTestVisible = false,
			Focusable = false,
			HorizontalAlignment = HorizontalAlignment.Right,
			VerticalAlignment = VerticalAlignment.Top,
			Margin = new Thickness(3, 3, 3, 0),
		};
		// ...unless we ARE on a custom map, in which case the original shows the banner naming it
		// (MainForm.Panel.cs:27-37). Then it becomes a real, visible label.
		var customMapLabel = _svc?.CustomMapLabel;
		if (!string.IsNullOrEmpty(customMapLabel))
		{
			customMap.Text = customMapLabel;
			customMap.Opacity = 1;
		}
		Grid.SetColumn(customMap, 0); Grid.SetRow(customMap, 2);
		table.Children.Add(customMap);

		// (2,1) rowspan 4: flowLayoutPanelRightPanels (TopDown) = player panel over the stash panel.
		// Original anchors both panels Left|Top with Margin 0 (MainForm.Player/Stash.cs); Avalonia
		// would CENTER fixed-width children in a StackPanel, so pin them left explicitly.
		var charColumn = new StackPanel { Orientation = Orientation.Vertical, Spacing = 0, VerticalAlignment = VerticalAlignment.Top };
		_left.HorizontalAlignment = HorizontalAlignment.Left;
		_stash.HorizontalAlignment = HorizontalAlignment.Left;
		charColumn.Children.Add(_left);
		charColumn.Children.Add(_stash);
		_second.HorizontalAlignment = HorizontalAlignment.Left;
		charColumn.Children.Add(_second);
		Grid.SetColumn(charColumn, 2); Grid.SetRow(charColumn, 1); Grid.SetRowSpan(charColumn, 4);
		table.Children.Add(charColumn);

		// (0,3) highlight bar (tableLayoutPanelHighlight, cell margin 0): the label is a LINKLABEL —
		// gold UNDERLINED link text (LinkColor Gold), Albertus Light 10pt (=13.33px), margin (3,0,3,0).
		// At runtime the textbox is Dock=Fill in the 100%-column (MainForm.Lifecycle.cs:122). Measured
		// on the running original: column 0 is 621 wide (the itemTextPanel settles at 615+6, it
		// is the widest child, not the 615 vault panel), textbox = 621 - 149(label cell) - 3 = 469.
		var highlightBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		var highlightLink = new TextBlock
		{
			Text = "Highlight items having :",
			Foreground = Brushes.Gold,
			TextDecorations = TextDecorations.Underline,
			FontFamily = UiAssets.AlbertusMTLight,
			FontSize = 10 * 4.0 / 3,
			Margin = new Thickness(3, 0, 3, 0),
			VerticalAlignment = VerticalAlignment.Top,
			Cursor = new Cursor(StandardCursorType.Hand),
		};
		// scalingLabelHighlight_LinkClicked opens the highlight-filters dialog. Ours is the same
		// SearchDialog the toolbar button opens — it is a front end over HighlightFilterValues, which
		// IS the filter model behind this link, so there is nothing separate to build.
		highlightLink.PointerPressed += (_, _) => _ = OpenSearchDialog();
		highlightBar.Children.Add(highlightLink);
		// 469x23 total = 1px WinForms edge (light top/left, gray bottom/right) around the 467x21 box.
		var highlightBoxEdge = new Border
		{
			BorderBrush = new SolidColorBrush(Color.FromRgb(236, 236, 236)),
			BorderThickness = new Thickness(1, 1, 0, 0),
			Margin = new Thickness(0, 0, 3, 0),
			VerticalAlignment = VerticalAlignment.Top,
			Child = new Border
			{
				BorderBrush = new SolidColorBrush(Color.FromRgb(131, 131, 131)),
				BorderThickness = new Thickness(0, 0, 1, 1),
				Child = _highlightBox,
			},
		};
		highlightBar.Children.Add(highlightBoxEdge);
		Grid.SetColumn(highlightBar, 0); Grid.SetRow(highlightBar, 3);
		table.Children.Add(highlightBar);

		// (0,4) itemTextPanel: gold #DFBC61 panel, padding 2, margin (3,3,3,20), holding the dark
		// #2E291F NotificationText strip (the status line). RUNTIME width is 615 (Designer says 592,
		// but the running original settles at 615x22) and 615+6 margins = 621 is what
		// makes column 0 wider than the 615 vault panel, pushing the right column to x=641.
		var statusInner = new Border
		{
			Background = new SolidColorBrush(Color.FromRgb(46, 41, 31)),
			Child = _status,
			Padding = new Thickness(4, 0, 4, 0),
		};
		var itemTextPanel = new Border
		{
			Background = new SolidColorBrush(Color.FromRgb(223, 188, 97)),
			Padding = new Thickness(2),
			Width = 615,
			Height = 22,
			Margin = new Thickness(3, 3, 3, 20),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Child = statusInner,
		};
		Grid.SetColumn(itemTextPanel, 0); Grid.SetRow(itemTextPanel, 4);
		table.Children.Add(itemTextPanel);

		Canvas.SetLeft(table, 15);
		Canvas.SetTop(table, 60);
		canvas.Children.Add(table);

		// Window dragging/resizing lives in WireWindowChrome (port of OnNonClientHitTest), which
		// works in window pixels because the border it hit-tests is not scaled either.

		_overlay.Width = UIScale.NORMAL_FORMWIDTH;
		_overlay.Height = UIScale.NORMAL_FORMHEIGHT;
		_popupLayer.Width = UIScale.NORMAL_FORMWIDTH;
		_popupLayer.Height = UIScale.NORMAL_FORMHEIGHT;
		_charCombo.AttachPopupHost(_popupLayer);

		// Original Form_GlobalMouseButtonLeft: a left click outside the open dropdown closes it.
		// Also: right-click anywhere cancels a held item (DragInfo.Cancel).
		AddHandler(PointerPressedEvent, (_, e) =>
		{
			if (_charCombo.IsDropDownOpen && !_charCombo.DropDownContains(e.GetPosition(_popupLayer))
				&& !ReferenceEquals(e.Source, _charCombo) && (e.Source as Visual)?.FindAncestorOfType<CharacterCombo>() is null)
				_charCombo.CloseDropDown();

			if (_dragging && _canCancel && e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
			{
				CancelDrag();
				e.Handled = true;
			}
		}, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);

		// Port of MainFormMouseWheel (MainForm.Lifecycle.cs:132-148): the wheel steps through the vault
		// list, one entry per notch regardless of the delta, never landing on index 0 (that entry is
		// the "Maintain Vault Files..." command, not a vault).
		//
		// Bubbling, not tunnelling, on purpose: anything that legitimately consumes the wheel first —
		// an open drop-down, a scrolling menu, a scrollable dialog — marks it handled and we leave it
		// alone. The original gets the same separation by only hooking the form itself.
		AddHandler(PointerWheelChangedEvent, (_, e) =>
		{
			if (e.Handled || _vaultCombo is null || _vaultCombo.ItemCount <= 1) return;

			int step = e.Delta.Y > 0 ? 1 : e.Delta.Y < 0 ? -1 : 0;
			if (step == 0) return;

			int index = _vaultCombo.SelectedIndex - step;
			if (index < 1) index = 1;
			if (index >= _vaultCombo.ItemCount) index = _vaultCombo.ItemCount - 1;
			_vaultCombo.SelectedIndex = index;
			e.Handled = true;
		}, global::Avalonia.Interactivity.RoutingStrategies.Bubble);

		// Equipment presses are routed from here rather than from the panel's own PointerPressed.
		// EquipmentPanel is a background-less custom Control, so Avalonia will not reliably hit-test
		// it, and the press that PUTS AN ITEM DOWN was being lost. Testing the point against the
		// panel's bounds ourselves sidesteps hit-testing entirely.
		AddHandler(PointerPressedEvent, (_, e) =>
		{
			var panel = _stash?.Equipment;
			if (panel is null) return;

			// ONLY while the paperdoll is actually on screen. Testing bounds sidesteps hit-testing,
			// which also sidesteps visibility: with the second vault up, the character column is
			// hidden but its rectangle is still there, so presses over the second vault were being
			// routed into the paperdoll and refused with "player is read-only".
			if (!panel.IsEffectivelyVisible) return;

			var p = e.GetPosition(panel);
			if (p.X < 0 || p.Y < 0 || p.X >= panel.Bounds.Width || p.Y >= panel.Bounds.Height) return;

			OnEquipmentPressed(e, p);
		}, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);

		// While an item is "in hand" (click-click mode, no pointer capture) the ghost must follow
		// the pointer everywhere, not only over the grids.
		AddHandler(PointerMovedEvent, (_, e) =>
		{
			if (!_dragging) return;
			var p = e.GetPosition(_overlay);
			if (!_pressMoved && (Math.Abs(p.X - _pressPos.X) > 6 || Math.Abs(p.Y - _pressPos.Y) > 6))
				_pressMoved = true;
			MoveGhost(p);
			UpdateDropPreview(e);
		}, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);

		return new Panel { Children = { canvas, BuildChrome(), _popupLayer, _overlay } };
	}

	/// <summary>
	/// Builds the window chrome — the decorative border and the window-control buttons — INSIDE the
	/// scaled tree, in design coordinates.
	///
	/// The buttons plainly scale: the VaultForm ctor runs each through
	/// `ScaleControl(this.UIService, ...)`, multiplying Location and Size by UIService.Scale.
	///
	/// The border is subtler. Upstream's PaintCallback draws `this.topBorder` at its raw bitmap
	/// height, and the only assignments are `= Resources.BorderTop` (VaultForm.cs:179 and :545),
	/// which would make the frame 17px thick at every scale. But two things in that same code say
	/// the border was MEANT to scale: PaintCallback derives its side offset as the RATIO
	/// `3 * this.topBorder.Height / Resources.BorderTop.Height` (pointless unless this.topBorder can
	/// be a scaled bitmap), and ScaleForm's reset branch explicitly "reset[s] the border graphics to
	/// the originals" (pointless unless something replaced them). So upstream looks like it lost the
	/// scaled-bitmap assignment somewhere.
	///
	/// We scale it, which is also the only behaviour that stays usable: with a native 17px title
	/// strip, at scale 0.4 the toolbar (design y=18) renders at y=7 and disappears underneath it.
	/// </summary>
	private Control BuildChrome()
	{
		var frame = new WindowFrame
		{
			Title = Title,
			Width = UIScale.NORMAL_FORMWIDTH,
			Height = UIScale.NORMAL_FORMHEIGHT,
		};
		_chromeLayer = new Canvas { Width = UIScale.NORMAL_FORMWIDTH, Height = UIScale.NORMAL_FORMHEIGHT };

		_closeButton = AddWindowButton(_chromeLayer, "ButtonClose", 0, 0, 26, 26, () => Close());
		_maximizeButton = AddWindowButton(_chromeLayer, "ButtonMaximize", 0, 0, 15, 15, ToggleMaximize);

		// VaultForm.ButtonScaleTo1 ("Scale back to normal size"): resets the UI to the design size.
		// Port of ButtonScaleTo1_Click — restore the window, then ScaleForm(1.0f). Visible only while
		// Scale != 1 (NormalizeBox), so at the default scale the chrome looks exactly as it did.
		_scaleTo1Button = AddWindowButton(_chromeLayer, "ButtonScaleTo1", 0, 0, 15, 15, () =>
		{
			WindowState = WindowState.Normal;
			_pseudoMaximized = false;   // emulated maximize is a plain size/position, so drop it here too
			_restoreBounds = null;
			UIScale.ResetToOne();
		});

		_minimizeButton = AddWindowButton(_chromeLayer, "ButtonMinimize", 0, 0, 15, 15, () => WindowState = WindowState.Minimized);

		PlaceButtons();
		RefreshNormalizeBox();

		return new Panel { Children = { frame, _chromeLayer } };
	}

	/// <summary>
	/// Port of VaultForm.PlaceButtons, evaluated in DESIGN space (the root transform then scales the
	/// whole chain, which is what ScaleControl does to these buttons). A right-to-left chain: close
	/// sits one side-border in from the right edge, then each button is 5px left of the previous one.
	/// Sizes are the Designer's — close 26x26, the rest 15x15 (VaultForm.Designer.cs).
	///
	/// This replaced hardcoded 1320/1300/1280 positions, which had minimize sitting in
	/// ButtonScaleTo1's slot because that button had never been ported.
	/// </summary>
	private void PlaceButtons()
	{
		if (_closeButton is null)
			return;

		const double gap = 5;    // PlaceButtons' literal 5
		const double closeSize = 26, btnSize = 15;

		void Put(SkinButton b, double x, double size)
		{
			b.Width = size;
			b.Height = size;
			Canvas.SetLeft(b, x);
			Canvas.SetTop(b, 0);                                 // ClientRectangle.Top
		}

		double closeX = UIScale.NORMAL_FORMWIDTH - (closeSize + WindowFrame.SideWidth);
		double maximizeX = closeX - gap - btnSize;
		double scaleTo1X = maximizeX - gap - btnSize;
		double minimizeX = scaleTo1X - gap - btnSize;

		Put(_closeButton, closeX, closeSize);
		Put(_maximizeButton, maximizeX, btnSize);
		Put(_scaleTo1Button, scaleTo1X, btnSize);
		Put(_minimizeButton, minimizeX, btnSize);
	}

	/// <summary>Add a skinned window-control button (Close/Maximize/ScaleTo1/Minimize) at an absolute canvas position.</summary>
	private SkinButton AddWindowButton(Canvas canvas, string skin, double x, double y, double w, double h, Action onClick)
	{
		var b = new SkinButton(UiAssets.Img($"{skin}Up.png"), UiAssets.Img($"{skin}Over.png"), UiAssets.Img($"{skin}Down.png")) { Width = w, Height = h, WinFormsContentInset = true };
		b.Click += (_, _) => onClick();
		Canvas.SetLeft(b, x);
		Canvas.SetTop(b, y);
		canvas.Children.Add(b);
		return b;
	}

	private SkinButton ToolbarButton(string text, Action onClick)
	{
		// Original ScalingButton font: 12pt ≈ 16px.
		var b = new SkinButton(
			UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
			text, fontSize: 16, font: UiAssets.AlbertusMTLight)
		{ WinFormsContentInset = true };
		b.Click += (_, _) => onClick();
		return b;
	}

	/// <summary>
	/// Port of AdjustMenuButtonVisibility: the toolbar carries Configure / Show Vault / Search /
	/// [Forge if AllowItemEdit] / [Save if EnableHotReload] / Exit. Called at startup and again
	/// after the settings dialog changes those flags.
	/// </summary>
	private void RebuildToolbar()
	{
		_toolbarCanvas.Children.Clear();
		var settings = _svc?.Settings;

		var items = new List<(string Text, Action OnClick)>
		{
			("Configure",  OpenSettingsDialog),
			(_secondVaultShown ? TQRes.MainFormBtnShowPlayer : TQRes.MainFormBtnPanelSelect, ToggleSecondVault),
			// The original's Search button opens SearchDialogAdvanced; the compact filter dialog
			// stays on the "Highlight items having" link, which is its HighlightFilters equivalent.
			("Search",     () => _ = OpenAdvancedSearch()),
		};
		if (settings?.AllowItemEdit == true)
			items.Add(("Forge", OpenForge));
		if (settings?.EnableHotReload == true)
			items.Add(("Save", SaveChanges));
		items.Add(("Exit", () => Close()));

		for (int i = 0; i < items.Count; i++)
		{
			var b = ToolbarButton(items[i].Text, items[i].OnClick);
			Canvas.SetLeft(b, 18 + i * 143);   // flow @(15,18) + button @(3,3) → 18; step 143
			Canvas.SetTop(b, 21);
			_toolbarCanvas.Children.Add(b);
		}
	}

	/// <summary>
	/// Port of MainForm.ShowVaultButtonClick / SetupSecondaryVaultPanel (MainForm.Panel.cs:60-125):
	/// the right-hand column carries EITHER the character (player panel over the stash panel) or a
	/// SECOND vault, and this button swaps between them, renaming itself as it goes. Two vaults side
	/// by side is the whole point — it is how items move from one vault directly into another.
	///
	/// The original also hides the character combo while the second vault is up (there is no
	/// character on screen to pick) and shows the secondary vault selector in its place.
	/// </summary>
	private void ToggleSecondVault()
	{
		if (_svc is null) return;

		_secondVaultShown = !_secondVaultShown;

		_left.IsVisible = _stash.IsVisible = !_secondVaultShown;
		_second.IsVisible = _secondVaultShown;

		// UpdateTopPanel clears the selection on every board it hides (MainForm.Panel.cs:63-66, 99):
		// a selection left behind on a board that is no longer on screen still answers Ctrl+A, the
		// arrow moves and the multi-item menus — invisibly.
		foreach (var sp in (_secondVaultShown ? _left.Sacks.Concat(_stash.Sacks) : _second.Sacks))
			sp.ClearSelection();
		if (_secondarySelector is not null) _secondarySelector.IsVisible = _secondVaultShown;
		if (_characterSelector is not null) _characterSelector.IsVisible = !_secondVaultShown;
		// The block is as tall as whichever selector is in it — 32 for the character combo, 3+38 for
		// the vault selector row — which is what the original's AutoSize flow panel does.
		if (_rightComboBlock is not null) _rightComboBlock.Height = _secondVaultShown ? 38 : 32;

		if (_secondVaultShown) RefreshSecondaryVaultList();

		RebuildToolbar();
	}

	/// <summary>
	/// GetSecondaryVaultList (MainForm.Vault.cs:130-152): every vault EXCEPT the one already on the
	/// main board — showing the same vault twice would let an item be dragged onto itself. Re-run
	/// whenever either side changes.
	/// </summary>
	private void RefreshSecondaryVaultList()
	{
		var others = _svc.ListVaults().Where(v => !string.Equals(v, _rightVaultName, StringComparison.OrdinalIgnoreCase)).ToList();
		_secondaryVaultCombo.ItemsSource = others;

		if (others.Count == 0)
		{
			_status.Text = "There is only one vault — create another in Maintain Vault Files.";
			return;
		}

		if (_secondVaultName is null || !others.Contains(_secondVaultName))
			_secondVaultName = others[0];
		_secondaryVaultCombo.SelectedItem = _secondVaultName;
		LoadSecondVault(_secondVaultName);
	}

	/// <summary>The bag this vault was last left on, or 0 when it has no stored choice.</summary>
	private int RememberedTab(string vaultName, bool secondary)
	{
		var vault = vaultName is null ? null : _svc?.GetLoadedVault(vaultName);
		if (vault is null) return 0;
		int stored = secondary ? vault.currentlyFocusedSackNumber : vault.currentlySelectedSackNumber;
		return stored > -1 ? stored : 0;
	}

	/// <summary>Store the chosen bag on the vault, marking it modified so the choice is written out.</summary>
	private void RememberTab(string vaultName, int idx, bool secondary)
	{
		var vault = vaultName is null ? null : _svc?.GetLoadedVault(vaultName);
		if (vault is null) return;

		if (secondary)
		{
			if (vault.currentlyFocusedSackNumber == idx) return;
			vault.currentlyFocusedSackNumber = idx;
		}
		else
		{
			if (vault.currentlySelectedSackNumber == idx) return;
			vault.currentlySelectedSackNumber = idx;
		}

		var first = vault.Sacks?.FirstOrDefault();
		if (first is not null) first.IsModified = true;
	}

	private void LoadSecondVault(string name)
	{
		if (name is null) return;
		_secondVaultName = name;
		_second.Load(_svc.LoadVault(name));
		_status.Text = $"Second vault: \u201C{name}\u201D.";
	}

	/// <summary>
	/// Port of MainForm.ConfigureButtonClick: show the settings dialog and apply what changed —
	/// vault path repoint + list reload, live alpha/requirement repaint, stats Edit button, toolbar
	/// visibility, restart prompt for language / game path / custom map / UI changes.
	/// </summary>
	private async void OpenSettingsDialog()
	{
		if (_svc is null)
		{
			_status.Text = "Settings are unavailable without loaded game data.";
			return;
		}

		var settings = _svc.Settings;
		var dialog = new SettingsDialog(_svc, settings);
		var ok = await dialog.ShowDialog<bool>(this);
		if (!ok || !dialog.ConfigurationChanged) return;

		bool restart = false;

		if (dialog.VaultPathChanged)
		{
			// GamePathResolver.TQVaultSaveFolder = path; vaultService.UpdateVaultPath; GetVaultList(true).
			_svc.UpdateVaultPath(dialog.VaultPath);
			RefreshData();
		}

		// A manual save folder takes effect immediately: the resolver reads UserSettings.ForceSavePath
		// on the next lookup, so reloading the character list picks up saves it previously missed.
		if (dialog.SaveFolderChanged)
			RefreshData();

		if (dialog.LanguageChanged || dialog.GamePathChanged || dialog.CustomMapsChanged || dialog.UISettingChanged)
		{
			string title, message;
			if ((dialog.GamePathChanged && dialog.LanguageChanged) || dialog.UISettingChanged)
			{
				title = TQRes.MainFormSettingsChanged;
				message = TQRes.MainFormSettingsChangedMsg;
			}
			else if (dialog.GamePathChanged)
			{
				title = TQRes.MainFormPathsChanged;
				message = TQRes.MainFormPathsChangedMsg;
			}
			else if (dialog.CustomMapsChanged)
			{
				title = TQRes.MainFormMapsChanged;
				message = TQRes.MainFormMapsChangedMsg;
			}
			else
			{
				title = TQRes.MainFormLanguageChanged;
				message = TQRes.MainFormLanguageChangedMsg;
			}

			restart = await MessageDialog.ShowYesNo(this, title, message);
		}

		if (dialog.ItemBGColorOpacityChanged || dialog.EnableItemRequirementRestrictionChanged)
		{
			// this.Refresh(): both are read at render time, so a repaint is enough.
			SackPanelControl.UserAlpha = settings.ItemBGColorOpacity;
			SackPanelControl.RequirementRestriction = settings.EnableItemRequirementRestriction;
			foreach (var s in AllSacks()) s.InvalidateVisual();
			_stash.Equipment.InvalidateVisual();
		}

		// Read inline by the original at drop/build time; mirrored onto the statics here.
		DragLogic.DisableAutoStacking = settings.DisableAutoStacking;
		ItemTooltipBuilder.DetailedView = settings.EnableDetailedTooltipView;

		if (dialog.EnableCharacterEditChanged)
			_stash.SetCharacterEditAllowed(settings.AllowCharacterEdit);

		// SaveConfiguration: persist UserConfig.xml next to the binary.
		try { settings.Save(); }
		catch (Exception ex) { _status.Text = $"Could not save settings: {ex.Message}"; }

		RebuildToolbar();

		if (restart)
		{
			// Application.Restart(): close (OnClosing saves all modified files) and relaunch the
			// same binary with the same arguments.
			_restartRequested = true;
			Close();
		}
	}

	protected override void OnClosed(EventArgs e)
	{
		base.OnClosed(e);
		UIScale.Changed -= OnScaleChanged;
		if (_restartRequested && Environment.ProcessPath is { Length: > 0 } exe)
		{
			var psi = new System.Diagnostics.ProcessStartInfo(exe);
			foreach (var a in Program.LaunchArgs) psi.ArgumentList.Add(a);
			try { System.Diagnostics.Process.Start(psi); } catch { /* restart is best-effort */ }
		}
	}

	/// <summary>
	/// Port of SetupVaultExportButton's ContextMenuStrip. Same items in the same order, same
	/// separators, and PasteBin greyed out until an API key exists — the original checks
	/// <c>HasPasteBinApiKey</c> when it builds the menu, so the entry is visible but dead rather than
	/// hidden, which tells the user the feature exists and what it needs.
	/// </summary>
	private MenuFlyout BuildVaultExportMenu()
	{
		var maintain = new MenuItem { Header = MaintainVaultEntry };
		maintain.Click += (_, _) => OpenVaultMaintenance();

		var toFile = new MenuItem { Header = "Export Vault to File..." };
		toFile.Click += (_, _) => _ = ExportVaultToFile();

		var toClipboard = new MenuItem { Header = "Export Vault to Clipboard" };
		toClipboard.Click += (_, _) => _ = ExportVaultToClipboard();

		var toPasteBin = new MenuItem
		{
			Header = "Export Vault to PasteBin",
			IsEnabled = _svc?.Exchange?.HasPasteBinApiKey == true,
		};
		toPasteBin.Click += (_, _) => _ = ExportVaultToPasteBin();

		// The original's "Export to CSV" group (Resources.ExportVaultCSVToClipboard).
		var csvToClipboard = new MenuItem { Header = TQVaultAE.Presentation.Resources.ExportVaultCSVToClipboard };
		csvToClipboard.Click += (_, _) => _ = ExportVaultCsvToClipboard();

		var fromFile = new MenuItem { Header = "Import from File..." };
		fromFile.Click += (_, _) => _ = ImportVaultFromFile();

		return new MenuFlyout
		{
			ItemsSource = new List<object>
			{
				maintain,
				new Separator(),
				toFile, toClipboard, toPasteBin,
				new Separator(),
				csvToClipboard,
				new Separator(),
				fromFile,
			},
		};
	}

	/// <summary>
	/// Put text on the clipboard. Avalonia 12 replaced <c>SetTextAsync</c> with the DataTransfer API,
	/// so the plain-text case now goes through a one-item transfer.
	/// </summary>
	private async System.Threading.Tasks.Task SetClipboardText(string text)
	{
		if (Clipboard is null || text is null) return;

		var data = new global::Avalonia.Input.DataTransfer();
		data.Add(global::Avalonia.Input.DataTransferItem.CreateText(text));
		await Clipboard.SetDataAsync(data);
	}

	/// <summary>The vault currently on the right-hand board, or null with the original's warning shown.</summary>
	private TQVaultAE.Application.PlayerCollection CurrentVaultOrWarn()
	{
		var vault = _svc?.GetLoadedVault(_rightVaultName);
		if (vault is null) _status.Text = "No vault is loaded.";
		return vault;
	}

	private async System.Threading.Tasks.Task ExportVaultToFile()
	{
		var vault = CurrentVaultOrWarn();
		if (vault is null) return;

		var file = await StorageProvider.SaveFilePickerAsync(new global::Avalonia.Platform.Storage.FilePickerSaveOptions
		{
			Title = "Export Vault to File",
			SuggestedFileName = $"{_rightVaultName}.json",
			DefaultExtension = "json",
			FileTypeChoices = new[] { new global::Avalonia.Platform.Storage.FilePickerFileType("JSON") { Patterns = new[] { "*.json" } } },
		});
		if (file is null) return;

		try
		{
			var json = _svc.Exchange.SerializePlayerCollection(vault);
			await System.IO.File.WriteAllTextAsync(file.Path.LocalPath, json);
			_status.Text = $"Vault exported to {file.Path.LocalPath}";
		}
		catch (Exception ex)
		{
			_status.Text = $"Export failed: {ex.Message}";
		}
	}

	private async System.Threading.Tasks.Task ExportVaultToClipboard()
	{
		var vault = CurrentVaultOrWarn();
		if (vault is null) return;

		try
		{
			var json = _svc.Exchange.SerializePlayerCollection(vault);
			await SetClipboardText(json);
			_status.Text = "Vault exported to the clipboard.";
		}
		catch (Exception ex)
		{
			_status.Text = $"Export failed: {ex.Message}";
		}
	}

	/// <summary>
	/// "Export to CSV" — the original's ExportVaultCSVToClipboard. The rows come from the reused
	/// CsvRow type via SaveGameService; this only moves the result to the clipboard and reports it,
	/// which is all the original's handler does either (Resources.CSVExportedToClipboardNotification).
	/// </summary>
	private async System.Threading.Tasks.Task ExportVaultCsvToClipboard()
	{
		if (CurrentVaultOrWarn() is null) return;

		try
		{
			var csv = _svc.ExportVaultCsv(_rightVaultName);
			if (csv is null) { _status.Text = "Nothing to export."; return; }
			await SetClipboardText(csv);
			_status.Text = string.Format(TQVaultAE.Presentation.Resources.CSVExportedToClipboardNotification, DateTime.Now);
		}
		catch (Exception ex)
		{
			_status.Text = $"CSV export failed: {ex.Message}";
		}
	}

	private async System.Threading.Tasks.Task ExportVaultToPasteBin()
	{
		var vault = CurrentVaultOrWarn();
		if (vault is null) return;

		try
		{
			var json = _svc.Exchange.SerializePlayerCollection(vault);
			var url = await _svc.Exchange.ExportToPasteBinAsync(json, _rightVaultName);
			// The original copies the resulting URL to the clipboard, which is the only way the user
			// gets it — there is no dialog showing it.
			await SetClipboardText(url);
			_status.Text = $"Vault exported to PasteBin: {url} (copied to the clipboard)";
		}
		catch (Exception ex)
		{
			_status.Text = $"PasteBin export failed: {ex.Message}";
		}
	}

	private async System.Threading.Tasks.Task ImportVaultFromFile()
	{
		var vault = CurrentVaultOrWarn();
		if (vault is null) return;

		var files = await StorageProvider.OpenFilePickerAsync(new global::Avalonia.Platform.Storage.FilePickerOpenOptions
		{
			Title = "Import from File",
			AllowMultiple = false,
			FileTypeFilter = new[] { new global::Avalonia.Platform.Storage.FilePickerFileType("JSON") { Patterns = new[] { "*.json" } } },
		});
		if (files is null || files.Count == 0) return;

		try
		{
			var json = await System.IO.File.ReadAllTextAsync(files[0].Path.LocalPath);
			var result = _svc.Exchange.ImportFromJson(json);
			await ApplyVaultImport(vault, result, $"Imported from {files[0].Path.LocalPath}");
		}
		catch (Exception ex)
		{
			_status.Text = $"Import failed: {ex.Message}";
		}
	}

	/// <summary>
	/// Port of MainForm.HandleVaultImportFromJson (MainForm.Export.cs:272). Importing a vault is
	/// DESTRUCTIVE — it writes over whatever the target vault holds — so the original does not just do
	/// it: it offers "replace this vault" or "create a new one", and when the target still has items
	/// in it, it asks a second time before overwriting them. This port used to replace silently, which
	/// could wipe a full vault with no way back.
	/// </summary>
	private async System.Threading.Tasks.Task ApplyVaultImport(
		TQVaultAE.Application.PlayerCollection vault,
		TQVaultAE.Application.Results.ImportResult result,
		string doneMessage)
	{
		if (result is null || !result.Success)
		{
			_status.Text = result?.ErrorMessage ?? "Invalid import data.";
			return;
		}

		int choice = await MessageDialog.ShowChoice(this, TQRes.ImportVaultHeading,
			string.Format(System.Globalization.CultureInfo.CurrentCulture, TQRes.ImportVaultDialogText, result.VaultName),
			TQRes.ImportVaultReplaceButton, TQRes.ImportVaultCreateNewButton);

		if (choice < 0) return;

		// "Create New Vault": the original names it "<vault>_<timestamp>" so nothing is ever overwritten.
		if (choice == 1)
		{
			var newName = $"{result.VaultName}_{DateTime.Now:yyyyMMdd_HHmmss}";
			if (!_svc.CreateVaultFile(newName))
			{
				_status.Text = $"Could not create “{newName}”.";
				return;
			}

			var created = _svc.GetLoadedVault(newName);
			_svc.Exchange.ImportVaultInto(created, result);
			foreach (var sack in created) sack.IsModified = true;
			_svc.SaveVault(newName);

			RefreshVaultCombo(newName);
			_status.Text = string.Format(System.Globalization.CultureInfo.CurrentCulture,
				TQRes.ImportVaultSuccessCreate, newName);
			return;
		}

		// "Replace": ask again if there is anything to lose.
		bool hasItems = false;
		for (int i = 0; i < vault.NumberOfSacks && !hasItems; i++)
			hasItems = vault.GetSack(i)?.IsEmpty == false;

		if (hasItems && !await MessageDialog.ShowYesNo(this, TQRes.GlobalWarning, TQRes.ImportVaultWarning))
			return;

		_svc.Exchange.ImportVaultInto(vault, result);
		_right.Load(_svc.LoadVault(_rightVaultName));
		RefreshBoards();
		_status.Text = doneMessage;
	}

	/// <summary>
	/// Port of the VaultMaintenance block in MainForm.Vault: the dialog only reports what the user
	/// chose, and the work happens here. Each branch is a file operation plus a list refresh, and the
	/// new/copied/renamed vault becomes the selected one — the original selects it too, so the user
	/// sees the result instead of having to go find it in the drop-down.
	/// </summary>
	private void OpenVaultMaintenance()
	{
		// Deliberately NOT "await ShowDialog(...)" followed by the work. That continuation proved
		// unreliable here — it did not resume at all, so the dialog closed and nothing happened, with
		// no error anywhere to say why. Hooking Closed runs the work on the UI thread as part of the
		// dialog tearing down, which is deterministic.
		var dialog = new VaultMaintenanceDialog(_svc.ListVaults());

		dialog.Closed += async (_, _) =>
		{
			try
			{
				if (dialog.Action == VaultMaintenanceDialog.Maintenance.Delete
					&& !_svc.Settings.SuppressWarnings
					&& !await MessageDialog.ShowYesNo(this, "Delete Vault",
						$"Delete the vault \u201C{dialog.Source}\u201D?\n\nThis removes its file and cannot be undone."))
					return;

				ApplyVaultMaintenance(dialog);
			}
			catch (Exception ex)
			{
				_status.Text = $"Vault maintenance failed: {ex.Message}";
			}
		};

		dialog.Show(this);
	}

	private void ApplyVaultMaintenance(VaultMaintenanceDialog dialog)
	{
		string select = null;
		bool done = false;

		switch (dialog.Action)
		{
			case VaultMaintenanceDialog.Maintenance.New:
				done = _svc.CreateVaultFile(dialog.Target);
						select = done ? dialog.Target : null;
				_status.Text = done
					? $"Vault “{dialog.Target}” created."
					: $"Could not create “{dialog.Target}” — a vault by that name already exists.";
				break;

			case VaultMaintenanceDialog.Maintenance.Copy:
				done = _svc.CopyVaultFile(dialog.Source, dialog.Target);
				select = done ? dialog.Target : null;
				_status.Text = done
					? $"Vault “{dialog.Source}” copied to “{dialog.Target}”."
					: $"Could not copy to “{dialog.Target}” — that name is already taken.";
				break;

			case VaultMaintenanceDialog.Maintenance.Rename:
				done = _svc.RenameVaultFile(dialog.Source, dialog.Target);
				select = done ? dialog.Target : null;
				_status.Text = done
					? $"Vault “{dialog.Source}” renamed to “{dialog.Target}”."
					: $"Could not rename to “{dialog.Target}” — that name is already taken.";
				break;

			case VaultMaintenanceDialog.Maintenance.Delete:
				// DELIBERATE DIFFERENCE from the original, which deletes the vault file the moment its
				// dialog closes with no confirmation anywhere (VaultMaintenanceDialog.cs:361-379) —
				// one click from irreversibly losing a whole vault. The confirmation is asked in
				// ConfirmVaultDelete before we get here, and honours USettings.SuppressWarnings, the
				// same setting the original uses to skip its other confirmations.
				done = _svc.DeleteVaultFile(dialog.Source);
				// Fall back to Main Vault, which the original relies on always existing.
				select = done ? SaveGame.SaveGameService.MainVault : null;
				_status.Text = done
					? $"Vault “{dialog.Source}” deleted."
					: $"Could not delete “{dialog.Source}”.";
				break;

			default:
				return;   // cancelled
		}

		if (!done) return;

		RefreshVaultCombo(select);
	}

	/// <summary>Rebuild the vault drop-down after a maintenance action and select <paramref name="name"/>.</summary>
	private void RefreshVaultCombo(string name)
	{
		var vaults = _svc.ListVaults();
		var items = new List<string> { MaintainVaultEntry };
		items.AddRange(vaults);

		_vaultComboReverting = true;
		_vaultCombo.ItemsSource = items;
		_vaultComboReverting = false;

		if (_secondaryVaultCombo is not null) _secondaryVaultCombo.ItemsSource = vaults;

		if (name is not null && vaults.Contains(name))
			_vaultCombo.SelectedItem = name;
	}

	private void RefreshData()
	{
		var vaults = _svc.ListVaults();   // "Main Vault" is always first (created on demand)
		var chars = _svc.ListCharacters();
		var comboItems = new List<string> { MaintainVaultEntry };
		comboItems.AddRange(vaults);
		_vaultCombo.ItemsSource = comboItems;
		_charCombo.SetItems(chars);
		if (_secondaryVaultCombo is not null) _secondaryVaultCombo.ItemsSource = vaults;

		// Left = character panel (empty if no save present). Right = vault.
		if (chars.Count > 0)
		{
			// A character named on the command line wins over the remembered one — that is the whole
			// point of `TQVault MyHero` (the original's CommandLineArgs.Player).
			// USettings.LoadLastCharacter (MainForm.Loading.cs:339): otherwise reopen whoever was open
			// last, falling back to the first character when the remembered one is gone.
			var last = !string.IsNullOrWhiteSpace(Program.StartupCharacter)
				? Program.StartupCharacter
				: _svc.Settings.LoadLastCharacter ? _svc.Settings.LastCharacterName : null;
			var idx = string.IsNullOrEmpty(last)
				? 0
				: Math.Max(0, chars.ToList().FindIndex(c => string.Equals(c, last, StringComparison.OrdinalIgnoreCase)));
			_charCombo.SelectedIndex = idx;
		}
		else
			// No character: the stash panel still shows the shared transfer/relic stashes (their tabs
			// only depend on the sys files being present), while Storage Area stays hidden.
			_stash.Load(null, null, _svc.Translations, null, _svc.GetTransferStash(), _svc.GetRelicVaultStash());

		// USettings.LoadLastVault (MainForm.Loading.cs:351): the remembered vault, but only when it
		// still exists — the original explicitly refuses to create one here and falls back to Main
		// Vault instead.
		var startVault = SaveGame.SaveGameService.MainVault;
		if (_svc.Settings.LoadLastVault)
		{
			var remembered = _svc.Settings.LastVaultName;
			if (!string.IsNullOrEmpty(remembered) && vaults.Contains(remembered))
				startVault = remembered;
		}
		_vaultCombo.SelectedItem = startVault;
	}

	/// <summary>
	/// The forge. The pool it offers is everything currently on the two boards and in the stash —
	/// the same items the original lets you drag onto its panel.
	/// </summary>
	private void OpenForge()
	{
		if (_svc is null) return;

		var pool = new List<(Item Item, SackCollection Sack, string Label)>();
		foreach (var sack in AllSacks())
		{
			var collection = sack.Container?.Sack;
			if (collection is null) continue;
			foreach (var it in collection)
			{
				if (it.IsInWeaponSlot || RecordId.IsNullOrEmpty(it.BaseItemId)) continue;
				pool.Add((it, collection, _svc.GetFriendlyNames(it).FullName));
			}
		}

		if (pool.Count == 0)
		{
			_status.Text = "Nothing to forge with — open a vault or a character first.";
			return;
		}

		var dialog = new ForgeDialog(pool, _svc.LevelRequirementOf, _svc.OfTheTinkererName);
		dialog.Closed += (_, _) =>
		{
			try
			{
				if (!dialog.Forged || dialog.Result is null) return;

				// A forge rewrites the item in place, so nothing marked its sack — and saving is
				// decided by the sacks. Mark it, or the result is lost on exit.
				if (dialog.ResultSack is not null) dialog.ResultSack.IsModified = true;

				// Re-read the item from the database and drop its cached names, as ForgeItem does,
				// or the tooltip would keep describing the item it used to be.
				_svc.RefreshItem(dialog.Result);
				foreach (var s in AllSacks()) s.InvalidateVisual();
				_status.Text = $"Forged \u201C{_svc.GetFriendlyNames(dialog.Result).FullName}\u201D.";
			}
			catch (Exception ex)
			{
				_status.Text = $"Forge failed: {ex.Message}";
			}
		};
		dialog.Show(this);
	}

	/// <summary>
	/// The character editor. The dialog only collects values; applying them goes through
	/// CommitPlayerInfo, and the stats panel is reloaded so the change shows immediately.
	/// </summary>
	private void OpenCharacterEditor()
	{
		var name = _charCombo?.SelectedName;
		var info = name is null ? null : _svc?.GetPlayerInfo(name);
		if (info is null)
		{
			_status.Text = "Select a character first.";
			return;
		}
		if (!_svc.Settings.AllowCharacterEdit)
		{
			// The original checks this too before applying anything (UpdatePlayerInfo's first line).
			_status.Text = "Character editing is disabled in the settings (Allow Cheats).";
			return;
		}

		var dialog = new CharacterEditDialog(info, _svc.NewPlayerInfo, _svc.MasteryLines(name));
		dialog.Closed += (_, _) =>
		{
			try
			{
				if (dialog.Result is null) return;
				if (!_svc.ApplyCharacterEdit(name, dialog.Result, dialog.ResetMasteries))
				{
					_status.Text = "Could not apply the changes.";
					return;
				}
				// GetSkillStatBonus() after the editor closes (StashPanel.cs:417): editing masteries
				// or skills changes the skill bonuses folded into the Calculated* stats.
				_svc.RefreshStatBonuses(name);
				_stash.RefreshPlayerInfo(_svc.GetPlayerInfo(name));
				_status.Text = dialog.ResetMasteries
					? $"\u201C{name}\u201D updated; masteries reset."
					: $"\u201C{name}\u201D updated.";
			}
			catch (Exception ex)
			{
				_status.Text = $"Character edit failed: {ex.Message}";
			}
		};
		dialog.Show(this);
	}

	/// <summary>
	/// Character tags — the original's tools menu on the character combo (ComboBoxCharacter's
	/// context menu). The feature itself is <see cref="ITagService"/>'s: the tag list, the per-character
	/// assignment mapping and the colours all live there and are only driven from here.
	///
	/// The original nests colour / delete / rename under each tag. Ours are separate submenus for the
	/// reason noted below (a parent MenuItem cannot be clicked in Avalonia), but the operations are
	/// the same set, and each entry carries its tag's colour the way the original's does.
	/// </summary>
	private async System.Threading.Tasks.Task OpenCharacterTags()
	{
		var character = _charCombo?.SelectedName;
		if (_svc is null || string.IsNullOrEmpty(character))
		{
			_status.Text = "Select a character first.";
			return;
		}

		var assigned = new HashSet<string>(_svc.TagsOf(character), StringComparer.OrdinalIgnoreCase);
		var all = _svc.AllTags();
		var items = new List<object>();

		// Duplicate / Archive — the original's character tools, alongside Tags. Duplicate copies the
		// save folder under a new name; Archive moves it to the archive area (and back).
		var duplicate = new MenuItem { Header = TQRes.DuplicateCharacter_ButtonText };
		duplicate.Click += (_, _) => _ = DuplicateCharacterFlow(character);
		items.Add(duplicate);

		bool archived = _svc.IsCharacterArchived(character);
		var archive = new MenuItem { Header = archived ? TQRes.GlobalUnArchive : TQRes.GlobalArchive };
		archive.Click += (_, _) =>
		{
			if (_svc.ArchiveCharacter(character, !archived))
			{ RefreshData(); _status.Text = archived ? $"“{character}” unarchived." : $"“{character}” archived."; }
		};
		items.Add(archive);
		items.Add(new Separator());

		// Tags are a FLAT list on purpose. Giving each one a submenu (for "delete") makes the parent
		// entry un-clickable — Avalonia expands the submenu instead of raising Click — so the tag
		// could never actually be assigned. Deletion lives in its own submenu below.
		foreach (var (name, colour) in all)
		{
			var tagName = name;
			var on = assigned.Contains(tagName);
			var entry = new MenuItem
			{
				Header = (on ? "\u2713  " : "     ") + tagName,
				Background = TagBrush(colour),
				Foreground = Brushes.Black,
			};
			entry.Click += (_, _) =>
			{
				if (_svc.SetTag(character, tagName, !on))
					_status.Text = !on
						? $"Tagged \u201C{character}\u201D as \u201C{tagName}\u201D."
						: $"Removed \u201C{tagName}\u201D from \u201C{character}\u201D.";
			};
			items.Add(entry);
		}

		if (all.Count > 0) items.Add(new Separator());

		var add = new MenuItem { Header = "Add tag..." };
		add.Click += (_, _) => _ = AddCharacterTag();
		items.Add(add);

		if (all.Count > 0)
		{
			// One submenu per operation instead of the original's per-tag submenu \u2014 same reason as
			// above: a MenuItem that has children never raises Click, it expands.
			items.Add(TagSubmenu("Set tag colour", all, t => _ = SetCharacterTagColour(t)));
			items.Add(TagSubmenu("Rename tag", all, t => _ = RenameCharacterTag(t)));
			items.Add(TagSubmenu("Delete tag", all, t =>
			{
				if (_svc.DeleteTag(t)) _status.Text = $"Tag \u201C{t}\u201D deleted.";
			}));
		}

		var flyout = new MenuFlyout { ItemsSource = items };
		flyout.ShowAt(_charCombo);
		await System.Threading.Tasks.Task.CompletedTask;
	}

	/// <summary>A submenu listing every tag, each swatched in its own colour, running one action.</summary>
	private MenuItem TagSubmenu(string header, IReadOnlyList<(string Name, System.Drawing.Color Color)> tags,
		Action<string> action)
	{
		var root = new MenuItem { Header = header };
		root.ItemsSource = tags.Select(t =>
		{
			var tagName = t.Name;
			var entry = new MenuItem
			{
				Header = tagName,
				Background = TagBrush(t.Color),
				Foreground = Brushes.Black,
			};
			entry.Click += (_, _) => action(tagName);
			return (object)entry;
		}).ToList();
		return root;
	}

	private static IBrush TagBrush(System.Drawing.Color c)
		=> new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));

	/// <summary>
	/// Repaint a tag — the original's per-tag "Color" entry, which calls
	/// <c>UpdateTag(name, name, r, g, b)</c> after its colour dialog, i.e. the name goes through
	/// unchanged and only the colour moves.
	/// </summary>
	private async System.Threading.Tasks.Task SetCharacterTagColour(string tagName)
	{
		var current = _svc.AllTags().FirstOrDefault(t => t.Name == tagName).Color;
		var picked = await ColorPickerDialog.Ask(this, $"Colour of “{tagName}”",
			Color.FromRgb(current.R, current.G, current.B));
		if (picked is null) return;

		var c = picked.Value;
		_status.Text = _svc.UpdateTag(tagName, tagName, c.R, c.G, c.B)
			? $"Tag “{tagName}” recoloured."
			: $"Could not recolour “{tagName}”.";
	}

	/// <summary>
	/// Rename a tag, keeping its colour. It goes through UpdateTag rather than delete+add because the
	/// service also rewrites the per-character assignment map — delete+add would strip the tag from
	/// every character that had it.
	/// </summary>
	private async System.Threading.Tasks.Task RenameCharacterTag(string tagName)
	{
		var newName = await TextPromptDialog.Ask(this, TQRes.GlobalRename, $"New name for “{tagName}”:");
		if (string.IsNullOrWhiteSpace(newName)) return;

		// The original's two refusals, with its own (localized) wording — ComboBoxCharacter.cs:602-616.
		if (string.Equals(newName.Trim(), tagName, StringComparison.OrdinalIgnoreCase))
		{
			await MessageDialog.ShowOk(this, TQRes.GlobalWarning, TQRes.TagMustBeDifferent);
			return;
		}
		if (_svc.AllTags().Any(t => string.Equals(t.Name, newName.Trim(), StringComparison.OrdinalIgnoreCase)))
		{
			await MessageDialog.ShowOk(this, TQRes.GlobalWarning, TQRes.TagExists);
			return;
		}

		var keep = _svc.AllTags().FirstOrDefault(t => t.Name == tagName).Color;
		_status.Text = _svc.UpdateTag(tagName, newName, keep.R, keep.G, keep.B)
			? $"Tag “{tagName}” renamed to “{newName.Trim()}”."
			: TQRes.TagExists;
	}

	/// <summary>Duplicate a character — ask a name, copy the save folder (GameFileService).</summary>
	private async System.Threading.Tasks.Task DuplicateCharacterFlow(string character)
	{
		// The original names each refusal separately (DuplicateCharacterDialog): no source, an
		// unusable name, a name already taken, and the copy itself failing. One catch-all "may already
		// exist" told the user the wrong thing in three of those four cases.
		if (string.IsNullOrWhiteSpace(character))
		{
			await MessageDialog.ShowOk(this, TQRes.DuplicateCharacter_ModalTitle, TQRes.DuplicateCharacter_SourceRequired);
			return;
		}

		var newName = await TextPromptDialog.Ask(this, TQRes.DuplicateCharacter_ModalTitle,
			TQRes.DuplicateCharacter_NewNameRequired);
		if (string.IsNullOrWhiteSpace(newName)) return;

		newName = newName.Trim();

		if (newName.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
		{
			await MessageDialog.ShowOk(this, TQRes.DuplicateCharacter_ModalTitle, TQRes.DuplicateCharacter_NewNameMustBeValid);
			return;
		}

		if (_svc.ListCharacters().Any(c => string.Equals(c, newName, StringComparison.OrdinalIgnoreCase)))
		{
			await MessageDialog.ShowOk(this, TQRes.DuplicateCharacter_ModalTitle, TQRes.DuplicateCharacter_NewNameAlreadyUsed);
			return;
		}

		if (_svc.DuplicateCharacter(character, newName))
		{ RefreshData(); _status.Text = $"“{character}” duplicated as “{newName}”."; }
		else
			await MessageDialog.ShowOk(this, TQRes.DuplicateCharacter_ModalTitle, TQRes.DuplicateCharacter_Error);
	}

	private async System.Threading.Tasks.Task AddCharacterTag()
	{
		var name = await TextPromptDialog.Ask(this, TQRes.TagsAdd, "Tag name:");
		if (string.IsNullOrWhiteSpace(name)) return;

		// ComboBoxCharacter.cs:708-714 refuses a duplicate by name, case-insensitively.
		if (_svc.AllTags().Any(t => string.Equals(t.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)))
		{
			await MessageDialog.ShowOk(this, TQRes.GlobalWarning, TQRes.TagExists);
			return;
		}

		_status.Text = _svc.AddTag(name) ? $"Tag “{name.Trim()}” added." : TQRes.TagExists;
	}

	/// <summary>
	/// The full advanced search — the original's SearchDialogAdvanced. Preparing the database
	/// (resolving every item's names so they can be grouped) is what the original hides behind a
	/// progress bar; it runs off the UI thread here for the same reason.
	/// </summary>
	private async System.Threading.Tasks.Task OpenAdvancedSearch()
	{
		_status.Text = TQRes.SearchBuildingData;
		var logic = _svc.AdvancedSearch;
		int count = await System.Threading.Tasks.Task.Run(() => logic.Prepare());

		if (count == 0)
		{
			_status.Text = "Nothing is loaded to search. Open a vault or a character first.";
			return;
		}

		var results = await AdvancedSearchDialog.Search(this, logic, _svc.SearchQueries);
		if (results is null) return;   // cancelled

		if (results.Count == 0)
		{
			_status.Text = string.Format(TQRes.MainFormNoItemsFound, TQRes.SearchDialogCaption);
			return;
		}

		var dialog = new ResultsDialog(TQRes.SearchDialogCaption, results);
		dialog.ResultChosen += GoToResult;
		dialog.Show(this);
	}

	private async System.Threading.Tasks.Task OpenSearchDialog()
	{
		var dialog = new SearchDialog(_highlightBox.Text, _svc?.Translations);
		await dialog.ShowDialog(this);
		if (dialog.Query is null && dialog.Filter is null) return;   // cancelled

		// The box is deliberately NOT written here. Avalonia raises TextChanged from the assignment
		// asynchronously, so it lands AFTER this method returns — a guard flag around the assignment
		// does not hold, and the handler's "typing replaces the dialog's facets" rule then wiped the
		// filter we had just built. Leaving the box alone removes the race entirely; the query is
		// reported in the status line instead.
		// Marshal back to the UI thread before touching anything visual. The continuation after
		// ShowDialog is not guaranteed to resume there, and when it does not, every UI write in
		// ApplyHighlight (status text, SetHighlight, InvalidateVisual) is lost silently — the search
		// ran and matched, but nothing on screen changed and no error surfaced.
		var query = dialog.Query;
		var filter = dialog.Filter;
		global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
		{
			ApplyHighlight(query, filter);
			ShowSearchResults(query, filter);
		});
	}

	/// <summary>
	/// Port of MainForm.DisplayResults: the hits go into the results window, and nothing found says
	/// so with the original's wording instead of opening an empty list.
	///
	/// Highlighting alone was not enough once the search really did span every loaded vault: a hit
	/// in a vault that is not on either board shaded nothing, so it looked exactly like no hit.
	/// </summary>
	private void ShowSearchResults(string query, TQVaultAE.Domain.Entities.HighlightFilterValues filter)
	{
		var results = _svc.SearchResults(query, filter);
		if (results.Count == 0)
		{
			_status.Text = string.Format(TQRes.MainFormNoItemsFound, query ?? string.Empty);
			return;
		}

		var dialog = new ResultsDialog(query, results);
		dialog.ResultChosen += GoToResult;
		dialog.Show(this);
	}

	/// <summary>
	/// Port of MainForm.SelectResult: switch the board to whatever holds the item, open the right
	/// bag, and select the item there. The branches are the original's — vault by container name and
	/// sack number, player inventory versus a player bag (sack 0 is the inventory, the rest are bags
	/// offset by one, which is why the original subtracts one), stash by its bag.
	/// </summary>
	private void GoToResult(TQVaultAE.Application.Results.SearchResult result)
	{
		if (result?.Item is null) return;

		foreach (var s in AllSacks()) s.ClearSelection();

		if (result.SackType == SackType.Vault)
		{
			if (!string.IsNullOrEmpty(result.ContainerName)
				&& _vaultCombo.ItemsSource is IEnumerable<string> vaults
				&& vaults.Contains(result.ContainerName))
				_vaultCombo.SelectedItem = result.ContainerName;

			_right.SelectTab(result.SackNumber);
			SelectFoundItem(_right.Panel, result.Item);
			_status.Text = $"“{result.ItemName}” — {result.ContainerName}, bag {result.SackNumber + 1}.";
			return;
		}

		if (result.SackType is SackType.Player or SackType.Equipment or SackType.Stash
			|| result.StashType.HasValue)
		{
			// MainForm.Search.cs:104-108: a hit on the character means the character has to be BACK
			// on screen — otherwise "go to result" selects the item on a board the second vault is
			// covering, and nothing visible happens.
			if (_secondVaultShown) ToggleSecondVault();

			var characters = _svc.ListCharacters();
			int idx = characters.ToList().FindIndex(c =>
				string.Equals(c, result.ContainerName, StringComparison.OrdinalIgnoreCase));
			if (idx >= 0) _charCombo.SelectedIndex = idx;

			// Open the board the hit actually lives on, as the original does before selecting it
			// (MainForm.Search.cs:117-139). Selecting an item on a bag or a stash tab that is not on
			// screen looks exactly like nothing happening.
			if (result.SackType == SackType.Player)
			{
				// Sack 0 is the inventory; the bags follow, offset by one.
				if (result.SackNumber > 0) _left.SelectBag(result.SackNumber - 1);
			}
			else
			{
				// Equipment and the three stashes are tab 0..3 — StashType's values ARE those tab
				// indices (BagIdConstants), which is what the original relies on too.
				int tab = result.SackType == SackType.Equipment
					? BagIdConstants.BAGID_EQUIPMENTPANEL
					: result.StashType.HasValue ? (int)result.StashType.Value : result.SackNumber;
				_stash.SelectTab(tab);
			}

			// The player board shows the inventory and the bag side by side, and the stash board owns
			// its four tabs, so rather than deriving which control holds the item from the sack
			// number the item is looked for on every grid — the one that has it selects it.
			foreach (var s in _left.Sacks) SelectFoundItem(s, result.Item);
			foreach (var s in _stash.Sacks) SelectFoundItem(s, result.Item);

			_status.Text = $"“{result.ItemName}” — {result.ContainerName}.";
		}
	}

	/// <summary>Select an item on a board if that board is the one holding it (SackPanel.SelectItem).</summary>
	private void SelectFoundItem(SackPanelControl sack, Item item)
	{
		if (sack?.Container?.Sack is null) return;
		if (!sack.Container.Sack.Contains(item)) return;
		sack.ClearSelection();
		sack.ToggleSelected(item);
		sack.InvalidateVisual();
	}

	/// <summary>
	/// <paramref name="filter"/> is passed in explicitly rather than held in shared state. The reason is
	/// a race: Avalonia raises
	/// TextChanged asynchronously, so the reset could land between the Search dialog storing its
	/// filter and this method reading it, and the search silently ran unfiltered.
	/// </summary>
	private void ApplyHighlight(string query, TQVaultAE.Domain.Entities.HighlightFilterValues filter = null)
	{
		// Matching is the original's, not ours: HighlightService walks EVERY loaded player, vault and
		// stash and matches on friendly names plus requirement info. The earlier local version scanned
		// only the two grids on screen with a plain substring test, so it silently missed hits in
		// vaults and stashes that were loaded but not currently shown.
		var matches = _svc.Highlight(query, filter);

		if (matches.Count == 0 && string.IsNullOrWhiteSpace(query) && filter is null)
		{
			foreach (var s in AllSacks()) s.SetHighlight(null);
			_stash.Equipment.SetHighlight(null);
			_status.Text = "";
			return;
		}

		var set = new HashSet<Item>(matches);
		foreach (var s in AllSacks()) s.SetHighlight(set);
		_stash.Equipment.SetHighlight(set);
		var what = string.IsNullOrWhiteSpace(query)
			? "the search filter"
			: $"“{query.Trim()}”{(filter is null ? "" : " + filter")}";
		_status.Text = $"{set.Count} item{(set.Count == 1 ? "" : "s")} match {what}";
	}

	/// <summary>
	/// The system menu — port of WindowMenu. Same six entries in the same order (Restore, Move,
	/// Size, Minimize, Scale back to normal size, Maximize, Close) with the original's own strings,
	/// and the same enabling rules it applies per window state: in the normal state Restore is off
	/// and Move/Size are on; once maximised, Move, Size and Maximize go off and Restore comes on;
	/// minimised leaves only Restore and Maximize.
	///
	/// Move and Size start the same drags the border does, since on a borderless window that is what
	/// the Windows commands behind those entries end up doing.
	/// </summary>
	private void ShowSystemMenu(Point at)
	{
		bool maximised = _pseudoMaximized;

		var items = new List<object>();

		var restore = new MenuItem { Header = TQRes.GlobalRestore, IsEnabled = maximised };
		restore.Click += (_, _) => ToggleMaximize();
		items.Add(restore);

		var move = new MenuItem { Header = TQRes.GlobalMove, IsEnabled = !maximised };
		move.Click += (_, _) => _pendingWindowDrag = true;
		items.Add(move);

		var size = new MenuItem { Header = TQRes.GlobalSize, IsEnabled = !maximised && CanResize };
		size.Click += (_, _) => _pendingWindowResize = true;
		items.Add(size);

		var minimize = new MenuItem { Header = TQRes.GlobalMinimize };
		minimize.Click += (_, _) => WindowState = WindowState.Minimized;
		items.Add(minimize);

		// "Scale back to normal size" — the same action as the ButtonScaleTo1 the original shows
		// only when the scale is not 1, so it is offered only then here too.
		var normalize = new MenuItem
		{
			Header = TQRes.GlobalNormalize,
			IsEnabled = Math.Abs(UIScale.Scale - 1f) > 0.0005f,
		};
		normalize.Click += (_, _) =>
		{
			WindowState = WindowState.Normal;
			_pseudoMaximized = false;
			_restoreBounds = null;
			UIScale.ResetToOne();
		};
		items.Add(normalize);

		var maximize = new MenuItem { Header = TQRes.GlobalMaximize, IsEnabled = !maximised };
		maximize.Click += (_, _) => ToggleMaximize();
		items.Add(maximize);

		items.Add(new Separator());

		var close = new MenuItem { Header = TQRes.GlobalClose + "\tAlt+F4" };
		close.Click += (_, _) => Close();
		items.Add(close);

		new MenuFlyout { ItemsSource = items }.ShowAt(this, showAtPointer: true);
	}

	// Move / Size from the system menu arm the next press, the way the Windows commands hand the
	// window over to a drag that starts on the following click.
	private bool _pendingWindowDrag, _pendingWindowResize;

	#region Window chrome hit-testing (port of VaultForm.OnNonClientHitTest / CreateBorderRects)

	// CreateBorderRects: cornerWidth = sideBorder.Width + 2, cornerHeight = bottomBorder.Height + 2,
	// titleBarHeight = topBorder.Height + 2 — in design units, since the frame they belong to is
	// scaled with the rest of the tree (see BuildChrome). The hit test below scales them so the grab
	// bands always line up with the border the user can actually see.
	private const double CornerW = WindowFrame.SideWidth + 2;      // 6
	private const double CornerH = WindowFrame.BottomHeight + 2;   // 6
	private const double CaptionH = WindowFrame.TopHeight + 2;     // 19

	/// <summary>
	/// Port of VaultForm.OnNonClientHitTest: the outer border bands resize the window and the top
	/// strip drags it. Resizing only happens in the normal window state and while
	/// ResizeCustomAllowed — same two conditions as the original.
	/// </summary>
	private void WireWindowChrome()
	{
		// Right-click on the caption opens the system menu — the original's WindowMenu, which
		// VaultForm shows there because a borderless window has no real one for the window manager
		// to provide (VaultForm.cs:210).
		AddHandler(PointerPressedEvent, (_, e) =>
		{
			if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;
			if (e.Source is SkinButton || (e.Source as Visual)?.FindAncestorOfType<SkinButton>() is not null)
				return;

			var pos = e.GetPosition(this);
			if (pos.Y >= CaptionH * UIScale.Scale) return;

			ShowSystemMenu(pos);
			e.Handled = true;
		}, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);

		AddHandler(PointerPressedEvent, (_, e) =>
		{
			if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
				return;

			// The window-control buttons sit INSIDE the caption strip (and close even overlaps the
			// right resize band), so a tunnelling handler would swallow their clicks. The original
			// has no such conflict: those buttons are child controls, and Windows only consults
			// WM_NCHITTEST where no child window covers the point. Skip them the same way.
			if (e.Source is SkinButton || (e.Source as Visual)?.FindAncestorOfType<SkinButton>() is not null)
				return;

			var p = e.GetPosition(this);
			double w = Bounds.Width, h = Bounds.Height;

			// A Move or Size just chosen from the system menu takes this press.
			if (_pendingWindowDrag)
			{
				_pendingWindowDrag = false;
				BeginMoveDrag(e);
				e.Handled = true;
				return;
			}
			if (_pendingWindowResize)
			{
				_pendingWindowResize = false;
				BeginResizeDrag(WindowEdge.SouthEast, e);
				e.Handled = true;
				return;
			}

			// Design-space bands scaled into window pixels, matching the drawn (scaled) border.
			double cornerW = CornerW * UIScale.Scale;
			double cornerH = CornerH * UIScale.Scale;
			double captionH = CaptionH * UIScale.Scale;

			if (WindowState == WindowState.Normal && CanResize)
			{
				bool left = p.X < cornerW, right = p.X >= w - cornerW;
				bool top = p.Y < cornerH, bottom = p.Y >= h - cornerH;

				// Corners first, then edges — the original's if/else-if order exactly.
				WindowEdge? edge =
					  left && top ? WindowEdge.NorthWest
					: right && top ? WindowEdge.NorthEast
					: left && bottom ? WindowEdge.SouthWest
					: right && bottom ? WindowEdge.SouthEast
					: top ? WindowEdge.North
					: bottom ? WindowEdge.South
					: left ? WindowEdge.West
					: right ? WindowEdge.East
					: null;

				if (edge is not null)
				{
					BeginResizeDrag(edge.Value, e);
					e.Handled = true;
					return;
				}
			}

			// topBorderRect = Caption: drag the window (x inset by a corner on each side).
			if (p.Y < captionH && p.X >= cornerW && p.X < w - cornerW)
			{
				BeginMoveDrag(e);
				e.Handled = true;
			}
		}, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
	}

	#endregion

	#region Scaling (port of VaultForm.ScaleForm / ResizeEndCallback / InitialScaling)

	/// <summary>
	/// Maximize/restore, the original's way. <see cref="UIScale.MaximizedBounds"/> gives the largest
	/// design-ratio rectangle the working area allows; we apply it to the WINDOW rather than letting
	/// the window manager own a full-screen frame with the UI floating inside it.
	/// </summary>
	private void ToggleMaximize()
	{
		if (_pseudoMaximized)
		{
			_pseudoMaximized = false;
			if (_restoreBounds is { } r)
			{
				// Size first, then position, and the position on a later pass: the window manager
				// re-places the frame itself when the size changes (the Y snaps to the work-area
				// top), so assigning Position inline is overwritten right after we set it.
				Width = r.Width;
				Height = r.Height;
				var target = r.Position;
				global::Avalonia.Threading.Dispatcher.UIThread.Post(
					() => Position = target,
					global::Avalonia.Threading.DispatcherPriority.Background);
			}
			_restoreBounds = null;
			RefreshNormalizeBox();
			return;
		}

		ApplyPseudoMaximize();
	}

	private void ApplyPseudoMaximize()
	{
		var scaling = Screens?.ScreenFromWindow(this)?.Scaling ?? 1.0;

		// Only the FIRST maximize records where to go back to. The window manager can hand us a
		// maximized state while we already are pseudo-maximized (it re-asserts the atom, a tiling
		// shortcut fires, ...); capturing again there would overwrite the real restore geometry with
		// the maximized one and the window could never shrink back.
		if (!_pseudoMaximized)
			_restoreBounds = new PixelRect(
				Position,
				new PixelSize((int)Math.Round(Width * scaling), (int)Math.Round(Height * scaling)));

		var (x, y, w, h) = UIScale.MaximizedBounds(WorkingAreaSize());

		// The working area is reported in physical pixels; Position is physical, Width/Height logical.
		var origin = Screens?.ScreenFromWindow(this)?.WorkingArea.Position ?? new PixelPoint(0, 0);
		Width = w;
		Height = h;
		Position = new PixelPoint(
			origin.X + (int)Math.Round(x * scaling),
			origin.Y + (int)Math.Round(y * scaling));

		_pseudoMaximized = true;
		RefreshNormalizeBox();
	}

	/// <summary>
	/// The window manager can maximize us behind our back (title-bar double click, Super+Up, a tiling
	/// shortcut). That state ignores the locked aspect ratio, so bounce straight back out of it and
	/// apply our own rectangle instead.
	/// </summary>
	protected override void OnPropertyChanged(global::Avalonia.AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);

		if (change.Property != WindowStateProperty
			|| change.GetNewValue<WindowState>() != WindowState.Maximized
			|| _bouncingMaximize)
			return;

		// Both guards matter. Clearing the state inline re-enters this callback (the X11 backend
		// re-asserts the atom, so set -> notify -> set recurses until the stack dies), so the bounce
		// is posted, and the flag keeps the posted bounce from re-triggering itself.
		_bouncingMaximize = true;
		global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
		{
			try
			{
				WindowState = WindowState.Normal;
				// Always re-apply: the window manager just overwrote our geometry with its own
				// full-screen frame, so even when we were already pseudo-maximized the rectangle
				// has to be put back. ApplyPseudoMaximize keeps the original restore bounds.
				ApplyPseudoMaximize();
			}
			finally
			{
				_bouncingMaximize = false;
			}
		}, global::Avalonia.Threading.DispatcherPriority.Background);
	}

	/// <summary>
	/// The screen working area in device-independent pixels — the argument
	/// VaultForm.InitialScaling takes (Screen.FromControl(this).WorkingArea). Avalonia reports the
	/// working area in physical pixels, so it is divided by the monitor scaling to land in the same
	/// space our design coordinates live in. Falls back to the design size when no screen is known
	/// (headless), which makes InitialScaling a no-op instead of shrinking the UI.
	/// </summary>
	private global::Avalonia.Size WorkingAreaSize()
	{
		var screen = Screens?.Primary ?? (Screens?.All.Count > 0 ? Screens.All[0] : null);
		if (screen is null)
			return new global::Avalonia.Size(UIScale.NORMAL_FORMWIDTH, UIScale.NORMAL_FORMHEIGHT);

		var scaling = screen.Scaling <= 0 ? 1.0 : screen.Scaling;
		return new global::Avalonia.Size(screen.WorkingArea.Width / scaling, screen.WorkingArea.Height / scaling);
	}

	/// <summary>
	/// Re-applies the current scale to the whole tree — the Avalonia counterpart of the
	/// `this.Scale(new SizeF(scaling, scaling))` inside VaultForm.ScaleForm — then snaps the window
	/// to the scaled design size (ScaleForm resizes the form too), refreshes the normalize button
	/// (RefreshNormalizeBox) and persists (USettings.Scale = UIService.Scale; USettings.Save()).
	/// </summary>
	private void OnScaleChanged()
	{
		if (_scaleHost is null)
			return;

		_applyingScale = true;
		try
		{
			_scaleHost.LayoutTransform = new ScaleTransform(UIScale.Scale, UIScale.Scale);

			// Snap back to the exact scaled design size — this is what keeps the aspect ratio locked
			// (the original's FormDesignRatio). Only while the window is in its normal state: when it
			// is maximized the window manager owns the size, and the original likewise defers to it
			// (MaximizedBounds) instead of resizing the form itself.
			if (WindowState == WindowState.Normal)
			{
				var size = UIScale.ScaledFormSize;
				Width = size.Width;
				Height = size.Height;
			}
		}
		finally
		{
			_applyingScale = false;
		}

		PlaceButtons();          // button sizes follow the scale (ScaleControl), positions the width
		RefreshNormalizeBox();
		UIScale.Persist(_svc?.Settings);
	}

	/// <summary>
	/// Port of VaultForm.ResizeEndCallback + ScaleForm: a resize is turned into a scale factor from
	/// the height ratio (`scalingFactor = this.Size.Height / resizeTo.Height`), and the form is then
	/// snapped back to the exact scaled design size, which is what keeps the original's aspect ratio
	/// locked (FormDesignRatio). Out-of-band factors are rejected by the UIScale clamp, and the
	/// window's Min/Max size stops the drag at 0.4x / 2x in the first place.
	/// </summary>
	protected override void OnResized(WindowResizedEventArgs e)
	{
		base.OnResized(e);

		// PlaceButtons is driven off the window width, so it runs on every resize (the original
		// re-runs it from ResizeCallback for exactly the same reason).
		PlaceButtons();

		// Our own snap-back, not a user drag.
		if (_applyingScale || _scaleHost is null)
			return;

		// Scale to whichever axis is the tighter fit. In the normal state the window has already
		// been snapped to the design aspect ratio, so both ratios agree and this is just
		// "height / design height" — the original's ResizeEndCallback ratio. It differs only when
		// the window manager imposes a non-design aspect (e.g. it maximized us), and then fitting
		// the tighter axis keeps the UI proportional instead of letting it overflow — the same
		// outcome the original gets by constraining MaximizedBounds to FormDesignRatio.
		var factor = (float)Math.Min(
			e.ClientSize.Width / UIScale.NORMAL_FORMWIDTH,
			e.ClientSize.Height / UIScale.NORMAL_FORMHEIGHT);
		if (Math.Abs(factor - UIScale.Scale) < 0.0005f)
			return;

		// Assigning Scale clamps to 0.4-2.0 and raises Changed -> OnScaleChanged re-applies+persists.
		UIScale.Scale = factor;
	}

	/// <summary>
	/// The size we ask for is not always the size we get: a window manager may hand back a slightly
	/// smaller client area (WSLg gives 1070 where the working area claimed 1080), and if we kept the
	/// scale we computed from the working area the bottom of the UI would sit outside the window.
	/// Re-fit once against the client area we actually received, which is the same "fit the tighter
	/// axis" rule OnResized uses.
	/// </summary>
	protected override void OnOpened(EventArgs e)
	{
		base.OnOpened(e);
		ShowStartupError();

		var actual = ClientSize;
		if (actual.Width <= 0 || actual.Height <= 0)
			return;

		var factor = (float)Math.Min(
			actual.Width / UIScale.NORMAL_FORMWIDTH,
			actual.Height / UIScale.NORMAL_FORMHEIGHT);

		if (Math.Abs(factor - UIScale.Scale) > 0.0005f)
			UIScale.Scale = factor;

		PlaceButtons();
		StartFadeIn();
	}

	private string _startupError;

	private void ShowStartupError()
	{
		if (_startupError is not { } error) return;
		_startupError = null;
		_ = MessageDialog.ShowOk(this, TQRes.MainFormPlayerReadError, error);
	}

	/// <summary>
	/// Port of MainForm's fade-in (fadeInTimer, Designer Interval = 50ms; FadeInTimerTick raises
	/// Opacity by USettings.FadeInInterval per tick until it reaches 1). The setting had no consumer
	/// here because the window simply appeared at full opacity, so configuring the interval did
	/// nothing. A non-positive interval shows the window at once rather than never.
	/// </summary>
	private void StartFadeIn()
	{
		double step = _svc?.Settings.FadeInInterval ?? 0;
		if (step <= 0) { Opacity = 1; return; }

		Opacity = 0;
		var timer = new global::Avalonia.Threading.DispatcherTimer
		{
			Interval = TimeSpan.FromMilliseconds(50),   // MainForm.Designer.cs:325
		};
		timer.Tick += (_, _) =>
		{
			if (Opacity < 1)
				Opacity = Math.Min(1.0, Opacity + step);
			else
				timer.Stop();
		};
		timer.Start();
	}

	/// <summary>
	/// Port of VaultForm.RefreshNormalizeBox / NormalizeBox: the "scale back to normal size" button
	/// exists only while the UI is actually scaled.
	/// </summary>
	private void RefreshNormalizeBox()
	{
		if (_scaleTo1Button is not null)
			_scaleTo1Button.IsVisible = UIScale.NormalizeBoxVisible;
	}

	#endregion

	/// <summary>
	/// Port of the "update last loaded vault / character" block in MainForm.Loading: only record when
	/// the corresponding setting is on, and only when the value actually changed, so a user who never
	/// enabled the option keeps a clean UserConfig.xml.
	/// </summary>
	private void RememberLastOpened()
	{
		var settings = _svc.Settings;
		var changed = false;

		if (settings.LoadLastVault && !string.IsNullOrEmpty(_rightVaultName)
			&& !string.Equals(_rightVaultName, settings.LastVaultName, StringComparison.OrdinalIgnoreCase))
		{
			settings.LastVaultName = _rightVaultName;
			changed = true;
		}

		if (settings.LoadLastCharacter)
		{
			var name = _charCombo?.SelectedName;
			if (!string.IsNullOrEmpty(name)
				&& !string.Equals(name, settings.LastCharacterName, StringComparison.OrdinalIgnoreCase))
			{
				settings.LastCharacterName = name;
				changed = true;
			}
		}

		if (changed)
		{
			try { settings.Save(); }
			catch { /* a failed preference write must not block closing */ }
		}
	}

	/// <summary>
	/// The whole keyboard map of the original, in one place.
	///
	/// The original splits it across MainForm.MainFormKeyDown (Lifecycle.cs:155-180, the global
	/// shortcuts) and SackPanel.KeyDownCallback / KeyPressCallback (SackPanel.cs:1490-1657, the
	/// per-panel ones). A SackPanel gets those keys because MouseEnterCallback calls `this.Select()`,
	/// so the panel under the pointer holds focus — here that panel is <see cref="_focusSack"/> and
	/// the split is by which target a key needs, not by which control is focused.
	///
	/// Everything is gated on the caret not being in a text box: the original's panels never see
	/// keystrokes typed into the highlight/search field, and without this guard typing "c" or "1"
	/// into the filter would copy and move items instead.
	/// </summary>
	protected override void OnKeyDown(global::Avalonia.Input.KeyEventArgs e)
	{
		if (FocusManager?.GetFocusedElement() is TextBox)
		{
			base.OnKeyDown(e);
			return;
		}

		var mods = e.KeyModifiers;
		bool ctrl = mods == global::Avalonia.Input.KeyModifiers.Control;
		bool alt = mods == global::Avalonia.Input.KeyModifiers.Alt;
		bool none = mods == global::Avalonia.Input.KeyModifiers.None;

		// --- global (MainForm.MainFormKeyDown) --------------------------------------------------
		if (ctrl && e.Key == global::Avalonia.Input.Key.C) { HandleClipboardExport(); e.Handled = true; }
		else if (ctrl && e.Key == global::Avalonia.Input.Key.V) { _ = HandleClipboardImportAsync(); e.Handled = true; }
		else if (ctrl && e.Key == global::Avalonia.Input.Key.F) { _ = OpenSearchDialog(); e.Handled = true; }
		// Ctrl +/- steps the scale by 0.1 and Ctrl+Home returns to 1 (ResizeFormCallback). Both the
		// main row and the numpad keys, as the original takes Oemplus/OemMinus and Add/Subtract.
		else if (ctrl && (e.Key == global::Avalonia.Input.Key.OemPlus || e.Key == global::Avalonia.Input.Key.Add))
		{ UIScale.ApplyDelta(0.1F); e.Handled = true; }
		else if (ctrl && (e.Key == global::Avalonia.Input.Key.OemMinus || e.Key == global::Avalonia.Input.Key.Subtract))
		{ UIScale.ApplyDelta(-0.1F); e.Handled = true; }
		else if (ctrl && e.Key == global::Avalonia.Input.Key.Home)
		{ UIScale.ApplyDelta(1.0F); e.Handled = true; }

		// --- per-panel (SackPanel.KeyDownCallback) ----------------------------------------------
		else if (ctrl && e.Key == global::Avalonia.Input.Key.A) { SelectAllInFocusedSack(false); e.Handled = true; }
		else if (ctrl && e.Key == global::Avalonia.Input.Key.S) { SelectAllInFocusedSack(true); e.Handled = true; }
		else if (ctrl && e.Key == global::Avalonia.Input.Key.D) { ClearAllSelections(); e.Handled = true; }
		else if (alt && e.Key == global::Avalonia.Input.Key.W) { MoveSelection(0, -1); e.Handled = true; }
		else if (alt && e.Key == global::Avalonia.Input.Key.A) { MoveSelection(-1, 0); e.Handled = true; }
		else if (alt && e.Key == global::Avalonia.Input.Key.S) { MoveSelection(0, 1); e.Handled = true; }
		else if (alt && e.Key == global::Avalonia.Input.Key.D) { MoveSelection(1, 0); e.Handled = true; }
		else if (none && e.Key == global::Avalonia.Input.Key.F5) { RefreshBoards(); e.Handled = true; }

		// Quick move: arrows send to a panel, digits send to a vault bag (QuickMovePanel/QuickMoveSack).
		else if (none && e.Key == global::Avalonia.Input.Key.Right) { QuickMoveToPanel(ContainerKind.PlayerMain); e.Handled = true; }
		else if (none && e.Key == global::Avalonia.Input.Key.Left) { QuickMoveToPanel(ContainerKind.VaultBag); e.Handled = true; }
		else if (none && e.Key == global::Avalonia.Input.Key.Down) { QuickMoveToPanel(ContainerKind.Stash); e.Handled = true; }

		// --- per-panel (SackPanel.KeyPressCallback) ---------------------------------------------
		else if (none && e.Key == global::Avalonia.Input.Key.Escape)
		{
			// Only the drag cancel; the original gates it on DragInfo.CanBeCanceled too.
			if (_dragging && _canCancel) { CancelDrag(); e.Handled = true; }
		}
		else if (none && e.Key == global::Avalonia.Input.Key.C) { TryCopyHoveredItem(); e.Handled = true; }
		else if (none && e.Key == global::Avalonia.Input.Key.D) { TryDuplicateHoveredItem(); e.Handled = true; }
		else if (none && e.Key == global::Avalonia.Input.Key.Back) { TryDeleteHoveredItem(); e.Handled = true; }

		// The digit keys — 1-9/0/+/- send the item to vault bag 1-12.
		//
		// THIS IS A BUG FIX, not an invention. The original wires the keys up and computes the bag
		// number (SackPanel.cs:1543-1568, with a keyOffset table that maps exactly these twelve keys),
		// but the move never happens: QuickMoveSack ends in
		//     QuickMovePanel(this.AutoMoveLocation, sackNumber)          // SackManagement.cs:218
		// and QuickMovePanel only sets a destination when the location differs from the panel's own
		//     if (location != AutoMoveLocation) destination = location;  // else stays NotSet
		//     if (... || destination == AutoMoveLocation.NotSet) return; // SackManagement.cs:240-249
		// Since the location passed IS the panel's own, destination never leaves NotSet and the method
		// always returns having moved nothing. So the feature is fully intended and fully dead. We do
		// what its own keyOffset table says it meant to do.
		else if (none && QuickMoveDigit(e.Key) is int bag) { QuickMoveToBag(bag); e.Handled = true; }

		base.OnKeyDown(e);
	}

	/// <summary>
	/// The digit row of SackPanel.KeyDownCallback (SackPanel.cs:1543-1568). The original's keyOffset
	/// table subtracts 49 from the digits (so 1..9 are bags 1..9), 39 from D0 (bag 10), and 176/179
	/// from OemPlus/OemMinus (bags 11 and 12) — twelve keys for the vault's twelve bags. Returns the
	/// ZERO-BASED bag index, or null when the key is not one of them.
	/// </summary>
	private static int? QuickMoveDigit(global::Avalonia.Input.Key key) => key switch
	{
		>= global::Avalonia.Input.Key.D1 and <= global::Avalonia.Input.Key.D9
			=> key - global::Avalonia.Input.Key.D1,
		global::Avalonia.Input.Key.D0 => 9,
		global::Avalonia.Input.Key.OemPlus => 10,
		global::Avalonia.Input.Key.OemMinus => 11,
		_ => null,
	};

	/// <summary>
	/// Send the selection (or the item under the pointer) to vault bag <paramref name="bagIndex"/> —
	/// the move the original's digit keys compute but never perform. Same rules as every other
	/// auto-move here: big items first so the large ones still find room, anything that does not fit
	/// stays where it is, and a move into the bag the item is already in is not a move.
	/// </summary>
	private void QuickMoveToBag(int bagIndex)
	{
		if (_svc is null || _dragging || _focusSack?.Container is null || _rightVaultName is null) return;

		var vault = _svc.GetLoadedVault(_rightVaultName);
		if (vault is null || bagIndex >= vault.NumberOfSacks) return;

		var target = vault.GetSack(bagIndex);
		var source = _focusSack.Container;
		if (target is null || ReferenceEquals(target, source.Sack)) return;

		if (_svc.Settings.PlayerReadonly == true
			&& (source.Kind == ContainerKind.PlayerMain || source.Kind == ContainerKind.PlayerBag)) return;

		var moving = (_focusSack.SelectedItems is { Count: > 0 } sel
				? sel.ToList()
				: _hoverItem is not null && ReferenceEquals(_hoverSack, _focusSack)
					? new List<Item> { _hoverItem }
					: new List<Item>())
			.OrderByDescending(i => ((Math.Max(1, i.Height) * 3 + Math.Max(1, i.Width)) * 100) + (int)i.ItemGroup)
			.ToList();
		if (moving.Count == 0) return;

		int moved = moving.Count(i => MoveAndRegister(i, source.Sack, target, VaultCols, VaultRows));

		_focusSack.ClearSelection();
		ReloadRightBoard(bagIndex);
		ClearHover();

		int left = moving.Count - moved;
		_status.Text = left == 0
			? $"{moved} item(s) moved to bag {bagIndex + 1}."
			: $"{moved} item(s) moved to bag {bagIndex + 1}; {left} did not fit and stayed.";
	}

	/// <summary>Ctrl+A / Ctrl+S — SelectAllItems / SelectAllHighlightedItems on the panel under the pointer.</summary>
	private void SelectAllInFocusedSack(bool highlightedOnly)
	{
		if (_focusSack is null) return;

		// The original's panels each hold their own selection, but only one panel is ever acted on;
		// clearing the others keeps "the selection" unambiguous for the operations that follow.
		foreach (var s in AllSacks()) if (!ReferenceEquals(s, _focusSack)) s.ClearSelection();

		if (highlightedOnly) _focusSack.SelectAllHighlighted();
		else _focusSack.SelectAll();

		_status.Text = $"{_focusSack.SelectedItems?.Count ?? 0} item(s) selected.";
	}

	/// <summary>Ctrl+D — OnClearAllItemsSelected.</summary>
	private void ClearAllSelections()
	{
		foreach (var s in AllSacks()) s.ClearSelection();
		_status.Text = "Selection cleared.";
	}

	/// <summary>Alt+W/A/S/D — MoveSelectedItemsInSack on the panel under the pointer.</summary>
	private void MoveSelection(int dx, int dy)
	{
		// "Make sure we are not holding an item" (Selection.cs:100).
		if (_dragging || _focusSack is null) return;
		if (_focusSack.MoveSelectionBy(dx, dy)) _tip.IsVisible = false;
	}

	/// <summary>
	/// Left / Right / Down — the working half of the original's quick move (QuickMovePanel with a
	/// location that differs from the panel's own): send the selection, or the item under the
	/// pointer, to the vault / the player / the stash. The original orders a multi-item move
	/// big-items-first (<c>((h*3+w)*100)+ItemGroup</c> descending) so the large ones still find room,
	/// and an item that does not fit stays where it is instead of being dropped.
	/// </summary>
	private void QuickMoveToPanel(ContainerKind kind)
	{
		if (_svc is null || _dragging || _focusSack?.Container is null) return;

		var source = _focusSack.Container;

		// SackManagement.cs:244-248: while the second vault is up, "to the player" means "to the
		// second vault", and "to the stash" is refused — neither of those boards is on screen.
		if (_secondVaultShown)
		{
			if (kind == ContainerKind.Stash) return;
			if (kind == ContainerKind.PlayerMain)
			{
				var second = _second.Panel?.Container;
				if (second?.Sack is null || ReferenceEquals(second.Sack, source.Sack)) return;
				QuickMoveTo(source, second);
				return;
			}
		}

		var destination = kind switch
		{
			ContainerKind.PlayerMain => _left.Sacks.Select(sp => sp.Container)
				.FirstOrDefault(c => c?.Kind == ContainerKind.PlayerMain && c.Sack is not null),
			ContainerKind.Stash => _stash.Sacks.Select(sp => sp.Container)
				.FirstOrDefault(c => c?.Kind == ContainerKind.Stash && c.Sack is not null),
			_ => _right.Panel?.Container,
		};

		// "if (location != AutoMoveLocation)" — a move into the panel the item is already in is not a move.
		if (destination?.Sack is null || ReferenceEquals(destination.Sack, source.Sack)) return;

		QuickMoveTo(source, destination);
	}

	/// <summary>
	/// Which equipment slot an item belongs in, by the same type flags the slot check uses
	/// (EquipmentPanel.CheckItemType) — so a refusal can name it instead of only saying "not here".
	/// Null for anything that is not equipment at all.
	/// </summary>
	private static string SlotHomeOf(Item item) => item switch
	{
		null => null,
		{ IsHelm: true } => "head",
		{ IsAmulet: true } => "neck",
		{ IsTorsoArmor: true } => "torso",
		{ IsGreave: true } => "legs",
		{ IsBracer: true } => "arms",
		{ IsRing: true } => "ring",
		{ IsArtifact: true } => "artifact",
		{ IsWeaponShield: true } => "weapon or shield",
		_ => null,
	};

	/// <summary>
	/// One auto-move, plus the bookkeeping the original does at the end of its own
	/// (MainForm.Panel.cs:381 UpdateItemLocation): an item that has changed container has to say so,
	/// or the search keeps reporting where it used to be.
	/// </summary>
	private bool MoveAndRegister(Item item, SackCollection from, SackCollection to, int cols, int rows)
	{
		if (!_svc.ItemEdit.MoveItemTo(item, from, to, cols, rows)) return false;
		RegisterPlaced(item, to);
		return true;
	}

	/// <summary>The move itself, once the quick-move destination is settled.</summary>
	private void QuickMoveTo(Container source, Container destination)
	{
		// PlayerReadonly: the original refuses to take items off a read-only character.
		if (_svc.Settings.PlayerReadonly == true
			&& (source.Kind == ContainerKind.PlayerMain || source.Kind == ContainerKind.PlayerBag)) return;

		var moving = (_focusSack.SelectedItems is { Count: > 0 } sel
				? sel.ToList()
				: _hoverItem is not null && ReferenceEquals(_hoverSack, _focusSack)
					? new List<Item> { _hoverItem }
					: new List<Item>())
			.OrderByDescending(i => ((Math.Max(1, i.Height) * 3 + Math.Max(1, i.Width)) * 100) + (int)i.ItemGroup)
			.ToList();
		if (moving.Count == 0) return;

		int moved = moving.Count(i => MoveAndRegister(i, source.Sack, destination.Sack, destination.Columns, destination.Rows));

		_focusSack.ClearSelection();
		if (_rightVaultName is not null) _right.Load(_svc.LoadVault(_rightVaultName));
		RefreshBoards();
		ClearHover();

		int left = moving.Count - moved;
		_status.Text = left == 0
			? $"{moved} item(s) moved."
			: $"{moved} item(s) moved; {left} did not fit and stayed.";
	}

	/// <summary>
	/// Port of the 'd' shortcut in SackPanel.OnKeyPress (SackPanel.cs:1634): with AllowItemCopy on,
	/// D over an item puts a duplicate in the hand — and unlike the 'c' copy this one duplicates with
	/// <c>keepItemSeed: true</c>, so it is a bit-identical twin rather than a fresh roll.
	/// </summary>
	private void TryDuplicateHoveredItem()
	{
		if (_dragging || _svc is null || !_svc.Settings.AllowItemCopy) return;
		if (_hoverItem is null || _hoverSack?.Container is null) return;

		var copy = _hoverItem.Duplicate(true);
		if (copy is null) return;

		StartDrag(_hoverSack, copy, SackPanelControl.CellSize / 2.0, SackPanelControl.CellSize / 2.0, canCancel: false);
		_status.Text = $"Duplicated “{_svc.GetFriendlyNames(copy).FullName}” — click to place it.";
	}

	/// <summary>
	/// Port of the Backspace branch in SackPanel.OnKeyPress (SackPanel.cs:1622): delete the item under
	/// the pointer. It routes through the same DeleteItem the context menu uses — which means it asks
	/// first, exactly as the original's `DeleteItem(focusedItem, suppressMessage: false)` does.
	/// </summary>
	private void TryDeleteHoveredItem()
	{
		if (_dragging || _svc is null) return;
		if (_hoverItem is null || _hoverSack?.Container?.Sack is null) return;

		_ = DeleteItems(_hoverSack, _hoverSack.Container.Sack, new List<Item> { _hoverItem });
	}

	/// <summary>
	/// The original's confirm-before-destroy shape, in one place: ask, unless
	/// USettings.SuppressWarnings is on, and only then do the thing. Every destructive operation in
	/// the original is wrapped this way (SackPanel.DeleteItem, the relic removal in
	/// ContextMenuItemClicked, VaultPanel's empty-bag), and the SuppressWarnings gate is the setting
	/// that lets a user who knows what they are doing turn all of them off at once.
	/// </summary>
	private async System.Threading.Tasks.Task ConfirmThen(string title, string message, Action action)
	{
		if (_svc?.Settings.SuppressWarnings != true && !await MessageDialog.ShowYesNo(this, title, message))
			return;
		action();
	}

	/// <summary>
	/// Port of SackPanel.DeleteItem (ContextMenuHandlers.cs:28) and the multi-item branch of
	/// ContextMenuItemClicked (:527-548). Deleting an item is PERMANENT — it is not a move to a bin —
	/// so the original asks first, with a different prompt for one item and for a selection, and skips
	/// the question only when USettings.SuppressWarnings is on. Without this the port silently
	/// destroyed items on a misclick.
	/// </summary>
	private async System.Threading.Tasks.Task DeleteItems(SackPanelControl sack, SackCollection sackCollection, List<Item> targets)
	{
		if (_svc is null || sackCollection is null || targets is null || targets.Count == 0) return;

		bool many = targets.Count > 1;
		if (_svc.Settings.SuppressWarnings != true)
		{
			bool ok = await MessageDialog.ShowYesNo(this,
				many ? TQRes.SackPanelDeleteMulti : TQRes.SackPanelDelete,
				many ? TQRes.SackPanelDeleteMultiMsg : TQRes.SackPanelDeleteMsg);
			if (!ok) return;
		}

		foreach (var target in targets)
		{
			sackCollection.RemoveItem(target);
			// DeleteItem also drops the item from the search index (ContextMenuHandlers.cs:43);
			// otherwise the advanced search keeps offering something that no longer exists.
			_svc.UnregisterItem(target);
		}

		sackCollection.IsModified = true;
		sack?.ClearSelection();
		ClearHover();
		RefreshBoards();
		_status.Text = many ? $"{targets.Count} items deleted." : "Item deleted.";
	}

	/// <summary>
	/// Ctrl+C — port of MainForm.HandleClipboardExport (MainForm.Clipboard.cs:13). Serializes the
	/// active panel's selection through the same IItemExchangeService the Share Item entry uses: one
	/// item goes through SerializeItem, several through SerializeItems.
	/// </summary>
	private void HandleClipboardExport()
	{
		if (_svc is null) return;

		// GetActivePanelSelectedItems: the first panel with a live selection.
		var selected = AllSacks().Select(s => s.SelectedItems).FirstOrDefault(sel => sel is { Count: > 0 });
		if (selected is null || selected.Count == 0) return;

		try
		{
			var json = selected.Count == 1
				? _svc.Exchange.SerializeItem(selected.First())
				: _svc.Exchange.SerializeItems(selected);
			_ = SetClipboardText(json);
			_status.Text = $"{selected.Count} item(s) copied to the clipboard.";
		}
		catch (Exception ex)
		{
			_status.Text = $"Export failed: {ex.Message}";
		}
	}

	/// <summary>
	/// Ctrl+V — port of MainForm.HandleClipboardImportAsync (MainForm.Clipboard.cs:38). A PasteBin URL
	/// on the clipboard is fetched first (IsPasteBinUrl / ImportFromPasteBinAsync), anything else is
	/// treated as the JSON itself; the items land in the vault currently on the board.
	/// </summary>
	private async System.Threading.Tasks.Task HandleClipboardImportAsync()
	{
		if (_svc is null || Clipboard is null) return;

		var vault = CurrentVaultOrWarn();
		if (vault is null) return;

		try
		{
			// Avalonia 12 clipboard read: the transfer object is owned by the caller and must be disposed.
			using var transfer = await Clipboard.TryGetDataAsync();
			var text = transfer is null ? null : await transfer.TryGetTextAsync();
			if (string.IsNullOrWhiteSpace(text)) return;

			var json = _svc.Exchange.IsPasteBinUrl(text.Trim())
				? await _svc.Exchange.ImportFromPasteBinAsync(text.Trim())
				: text;

			var result = _svc.Exchange.ImportFromJson(json);
			if (result is null || !result.Success)
			{
				_status.Text = result?.ErrorMessage ?? "Invalid clipboard data.";
				return;
			}

			await ApplyVaultImport(vault, result, "Imported from the clipboard.");
		}
		catch (Exception ex)
		{
			_status.Text = $"Import failed: {ex.Message}";
		}
	}

	/// <summary>
	/// Port of MainForm.DoCloseStuff: refuse to close while an item is held, otherwise save every
	/// modified file (SaveAllModifiedFiles) on the way out. This is how the default-settings
	/// original persists changes — its toolbar has no Save button (EnableHotReload=false).
	/// </summary>
	protected override void OnClosing(WindowClosingEventArgs e)
	{
		if (_dragging)
		{
			// Resources.MainFormHoldingItem
			_status.Text = "You are currently holding an item. Please place the item in a sack or drop it before exiting.";
			e.Cancel = true;
		}
		else if (_svc is not null)
		{
			RememberLastOpened();
			SaveChanges();
		}

		base.OnClosing(e);
	}

	private void SaveChanges()
	{
		// Refuse to save while an item hangs in the hand (same spirit as the autosort guard).
		if (_dragging)
		{
			_status.Text = "You are currently holding an item. Please place the item down somewhere before saving.";
			return;
		}

		// Everything modified, not just what the two boards happen to be showing — see SaveAll.
		// Each file is backed up before it is overwritten.
		var (vaults, charFiles, sysFiles) = _svc.SaveAll();

		var parts = new List<string>();
		if (vaults > 0) parts.Add($"{vaults} vault{(vaults == 1 ? "" : "s")}");
		if (charFiles > 0) parts.Add("character (backup created)");
		if (sysFiles > 0) parts.Add($"{sysFiles} stash{(sysFiles == 1 ? "" : "es")} (backup created)");
		_status.Text = parts.Count > 0
			? $"Saved {string.Join(" and ", parts)} to disk."
			: "Nothing to save.";
	}

	#region Pointer wiring (tooltip + drag & drop)

	/// <summary>Every item grid across the boards (vault sack + player main/bag sacks + stash grid).</summary>
	private IEnumerable<SackPanelControl> AllSacks()
	{
		foreach (var s in _left.Sacks) yield return s;
		foreach (var s in _right.Sacks) yield return s;
		foreach (var s in _stash.Sacks) yield return s;
		foreach (var s in _second.Sacks) yield return s;
	}

	private void WireSack(SackPanelControl sack)
	{
		sack.PointerMoved += (_, e) => OnPointerMoved(sack, e);
		sack.PointerPressed += (_, e) => OnPointerPressed(sack, e);
		sack.PointerReleased += (_, e) => OnPointerReleased(sack, e);
		// MouseEnterCallback/MouseLeaveCallback: the panel under the pointer is the one the keys act on.
		sack.PointerEntered += (_, _) => _focusSack = sack;
		sack.PointerExited += (_, _) =>
		{
			if (ReferenceEquals(_focusSack, sack)) _focusSack = null;
			if (!_dragging) ClearHover();
		};
	}



	/// <summary>
	/// The vault bag-tab context menu — port of VaultPanel.BagButtonClick's right-button branch
	/// (VaultPanel.cs:538-635). Same order and the same gating: Move always, Copy only with
	/// AllowItemCopy and only when the bag has something in it, Empty likewise, then the per-bag
	/// tooltip switches, then the CSV export pair.
	///
	/// The operations are the reused ones — PlayerCollection.MoveSack / CopySack and
	/// SackCollection.EmptySack — not reimplemented here.
	///
	/// Merge Bag pours every item of this bag into another through <see cref="ItemEditLogic.MergeSack"/>,
	/// which keeps the original's big-items-first ordering (SackPanel.MergeSack) and its
	/// FindOpenCells placement; anything that does not fit stays where it is.
	/// </summary>
	private void ShowBagMenu(global::Avalonia.Controls.Control anchor, int bagIndex)
	{
		if (_svc is null || _rightVaultName is null) return;
		var vault = _svc.GetLoadedVault(_rightVaultName);
		if (vault is null) return;

		var sack = vault.GetSack(bagIndex);
		var items = new List<object>();

		// Move Bag → every other bag index.
		items.Add(BagTargets(TQRes.PlayerPanelMenuMove, bagIndex, vault.NumberOfSacks, dest =>
		{
			if (!vault.MoveSack(bagIndex, dest)) return;
			ReloadRightBoard(dest);
			_status.Text = $"Bag {bagIndex + 1} moved to slot {dest + 1}.";
		}));

		bool hasItems = sack is not null && !sack.IsEmpty;

		if (hasItems && _svc.Settings.AllowItemCopy)
		{
			items.Add(BagTargets(TQRes.PlayerPanelMenuCopy, bagIndex, vault.NumberOfSacks, dest =>
			{
				// The original asks before overwriting a bag that is not empty, unless warnings are
				// suppressed (VaultPanel.cs:1162-1173).
				var target = vault.GetSack(dest);
				if (target is not null && !target.IsEmpty && !_svc.Settings.SuppressWarnings)
				{
					_ = ConfirmBagOverwrite(vault, bagIndex, dest);
					return;
				}
				if (!vault.CopySack(bagIndex, dest)) return;
				ReloadRightBoard(dest);
				_status.Text = $"Bag {bagIndex + 1} copied to slot {dest + 1}.";
			}));
		}

		if (hasItems)
		{
			// Merge Bag — every item of this bag poured into another, big ones first, each landing
			// where FindOpenCells says it fits; anything that does not fit stays put.
			items.Add(BagTargets(TQRes.PlayerPanelMenuMerge, bagIndex, vault.NumberOfSacks, dest =>
			{
				var target = vault.GetSack(dest);
				var (moved, leftBehind) = _svc.ItemEdit.MergeSack(sack, target, VaultCols, VaultRows);
				// Everything that landed has a new home; re-stamp the whole target so the search
				// reports the bag they are in now (MainForm.Panel.cs:381).
				if (moved > 0 && target is not null)
					foreach (var it in target) RegisterPlaced(it, target);
				ReloadRightBoard(dest);
				_status.Text = leftBehind == 0
					? $"{moved} item(s) merged into bag {dest + 1}."
					: $"{moved} item(s) merged into bag {dest + 1}; {leftBehind} did not fit and stayed.";
			}));
		}

		if (hasItems)
		{
			items.Add(new Separator());
			var empty = new MenuItem { Header = TQRes.PlayerPanelMenuEmpty };
			// VaultPanel.cs:1062 asks before wiping a bag, under the same SuppressWarnings gate.
			empty.Click += (_, _) => _ = ConfirmThen(TQRes.PlayerPanelEmpty, TQRes.PlayerPanelEmptyMsg, () =>
			{
				sack.EmptySack();
				sack.IsModified = true;
				ReloadRightBoard(bagIndex);
				_status.Text = $"Bag {bagIndex + 1} emptied.";
			});
			items.Add(empty);
		}

		// Per-bag tooltip switches, stored on the vault itself as the original stores them.
		items.Add(new Separator());
		bool off = vault.DisabledTooltipBagId.Contains(bagIndex);
		var toggle = new MenuItem
		{
			Header = off ? TQRes.PlayerPanelMenuEnableTooltip : TQRes.PlayerPanelMenuDisableTooltip,
		};
		toggle.Click += (_, _) =>
		{
			if (off) vault.DisabledTooltipBagId.Remove(bagIndex);
			else vault.DisabledTooltipBagId.Add(bagIndex);
		};
		items.Add(toggle);

		if (vault.DisabledTooltipBagId.Count < vault.NumberOfSacks)
		{
			var offAll = new MenuItem { Header = TQRes.PlayerPanelMenuDisableAllTooltip };
			offAll.Click += (_, _) =>
			{
				vault.DisabledTooltipBagId.Clear();
				for (int i = 0; i < vault.NumberOfSacks; i++) vault.DisabledTooltipBagId.Add(i);
			};
			items.Add(offAll);
		}

		if (vault.DisabledTooltipBagId.Any())
		{
			var onAll = new MenuItem { Header = TQRes.PlayerPanelMenuEnableAllTooltip };
			onAll.Click += (_, _) => vault.DisabledTooltipBagId.Clear();
			items.Add(onAll);
		}

		// Bag tab appearance — the original's BagButtonSettings, opened from this same menu.
		items.Add(new Separator());
		var appearance = new MenuItem { Header = "Tab settings..." };
		appearance.Click += (_, _) => _ = EditBagAppearance(sack, bagIndex);
		items.Add(appearance);

		// Copy / Paste the tab's icon config between bags (the original's Copy Icon / Paste Icon).
		var copyIcon = new MenuItem { Header = TQRes.PlayerPanelCopyIcon };
		copyIcon.Click += (_, _) => { _svc.CopyBagIcon(_rightVaultName, bagIndex); _status.Text = "Tab icon copied."; };
		items.Add(copyIcon);
		if (_svc.HasCopiedBagIcon)
		{
			var pasteIcon = new MenuItem { Header = TQRes.PlayerPanelPasteIcon };
			pasteIcon.Click += (_, _) =>
			{
				if (_svc.PasteBagIcon(_rightVaultName, bagIndex)) { _right.RefreshTabAppearance(); _status.Text = "Tab icon pasted."; }
			};
			items.Add(pasteIcon);
		}

		// Export / import this bag as JSON (the original's Export Tab / Import Tab from file).
		items.Add(new Separator());
		var exportTab = new MenuItem { Header = TQRes.PlayerPanelMenuExportTab };
		var etClip = new MenuItem { Header = TQRes.PlayerPanelMenuExportTabClipboard };
		etClip.Click += (_, _) => _ = ExportCsvToClipboard(_svc.ExportTabJson(_rightVaultName, bagIndex));
		var etFile = new MenuItem { Header = TQRes.PlayerPanelMenuExportTabFile };
		etFile.Click += (_, _) => _ = ExportTabToFile(bagIndex);
		var etPaste = new MenuItem
		{
			Header = TQRes.PlayerPanelMenuExportTabPasteBin,
			IsEnabled = _svc?.Exchange?.HasPasteBinApiKey == true,
		};
		etPaste.Click += (_, _) => _ = ExportTabToPasteBin(bagIndex);
		exportTab.ItemsSource = new List<object> { etClip, etFile, etPaste };
		items.Add(exportTab);

		var importTab = new MenuItem { Header = TQRes.PlayerPanelMenuImportTabFile };
		importTab.Click += (_, _) => _ = ImportTabFromFile(bagIndex);
		items.Add(importTab);

		// Export to CSV: this bag, or the whole vault.
		items.Add(new Separator());
		var csvBag = new MenuItem { Header = TQRes.ExportBagCSVToClipboard };
		csvBag.Click += (_, _) => _ = ExportCsvToClipboard(_svc.ExportBagCsv(_rightVaultName, bagIndex));
		var csvVault = new MenuItem { Header = TQRes.ExportVaultCSVToClipboard };
		csvVault.Click += (_, _) => _ = ExportCsvToClipboard(_svc.ExportVaultCsv(_rightVaultName));
		items.Add(new MenuItem { Header = TQRes.ExportToCSV, ItemsSource = new List<object> { csvBag, csvVault } });

		new MenuFlyout { ItemsSource = items }.ShowAt(anchor, showAtPointer: true);
	}

	private async System.Threading.Tasks.Task ChangeItemSeed(Item item, SackCollection sack)
	{
		if (!await ItemSeedDialog.Edit(this, item)) return;
		if (sack is not null) sack.IsModified = true;
		_svc.RefreshItem(item);
		RefreshBoards();
		_status.Text = $"Item seed set to {item.Seed}.";
	}

	// The vault grid is 18x20 (VaultPanel), which is what FindOpenCells needs to know.
	private const int VaultCols = 18, VaultRows = 20;

	/// <summary>
	/// Bag tab appearance. The configuration lives on the SACK (BagButtonIconInfo) and is written
	/// into the vault file, so a customised tab travels with the vault — which is why the vault is
	/// marked modified here rather than any global setting being touched.
	/// </summary>
	private async System.Threading.Tasks.Task EditBagAppearance(SackCollection sack, int bagIndex)
	{
		if (sack is null) return;

		var icons = _svc.IconCatalogue();
		if (icons.Count == 0)
		{
			_status.Text = "No icons could be read from the game files.";
			return;
		}

		var chosen = await BagButtonSettingsDialog.Edit(this, sack.BagButtonIconInfo, icons,
			id => _svc.LoadUiTexture(id?.Raw));
		if (chosen is null) return;   // cancelled

		sack.BagButtonIconInfo = chosen.DisplayMode == TQVaultAE.Domain.Entities.BagButtonDisplayMode.Default
			? null                     // back to default = no configuration stored
			: chosen;
		sack.IsModified = true;
		_right.RefreshTabAppearance();
		_status.Text = $"Bag {bagIndex + 1} appearance updated.";
	}

	/// <summary>A submenu of every OTHER bag slot, as the original's AddSubMenu builds.</summary>
	private MenuItem BagTargets(string header, int current, int count, Action<int> pick)
	{
		var entries = new List<object>();
		for (int i = 0; i < count; i++)
		{
			if (i == current) continue;
			int dest = i;
			var entry = new MenuItem { Header = $"Bag {dest + 1}" };
			entry.Click += (_, _) => pick(dest);
			entries.Add(entry);
		}
		return new MenuItem { Header = header, ItemsSource = entries };
	}

	private async System.Threading.Tasks.Task ConfirmBagOverwrite(TQVaultAE.Application.PlayerCollection vault, int from, int to)
	{
		// Resources.PlayerOverwriteSackMsg / PlayerOverwriteSack — the original's own wording.
		if (!await MessageDialog.ShowYesNo(this, TQRes.PlayerOverwriteSack, TQRes.PlayerOverwriteSackMsg)) return;
		if (!vault.CopySack(from, to)) return;
		ReloadRightBoard(to);
		_status.Text = $"Bag {from + 1} copied to slot {to + 1}.";
	}

	/// <summary>Share one item to PasteBin — the reused ExportToPasteBinAsync, URL to clipboard.</summary>
	private async System.Threading.Tasks.Task ShareItemToPasteBin(TQVaultAE.Domain.Entities.Item item)
	{
		try
		{
			var json = _svc.Exchange.SerializeItem(item);
			var url = await _svc.Exchange.ExportToPasteBinAsync(json, "item");
			await SetClipboardText(url);
			_status.Text = $"Item shared to PasteBin: {url} (URL copied).";
		}
		catch (Exception ex) { _status.Text = $"PasteBin share failed: {ex.Message}"; }
	}

	/// <summary>Share a bag to PasteBin — ExportToPasteBinAsync, URL to clipboard.</summary>
	private async System.Threading.Tasks.Task ExportTabToPasteBin(int bagIndex)
	{
		try
		{
			var json = _svc.ExportTabJson(_rightVaultName, bagIndex);
			if (string.IsNullOrEmpty(json)) { _status.Text = "Nothing to export."; return; }
			var url = await _svc.Exchange.ExportToPasteBinAsync(json, $"bag{bagIndex + 1}");
			await SetClipboardText(url);
			_status.Text = $"Bag {bagIndex + 1} shared to PasteBin: {url} (URL copied).";
		}
		catch (Exception ex) { _status.Text = $"PasteBin share failed: {ex.Message}"; }
	}

	/// <summary>Write a bag's JSON to a file the user picks (Export Tab → file).</summary>
	private async System.Threading.Tasks.Task ExportTabToFile(int bagIndex)
	{
		var json = _svc.ExportTabJson(_rightVaultName, bagIndex);
		if (string.IsNullOrEmpty(json)) { _status.Text = "Nothing to export."; return; }
		var top = global::Avalonia.Controls.TopLevel.GetTopLevel(this);
		var file = await top.StorageProvider.SaveFilePickerAsync(new global::Avalonia.Platform.Storage.FilePickerSaveOptions
		{ Title = "Export tab to file", SuggestedFileName = $"bag{bagIndex + 1}.json" });
		if (file is null) return;
		await using var stream = await file.OpenWriteAsync();
		await using var writer = new System.IO.StreamWriter(stream);
		await writer.WriteAsync(json);
		_status.Text = $"Bag {bagIndex + 1} exported to {file.Name}.";
	}

	/// <summary>Import a bag's JSON from a file the user picks (Import Tab from file).</summary>
	private async System.Threading.Tasks.Task ImportTabFromFile(int bagIndex)
	{
		var top = global::Avalonia.Controls.TopLevel.GetTopLevel(this);
		var files = await top.StorageProvider.OpenFilePickerAsync(new global::Avalonia.Platform.Storage.FilePickerOpenOptions
		{ Title = "Import tab from file", AllowMultiple = false });
		if (files is null || files.Count == 0) return;
		await using var stream = await files[0].OpenReadAsync();
		using var reader = new System.IO.StreamReader(stream);
		var json = await reader.ReadToEndAsync();
		int placed = _svc.ImportTabInto(_rightVaultName, bagIndex, json);
		ReloadRightBoard(bagIndex);
		_status.Text = placed > 0 ? $"Imported {placed} item(s) into bag {bagIndex + 1}." : "Nothing imported.";
	}

	private async System.Threading.Tasks.Task ExportCsvToClipboard(string csv)
	{
		if (string.IsNullOrEmpty(csv)) { _status.Text = "Nothing to export."; return; }
		await SetClipboardText(csv);
		_status.Text = string.Format(TQRes.CSVExportedToClipboardNotification, DateTime.Now);
	}

	/// <summary>Reload the vault board after a bag-level change and select the given bag.</summary>
	private void ReloadRightBoard(int selectBag)
	{
		_right.Load(_svc.LoadVault(_rightVaultName));
		_right.SelectTab(Math.Max(0, selectBag));
		RefreshBoards();
	}

	/// <summary>Repaint every grid and the paperdoll — what the original's Refresh() does here.</summary>
	private void RefreshBoards()
	{
		foreach (var s in AllSacks()) s.InvalidateVisual();
		_stash.Equipment.InvalidateVisual();
	}

	/// <summary>
	/// The item context menu — port of SackPanel.MouseDownCallback's menu assembly
	/// (SackPanel.cs:1155-1230). Same gating, same order, same strings from the original's resources:
	/// Delete first, then the copy entries under AllowItemCopy, then the whole editing block under
	/// AllowItemEdit (relic removal, completion, artifact crafting, prefix, suffix, set pieces).
	///
	/// Not offered here, and deliberately so rather than faked: Split, Properties, the auto-move
	/// destinations and the per-item export entries. Each needs a dialog or a selection model this
	/// port does not have, and a menu entry that does nothing is worse than none.
	/// </summary>
	private void ShowItemContextMenu(SackPanelControl sack, Item item)
	{
		var sackCollection = sack.Container?.Sack;
		var edit = _svc.ItemEdit;
		var items = new List<object>();

		// The original gates this menu on isEquipmentReadOnly. Here that condition can never be
		// true: the paperdoll is a separate control (EquipmentPanel) with its own press handler,
		// which is where PlayerReadonly is enforced, and it does not route into this menu. Left as
		// a note rather than a condition that always evaluates false.

		{
			// With a selection, Delete applies to ALL of it — the original's menu operates on
			// selectedItems when there is one, and on the focused item otherwise.
			var selection = sack.SelectedItems;
			bool many = selection is { Count: > 1 };

			var delete = new MenuItem { Header = TQRes.SackPanelMenuDelete };
			delete.Click += (_, _) => _ = DeleteItems(sack, sackCollection,
				many ? selection.ToList() : new List<Item> { item });
			items.Add(delete);

			if (many)
			{
				var clear = new MenuItem { Header = TQRes.SackPanelMenuClear };
				clear.Click += (_, _) => { sack.ClearSelection(); _status.Text = "Selection cleared."; };
				items.Add(clear);
			}

			items.Add(new Separator());
		}

		if (_svc.Settings.AllowItemCopy)
		{
			// Duplicate(false) rerolls the seed, Duplicate(true) keeps it — the original's two
			// separate entries, not one.
			var copy = new MenuItem { Header = TQRes.SackPanelMenuCopy };
			copy.Click += (_, _) => PickUpNewItem(sack, item.Duplicate(false), "Copy in hand.");
			items.Add(copy);

			var dup = new MenuItem { Header = TQRes.SackPanelMenuDuplicate };
			dup.Click += (_, _) => PickUpNewItem(sack, item.Duplicate(true), "Duplicate in hand.");
			items.Add(dup);
		}

		// Split a stack — the original offers this for any stack of more than one (potions, scrolls,
		// incomplete relics). It needs no AllowItemEdit; it only moves quantity, not power.
		if (item.DoesStack && item.Number > 1)
		{
			var split = new MenuItem { Header = TQRes.SackPanelMenuSplit };
			split.Click += (_, _) => PickUpNewItem(sack, edit.Split(item, sackCollection), "Split — the rest is in hand.");
			items.Add(split);
		}

		// Share Item — the original's per-item export (clipboard / file / PasteBin), reusing the same
		// IItemExchangeService the vault export uses, on one item.
		{
			var share = new MenuItem { Header = TQRes.SackPanelMenuExportItem };
			var toClip = new MenuItem { Header = TQRes.SackPanelMenuExportClipboard };
			toClip.Click += (_, _) => _ = ShareItem(item, toFile: false);
			var toFile = new MenuItem { Header = TQRes.SackPanelMenuExportItemFile };
			toFile.Click += (_, _) => _ = ShareItem(item, toFile: true);
			var toPaste = new MenuItem
			{
				Header = TQRes.SackPanelMenuExportItemPasteBin,
				IsEnabled = _svc?.Exchange?.HasPasteBinApiKey == true,
			};
			toPaste.Click += (_, _) => _ = ShareItemToPasteBin(item);
			share.ItemsSource = new List<object> { toClip, toFile, toPaste };
			items.Add(share);
		}

		// Auto Move — the item half of the original's auto-move: send this item to another bag of
		// the same vault, where it lands in the first free space. Only offered on the vault board,
		// where there is more than one bag to move between; the drag&drop already covers everything
		// else. Trash is the Delete entry above.
		// Auto Move — the item half of the original's auto-move, from ANY panel. Destinations depend
		// on the source, exactly as the original excludes the panel the item is already in: other
		// bags of the vault (when in the vault), the Vault, the Player inventory, the Stash, and
		// Trash (a delete). Each lands where it fits (FindOpenCells).
		{
			var targets = new List<object>();
			var srcKind = sack.Container?.Kind;

			var playerBoard = _left.Sacks.Select(sp => sp.Container).FirstOrDefault(c => c?.Kind == ContainerKind.PlayerMain && c.Sack is not null);
			var stashBoard = _stash.Sacks.Select(sp => sp.Container).FirstOrDefault(c => c?.Kind == ContainerKind.Stash && c.Sack is not null);
			var vaultBoard = _right.Panel?.Container;

			void AddTarget(string header, Container dest, string doneMsg, string fullMsg)
			{
				if (dest?.Sack is null || ReferenceEquals(dest.Sack, sackCollection)) return;
				var entry = new MenuItem { Header = header };
				entry.Click += (_, _) =>
				{
					if (MoveAndRegister(item, sackCollection, dest.Sack, dest.Columns, dest.Rows))
					{ _right.Load(_svc.LoadVault(_rightVaultName)); RefreshBoards(); _status.Text = doneMsg; }
					else _status.Text = fullMsg;
				};
				targets.Add(entry);
			}

			// Other bags of the vault, when the item is in the vault.
			if (srcKind == ContainerKind.VaultBag && _rightVaultName is not null)
			{
				var vault = _svc.GetLoadedVault(_rightVaultName);
				for (int b = 0; b < (vault?.NumberOfSacks ?? 0); b++)
				{
					var target = vault.GetSack(b);
					if (target is null || ReferenceEquals(target, sackCollection)) continue;
					int idx = b;
					var entry = new MenuItem { Header = $"Bag {idx + 1}" };
					entry.Click += (_, _) =>
					{
						if (MoveAndRegister(item, sackCollection, target, VaultCols, VaultRows))
						{ ReloadRightBoard(idx); _status.Text = $"Moved to bag {idx + 1}."; }
						else _status.Text = $"Bag {idx + 1} has no room.";
					};
					targets.Add(entry);
				}
			}
			else
			{
				// From another panel: offer the Vault itself (its current bag).
				AddTarget(TQRes.SackPanelMenuVault, vaultBoard, "Moved to the vault.", "The vault bag has no room.");
			}

			// With the second vault up, the character and the stash are NOT on screen, and the
			// original swaps the destinations accordingly (GetStringFromAutoMove,
			// ContextMenuHandlers.cs:122-128: Vault2 appears, Player and Stash disappear;
			// QuickMovePanel refuses them outright, SackManagement.cs:244-248). Offering them here
			// would move an item into a board the user cannot see — the same class of defect as the
			// clicks that fell through into the hidden character.
			if (_secondVaultShown)
				AddTarget(TQRes.SackPanelMenuVault2, _second.Panel?.Container,
					"Moved to the second vault.", "The second vault bag has no room.");

			// Player, Stash, Trash — always, except the panel the item is already in.
			if (!_secondVaultShown && srcKind != ContainerKind.PlayerMain && srcKind != ContainerKind.PlayerBag)
				AddTarget(TQRes.SackPanelMenuPlayer, playerBoard, "Moved to the player.", "The player inventory has no room.");
			if (!_secondVaultShown && srcKind != ContainerKind.Stash)
				AddTarget(TQRes.SackPanelMenuStash, stashBoard, "Moved to the stash.", "The stash has no room.");

			var trash = new MenuItem { Header = TQRes.SackPanelMenuTrash };
			trash.Click += (_, _) =>
			{
				sackCollection?.RemoveItem(item);
				_svc.UnregisterItem(item);
				if (sackCollection is not null) sackCollection.IsModified = true;
				RefreshBoards();
				_status.Text = "Item trashed.";
			};
			targets.Add(trash);

			if (targets.Count > 0)
				items.Add(new MenuItem { Header = TQRes.SackPanelMenuMoveTo, ItemsSource = targets });
		}

		if (_svc.Settings.AllowItemEdit)
		{
			if (items.Count > 0) items.Add(new Separator());

			if (item.HasRelicOrCharmSlot1)
			{
				var rm = new MenuItem { Header = TQRes.SackPanelMenuRemoveRelic };
				rm.Click += (_, _) => _ = ConfirmThen(TQRes.SackPanelMenuRemoveRelic, TQRes.SackPanelRemoveRelicMsg,
					() => PickUpNewItem(sack, edit.RemoveRelic(item, sackCollection, 1), "Relic in hand."));
				items.Add(rm);
			}
			if (item.HasRelicOrCharmSlot2)
			{
				var rm2 = new MenuItem { Header = TQRes.SackPanelMenuRemoveRelic2 };
				rm2.Click += (_, _) => _ = ConfirmThen(TQRes.SackPanelMenuRemoveRelic, TQRes.SackPanelRemoveRelicMsg,
					() => PickUpNewItem(sack, edit.RemoveRelic(item, sackCollection, 2), "Relic in hand."));
				items.Add(rm2);
			}

			// Change Item Seed — the original offers the dialog and a "force" entry that rerolls
			// without asking (AddRegularItemEditMenuItems).
			var seed = new MenuItem { Header = TQRes.SackPanelMenuSeed };
			seed.Click += (_, _) => _ = ChangeItemSeed(item, sackCollection);
			items.Add(seed);

			var seedForce = new MenuItem { Header = TQRes.SackPanelMenuSeedForce };
			seedForce.Click += (_, _) =>
			{
				item.Seed = Item.GenerateSeed();
				item.IsModified = true;
				if (sackCollection is not null) sackCollection.IsModified = true;
				_svc.RefreshItem(item);
				RefreshBoards();
				_status.Text = $"New seed {item.Seed}.";
			};
			items.Add(seedForce);

			if (item.IsRelicOrCharm && !item.IsRelicComplete)
			{
				var complete = new MenuItem
				{
					Header = item.IsCharmOnly ? TQRes.SackPanelMenuCharm : TQRes.SackPanelMenuRelic,
				};
				complete.Click += (_, _) =>
				{
					edit.CompleteRelicOrCharm(item, sackCollection);
					RefreshBoards();
					_status.Text = "Completed, bonus rolled.";
				};
				items.Add(complete);
			}

			if (item.IsFormulae)
			{
				var craft = new MenuItem { Header = TQRes.SackPanelMenuFormulae };
				craft.Click += (_, _) => PickUpNewItem(sack, edit.CraftArtifact(item), "Artifact in hand.");
				items.Add(craft);
			}

			// Change Completion Bonus — for a completed relic/charm/artifact (BonusTableRelicOrArtifact),
			// and per socket for an item with relics in it (BonusTableSocketedRelic).
			var relicBonuses = edit.RelicArtifactBonuses(item);
			if (relicBonuses.Count > 0)
				items.Add(BonusSubmenu(TQRes.SackPanelMenuBonus, relicBonuses, item.RelicBonusId,
					id => { edit.SetRelicArtifactBonus(item, sackCollection, id); RefreshBoards(); }));

			var (sock1, sock2) = edit.SocketedBonuses(item);
			if (sock1.Count > 0)
				items.Add(BonusSubmenu($"{TQRes.SackPanelMenuBonus} 1", sock1, item.RelicBonusId,
					id => { edit.SetSocketedBonus(item, sackCollection, 1, id); RefreshBoards(); }));
			if (sock2.Count > 0)
				items.Add(BonusSubmenu($"{TQRes.SackPanelMenuBonus} 2", sock2, item.RelicBonus2Id,
					id => { edit.SetSocketedBonus(item, sackCollection, 2, id); RefreshBoards(); }));

			var (broken, prefixes, suffixes) = edit.AffixesFor(item);
			// Broken affixes are applied as a PREFIX, which is what the original does — its Broken
			// menu is wired to ChangePrefixItemClicked (ContextMenu.cs:513).
			if (broken.Count > 0)
			{
				string brokenCaption;
				try { brokenCaption = _svc.Translations?.TranslateXTag("tagTutorialTip05TextC"); }
				catch { brokenCaption = null; }
				items.Add(AffixSubmenu(string.IsNullOrWhiteSpace(brokenCaption) ? "Broken" : brokenCaption,
					broken, item.prefixID,
					id => { edit.SetPrefix(item, sackCollection, id); RefreshBoards(); }));
			}
			if (prefixes.Count > 0)
				items.Add(AffixSubmenu("Prefix", prefixes, item.prefixID,
					id => { edit.SetPrefix(item, sackCollection, id); RefreshBoards(); }));
			if (suffixes.Count > 0)
				items.Add(AffixSubmenu("Suffix", suffixes, item.suffixID,
					id => { edit.SetSuffix(item, sackCollection, id); RefreshBoards(); }));

			var pieces = edit.SetPieces(item);
			if (pieces.Count > 0)
			{
				var setRoot = new MenuItem { Header = TQRes.SackPanelMenuSet };
				setRoot.ItemsSource = pieces.Select(p =>
				{
					var entry = new MenuItem { Header = p.Name };
					entry.Click += (_, _) => PickUpNewItem(sack, edit.CreateSetPiece(item, p.Id), $"“{p.Name}” in hand.");
					return (object)entry;
				}).ToList();
				items.Add(setRoot);
			}
		}

		// Properties is offered for a single focused item regardless of AllowItemEdit — the original
		// puts it outside that gate (SackPanel.cs:1221-1225).
		items.Add(new Separator());
		var props = new MenuItem { Header = TQRes.SackPanelMenuProperties };
		props.Click += (_, _) => _ = ItemPropertiesDialog.Show(this, item, _svc.GetFriendlyNames);
		items.Add(props);

		if (items.Count == 0) return;
		new MenuFlyout { ItemsSource = items }.ShowAt(sack, showAtPointer: true);
	}

	/// <summary>A "change bonus" submenu: each option ticked if it is the item's current bonus.</summary>
	private MenuItem BonusSubmenu(string header, IReadOnlyList<SaveGame.ItemEditLogic.BonusChoice> choices,
		TQVaultAE.Domain.Entities.RecordId current, Action<TQVaultAE.Domain.Entities.RecordId> apply)
	{
		var entries = new List<object>();
		foreach (var choice in choices)
		{
			var c = choice;
			var entry = new MenuItem { Header = (c.Id == current ? "✓  " : "     ") + c.Text };
			entry.Click += (_, _) => apply(c.Id);
			entries.Add(entry);
		}
		return new MenuItem { Header = header, ItemsSource = entries };
	}

	/// <summary>
	/// Share one item — the original's per-item export. Serialises just this item through the reused
	/// IItemExchangeService (SerializeItem) and puts the text on the clipboard, or writes it to a
	/// file the user picks.
	/// </summary>
	private async System.Threading.Tasks.Task ShareItem(TQVaultAE.Domain.Entities.Item item, bool toFile)
	{
		try
		{
			var text = _svc.Exchange.SerializeItem(item);
			if (string.IsNullOrEmpty(text)) { _status.Text = "Nothing to share."; return; }

			if (!toFile)
			{
				await SetClipboardText(text);
				_status.Text = "Item copied to the clipboard.";
				return;
			}

			var top = global::Avalonia.Controls.TopLevel.GetTopLevel(this);
			var file = await top.StorageProvider.SaveFilePickerAsync(new global::Avalonia.Platform.Storage.FilePickerSaveOptions
			{
				Title = "Share item to file",
				SuggestedFileName = "item.json",
			});
			if (file is null) return;
			await using var stream = await file.OpenWriteAsync();
			await using var writer = new System.IO.StreamWriter(stream);
			await writer.WriteAsync(text);
			_status.Text = $"Item written to {file.Name}.";
		}
		catch (Exception ex) { _status.Text = $"Share failed: {ex.Message}"; }
	}

	/// <summary>
	/// One affix submenu. The affixes are listed with the original's label — name, record, roll
	/// weight, DLC — and the entry currently on the item is ticked, with a "remove" entry first
	/// (the original's tagSRemove).
	/// </summary>
	private MenuItem AffixSubmenu(string header, IReadOnlyList<SaveGame.ItemEditLogic.AffixChoice> choices,
		RecordId current, Action<RecordId> apply)
	{
		var entries = new List<object>();

		var remove = new MenuItem { Header = "(remove)" };
		remove.Click += (_, _) => apply(RecordId.Empty);
		entries.Add(remove);
		entries.Add(new Separator());

		// By EFFECT the original regroups the list: one submenu per effect, the affixes inside it
		// (BuildAffixesMenuItems, ContextMenu.cs:637-660). By NAME it is the flat list.
		if (SaveGame.ItemEditLogic.DisplayAffixesByEffect)
		{
			foreach (var group in choices
				.GroupBy(c => c.Effect ?? string.Empty)
				.OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
			{
				var inner = new List<object>();
				foreach (var choice in group.OrderBy(c => c.Number, StringComparer.CurrentCultureIgnoreCase))
				{
					var c = choice;
					var entry = new MenuItem
					{
						Header = (c.Id == current ? "✓  " : "     ") + c.EffectText + (c.Unknown ? "  (unknown)" : string.Empty),
					};
					entry.Click += (_, _) => apply(c.Id);
					inner.Add(entry);
				}
				entries.Add(new MenuItem { Header = group.Key, ItemsSource = inner });
			}
		}
		else
		{
			foreach (var choice in choices)
			{
				var c = choice;
				var entry = new MenuItem
				{
					Header = (c.Id == current ? "✓  " : "     ") + c.Text + (c.Unknown ? "  (unknown)" : string.Empty),
				};
				entry.Click += (_, _) => apply(c.Id);
				entries.Add(entry);
			}
		}

		// The toggle itself, last, labelled with the mode it switches TO — as the original labels it.
		entries.Add(new Separator());
		var swap = new MenuItem
		{
			Header = SaveGame.ItemEditLogic.DisplayAffixesByEffect
				? TQRes.AffixesDisplayByName
				: TQRes.AffixesDisplayByEffect,
		};
		swap.Click += (_, _) => SaveGame.ItemEditLogic.DisplayAffixesByEffect ^= true;
		entries.Add(swap);

		return new MenuItem { Header = header, ItemsSource = entries };
	}

	/// <summary>
	/// Put a newly made item in the hand, which is what every "create" entry in the original does —
	/// it sets DragInfo rather than dropping the item into the sack, so the user chooses where it
	/// lands. A null item means the operation refused; say so instead of silently doing nothing.
	/// </summary>
	private void PickUpNewItem(SackPanelControl sack, Item newItem, string message)
	{
		if (newItem is null) { _status.Text = "That did not produce an item."; return; }

		_svc.RefreshItem(newItem);
		StartDrag(sack, newItem, SackPanelControl.CellSize / 2.0, SackPanelControl.CellSize / 2.0, canCancel: false);
		RefreshBoards();
		_status.Text = message;
	}

	private void OnPointerPressed(SackPanelControl sack, PointerPressedEventArgs e)
	{
		if (_svc is null) return;
		var props = e.GetCurrentPoint(sack).Properties;

		// Right click while holding an item cancels the drag (DragInfo.Cancel); with an empty hand it
		// opens the item context menu, as the original's MouseDownCallback does.
		if (props.IsRightButtonPressed)
		{
			if (_dragging)
			{
				if (_canCancel) CancelDrag();
				e.Handled = true;
				return;
			}

			var underCursor = sack.ItemAt(e.GetPosition(sack));
			if (underCursor is not null)
			{
				ShowItemContextMenu(sack, underCursor);
				e.Handled = true;
			}
			return;
		}

		if (!props.IsLeftButtonPressed) return;

		// Ctrl-click toggles an item in the selection; shift-drag starts a rubber band. Both only
		// when the hand is empty, as MouseDownCallback gates them on !DragInfo.IsActive
		// (SackPanel.cs:1125-1139).
		if (!_dragging)
		{
			var mods = e.KeyModifiers;
			if (mods.HasFlag(global::Avalonia.Input.KeyModifiers.Control))
			{
				var picked = sack.ItemAt(e.GetPosition(sack));
				if (picked is not null)
				{
					foreach (var other in AllSacks()) if (!ReferenceEquals(other, sack)) other.ClearSelection();
					sack.ToggleSelected(picked);
					_status.Text = $"{sack.SelectedItems?.Count ?? 0} item(s) selected.";
				}
				e.Handled = true;
				return;
			}

			if (mods.HasFlag(global::Avalonia.Input.KeyModifiers.Shift))
			{
				// The original clears the selection once, when the band starts.
				foreach (var other in AllSacks()) other.ClearSelection();
				_bandSack = sack;
				_bandStart = e.GetPosition(sack);
				// The tooltip would sit on top of the band being drawn; the original hides it around
				// these flows too (ItemTooltip.HideTooltip).
				_tip.IsVisible = false;
				_bagTip.IsVisible = false;
				sack.SetHover(null);
				sack.UpdateRubberBand(new Rect(_bandStart, _bandStart));
				e.Pointer.Capture(sack);
				e.Handled = true;
				return;
			}

			// A plain click anywhere drops an existing selection, as picking an item up does there.
			foreach (var other in AllSacks()) other.ClearSelection();
		}

		// Holding an item already → put it down here (original MouseDownCallback → TryToPutdownItem).
		if (_dragging)
		{
			TryPutdown(e);
			e.Handled = true;
			return;
		}

		var pos = e.GetPosition(sack);
		var item = sack.ItemAt(pos);
		if (item is null || sack.Container is null) return;

		StartDrag(sack, item,
			pos.X - (SackPanelControl.Border + item.PositionX * SackPanelControl.CellSize),
			pos.Y - (SackPanelControl.Border + item.PositionY * SackPanelControl.CellSize),
			canCancel: true);
		_pressPos = e.GetPosition(_overlay);
		_pressMoved = false;
		MoveGhost(_pressPos);

		e.Pointer.Capture(sack);
		e.Handled = true;
	}

	/// <summary>
	/// Port of the 'c' shortcut in SackPanel.OnKeyPress (SackPanel.cs:1603): with
	/// USettings.AllowItemCopy on, pressing C over an item puts a DUPLICATE of it in the hand, ready
	/// to place. The original duplicates with <c>keepItemSeed: false</c>, so the copy rolls its own
	/// seed rather than being a bit-identical twin.
	/// </summary>
	private void TryCopyHoveredItem()
	{
		if (_dragging || _svc is null || !_svc.Settings.AllowItemCopy) return;
		if (_hoverItem is null || _hoverSack?.Container is null) return;

		var copy = _hoverItem.Duplicate(false);
		if (copy is null) return;

		// The copy has no home sack yet, so the drag cannot be cancelled back into one — the original
		// marks it modified and drags it straight away for the same reason.
		StartDrag(_hoverSack, copy, SackPanelControl.CellSize / 2.0, SackPanelControl.CellSize / 2.0, canCancel: false);
		_status.Text = $"Copied “{_svc.GetFriendlyNames(copy).FullName}” — click to place it.";
	}

	/// <summary>
	/// Equipment paperdoll drag, both directions. Ported from EquipmentPanel.PickupItem /
	/// TryToPutdownItem, but only the single-slot cases: an equipment slot is index-addressed and must
	/// always hold something, so taking an item out leaves the original's dummy placeholder behind and
	/// putting one in replaces whatever was there.
	///
	/// Two-handed weapons ARE handled: one always seats in the right-hand slot of the pair and its
	/// partner keeps a placeholder, which is how the original spreads it across both boxes
	/// (EquipmentPanel.cs:370-460). Dropping onto either half works, the displaced item comes back to
	/// the hand, and a drop that would displace two items at once is refused rather than destroying
	/// the second.
	/// </summary>
	private void OnEquipmentPressed(PointerPressedEventArgs e, Point pos)
	{
		if (_svc is null) return;
		var panel = _stash.Equipment;
		var props = e.GetCurrentPoint(panel).Properties;

		if (props.IsRightButtonPressed)
		{
			if (_dragging && _canCancel) CancelDrag();
			e.Handled = _dragging;
			return;
		}
		if (!props.IsLeftButtonPressed) return;

		int slot = panel.SlotAt(pos);
		if (slot < 0) return;

		// USettings.PlayerReadonly: the original gates every entry point into moving equipment on
		// `PlayerReadonly && SackType == Equipment` (SackPanel.cs:1121, SackPanel.SackManagement.cs:200
		// and :233) — the paperdoll becomes look-only. Both directions are refused, since letting
		// items IN would edit the character just as much.
		//
		// THIS TEST MUST COME AFTER THE SLOT LOOKUP. The press is routed here by a window-level
		// tunnel handler that only checks the equipment panel's BOUNDING BOX, and that box is 16
		// cells wide — wide enough to sit under the stats column beside the paperdoll. Refusing (and
		// marking the event handled) before knowing whether a slot was actually hit therefore killed
		// every click in that column, including the stats "Edit" button, whenever the setting was on.
		if (_svc.Settings.PlayerReadonly)
		{
			_status.Text = "Player is read-only — turn that off in Configure Settings to change equipment.";
			e.Handled = true;
			return;
		}

		// PUTTING DOWN
		if (_dragging)
		{
			// A two-handed weapon always seats in the RIGHT-HAND slot of the pair and its partner
			// keeps a placeholder — the original derives the same slot and does the same
			// (EquipmentPanel.cs:370-393). Redirect the drop before validating so dropping on either
			// half of the pair works, as it does in the original.
			if (_dragItem.Is2HWeapon && EquipmentPanel.IsWeaponSlotIndex(slot))
				slot = EquipmentPanel.RightHandOf(slot);

			if (!panel.AcceptsInSlot(_dragItem, slot))
			{
				// Naming the slot the item DOES belong to. "Does not go in this slot" is true but
				// useless: it leaves the player guessing whether the tool disagrees about the item's
				// type or about where they dropped it, and those are very different problems.
				_status.Text = SlotHomeOf(_dragItem) is string home
					? $"That goes in the {home} slot, not this one."
					: "That item cannot be equipped.";
				e.Handled = true;
				return;
			}
			// The original also refuses when the requirement restriction is on and the character
			// cannot meet them (EquipmentPanel.cs:339).
			if (SackPanelControl.RequirementRestriction && !_svc.PlayerMeetsRequirements(_dragItem))
			{
				_status.Text = "This character does not meet that item's requirements.";
				e.Handled = true;
				return;
			}

			var displaced = panel.ItemInSlot(slot);

			// Dropping onto the empty half of an equipped two-hander displaces the two-hander itself,
			// which lives in the other half. Without this the drop would silently overwrite the
			// placeholder and leave the weapon owning a slot it no longer shares.
			if (displaced is null && EquipmentPanel.IsWeaponSlotIndex(slot))
			{
				var owner = panel.TwoHandedOwnerOf(slot);
				if (owner is not null)
				{
					displaced = owner;
					panel.ClearSlot(EquipmentPanel.RightHandOf(slot), owner);
				}
			}

			// Seating a two-hander frees its partner slot, since it now owns both.
			if (_dragItem.Is2HWeapon && EquipmentPanel.IsWeaponSlotIndex(slot))
			{
				int partner = EquipmentPanel.PairedWith(slot);
				var inPartner = panel.ItemInSlot(partner);
				if (inPartner is not null)
				{
					// Only one item can come back to the hand; refuse rather than destroy the second.
					if (displaced is not null)
					{
						_status.Text = "Free one of the weapon slots first — a two-handed weapon needs both.";
						e.Handled = true;
						return;
					}
					displaced = inPartner;
				}
				panel.ClearSlot(partner, _dragItem);
			}

			// Remove from wherever it came from, then seat it.
			var seated = _dragItem;
			_dragSource?.Container?.Sack?.RemoveItem(seated);
			if (_dragSource?.Container?.Sack is not null) _dragSource.Container.Sack.IsModified = true;
			EndDrag();
			panel.PlaceInSlot(slot, seated);
			RegisterPlaced(seated, panel.Sack);
			// GetGearStatBonus() at the tail of the original's TryToPutdownItem (EquipmentPanel.cs:511):
			// the character's Strength/Health/… include the equipped gear, so they change here.
			RefreshCharacterStats();

			// A swap: whatever was displaced goes into the hand, as it does on a normal board.
			if (displaced is not null)
			{
				StartDragFromEquipment(displaced);
				_status.Text = "Item equipped — the one it replaced is now in hand.";
			}
			else
				_status.Text = "Item equipped.";

			e.Handled = true;
			return;
		}

		// PICKING UP
		var item = panel.ItemInSlot(slot);

		// Clicking the empty half of an equipped two-hander picks up the weapon itself.
		if (item is null && EquipmentPanel.IsWeaponSlotIndex(slot))
		{
			item = panel.TwoHandedOwnerOf(slot);
			if (item is not null) slot = EquipmentPanel.RightHandOf(slot);
		}
		if (item is null) return;

		panel.ClearSlot(slot, item);
		// GetGearStatBonus() is called from PickupItem too (EquipmentPanel.cs:301-307) — taking gear
		// off lowers the stats it was granting, and that has to show straight away.
		RefreshCharacterStats();
		StartDragFromEquipment(item);
		// NO pointer capture here. This app is in the original's click-click model — the item stays in
		// hand and the NEXT click puts it down — and capturing would route that next press to this
		// panel's capture target instead of letting it reach whatever is under the cursor.
		e.Handled = true;
	}

	/// <summary>
	/// Recompute the current character's gear/skill bonuses and rebuild the stats panel — the port of
	/// the original's GetGearStatBonus → OnEquipmentChanged → DisplayPlayerInfo chain
	/// (EquipmentPanel.cs:134-160, StashPanel.cs:254-259).
	/// </summary>
	private void RefreshCharacterStats()
	{
		var name = _charCombo?.SelectedName;
		if (_svc is null || string.IsNullOrEmpty(name)) return;

		var info = _svc.RefreshStatBonuses(name);
		if (info is not null) _stash.RefreshPlayerInfo(info);
	}

	/// <summary>An equipment pick-up has no source grid to cancel back into, so the drag is uncancellable.</summary>
	private void StartDragFromEquipment(Item item)
	{
		_dragging = true;
		_dragItem = item;
		_dragSource = null;
		_grabPxX = SackPanelControl.CellSize / 2.0;
		_grabPxY = SackPanelControl.CellSize / 2.0;
		_canCancel = false;

		_tip.IsVisible = false;
		_bagTip.IsVisible = false;
		_hoverItem = null;
		_hoverSack = null;

		var bmp = _svc.Icons.GetBitmap(item);
		if (bmp is not null)
		{
			_ghost.Source = bmp;
			_ghost.Width = item.Width * SackPanelControl.CellSize;
			_ghost.Height = item.Height * SackPanelControl.CellSize;
			_ghost.IsVisible = true;
		}
	}

	private void StartDrag(SackPanelControl sack, Item item, double grabPxX, double grabPxY, bool canCancel)
	{
		_dragging = true;
		_dragItem = item;
		_dragSource = sack;
		_grabPxX = grabPxX;
		_grabPxY = grabPxY;
		_canCancel = canCancel;

		_tip.IsVisible = false;
		_bagTip.IsVisible = false;
		_hoverItem = null;
		sack.SetHover(null);
		sack.SetDragSource(item);   // original hides DragInfo.Item from its sack while dragging

		var bmp = _svc.Icons.GetBitmap(item);
		if (bmp is not null)
		{
			_ghost.Source = bmp;
			_ghost.Width = Math.Max(1, item.Width) * SackPanelControl.CellSize;
			_ghost.Height = Math.Max(1, item.Height) * SackPanelControl.CellSize;
			_ghost.IsVisible = true;
		}
	}

	private SackPanelControl _bandSack;
	private Point _bandStart;

	private void OnPointerMoved(SackPanelControl sack, PointerEventArgs e)
	{
		// Rubber band in progress: GetMouseDragRectangle is min/abs over start and current
		// (SackPanel.cs:1423-1424).
		if (_bandSack is not null)
		{
			_tip.IsVisible = false;
			var cur = e.GetPosition(_bandSack);
			_bandSack.UpdateRubberBand(new Rect(
				new Point(Math.Min(_bandStart.X, cur.X), Math.Min(_bandStart.Y, cur.Y)),
				new Size(Math.Abs(_bandStart.X - cur.X), Math.Abs(_bandStart.Y - cur.Y))));
			return;
		}

		if (_dragging)
		{
			var p = e.GetPosition(_overlay);
			if (!_pressMoved && (Math.Abs(p.X - _pressPos.X) > 6 || Math.Abs(p.Y - _pressPos.Y) > 6))
				_pressMoved = true;
			MoveGhost(p);
			UpdateDropPreview(e);
			return;
		}

		if (_svc is null) return;
		var item = sack.ItemAt(e.GetPosition(sack));
		// Tooltip is anchored to the item's grid position (as the original), so nothing to do
		// while the pointer stays on the same item.
		if (ReferenceEquals(item, _hoverItem))
			return;

		_hoverItem = item;
		_hoverSack = item is null ? null : sack;
		foreach (var s in AllSacks()) s.SetHover(ReferenceEquals(s, sack) ? item : null);

		if (item is null) _tip.IsVisible = false;
		else ShowTooltip(item, sack);
	}

	private void OnPointerReleased(SackPanelControl sack, PointerReleasedEventArgs e)
	{
		// End of a rubber band: the band itself disappears, the selection it made stays — the
		// original clears mouseDraw on mouse-up and repaints (SackPanel.MouseUpCallback).
		if (_bandSack is not null)
		{
			int picked = _bandSack.SelectedItems?.Count ?? 0;
			_bandSack.UpdateRubberBand(null);
			_bandSack = null;
			e.Pointer.Capture(null);
			_status.Text = picked > 0 ? $"{picked} item(s) selected." : "Nothing selected.";
			e.Handled = true;
			return;
		}

		if (!_dragging) return;
		e.Pointer.Capture(null);

		// A release without real movement = a CLICK pick-up (the original model): the item stays in
		// hand and the next click puts it down. A release after a drag = drop here.
		if (!_pressMoved)
		{
			e.Handled = true;
			return;
		}

		TryPutdown(e);
		e.Handled = true;
	}

	/// <summary>
	/// Port of SackPanel.TryToPutdownItem (rules live in <see cref="DragLogic"/>): a drop is legal
	/// when the footprint is inside the grid and covers at most ONE item; stackables merge; a single
	/// covered item is swapped into the hand; dropping the item onto itself cancels the drag.
	/// </summary>
	private void TryPutdown(PointerEventArgs e)
	{
		var (target, col, row) = ResolveDropCell(e);
		// A null _dragSource is legitimate: it means the item was taken off the paperdoll, which
		// clears the slot as it picks the item up, so there is no source grid. Requiring one here
		// refused every such drop, and an item unequipped from the character could not be put down
		// anywhere — only back into an equipment slot.
		if (target?.Container is null) return;

		var result = DragLogic.TryPutdown(
			_dragSource?.Container, _dragItem, _canCancel,
			target.Container, col, row,
			_svc.CompleteRelic);

		switch (result.Outcome)
		{
			case DragLogic.Outcome.Refused:
				return;   // stays in hand, preview shows red

			case DragLogic.Outcome.Cancelled:
				CancelDrag();
				return;

			case DragLogic.Outcome.Placed:
				_svc.InvalidateSearchText(_dragItem);
				// The original ends every put-down with TryAddItemToDatabase + UpdateItemLocation
				// (SackPanel.cs:954-957), so the search knows the item exists and where it now is.
				RegisterPlaced(_dragItem, target.Container?.Sack);
				_dragSource?.InvalidateVisual();
				target.InvalidateVisual();
				_left.RefreshCounts();
				_right.RefreshCounts();
				EndDrag();
				return;

			case DragLogic.Outcome.Swapped:
				// The covered item (or the relic-shard leftover) is now in the hand — original sets
				// the mouse offset to its center and forbids cancelling.
				_svc.InvalidateSearchText(_dragItem, result.InHand);
				RegisterPlaced(_dragItem, target.Container?.Sack);
				_dragSource?.InvalidateVisual();
				target.InvalidateVisual();
				_left.RefreshCounts();
				_right.RefreshCounts();

				foreach (var s in AllSacks()) { s.ClearDropPreview(); s.ClearDragSource(); }
				_stash?.Equipment?.ClearDropPreview();
				StartDrag(target, result.InHand,
					Math.Max(1, result.InHand.Width) * SackPanelControl.CellSize / 2.0,
					Math.Max(1, result.InHand.Height) * SackPanelControl.CellSize / 2.0,
					canCancel: false);
				_pressMoved = true;      // already in drag mode; the next click drops it
				MoveGhost(e.GetPosition(_overlay));
				UpdateDropPreview(e);
				return;
		}
	}

	/// <summary>
	/// An item has come to rest in <paramref name="sack"/>: put it in the search index and stamp its
	/// new location onto it. This is the pair of calls the original makes at the end of every
	/// put-down and every auto-move, and it is what keeps search results pointing at where things
	/// actually are.
	/// </summary>
	private void RegisterPlaced(Item item, SackCollection sack)
	{
		if (_svc is null || item is null || sack is null) return;
		_svc.StampPlace(item, sack);
		_svc.RegisterItem(item);
	}

	/// <summary>Cancel the drag: the item never left its source sack, so just unhide it.</summary>
	private void CancelDrag() => EndDrag();

	private void EndDrag()
	{
		foreach (var s in AllSacks()) { s.ClearDropPreview(); s.ClearDragSource(); }
		_stash?.Equipment?.ClearDropPreview();
		_ghost.IsVisible = false;
		_dragging = false;
		_dragItem = null;
		_dragSource = null;
		_canCancel = true;
	}

	/// <summary>Which grid is the pointer over and at what top-left drop cell.</summary>
	private (SackPanelControl Target, int Col, int Row) ResolveDropCell(PointerEventArgs e)
	{
		foreach (var sack in AllSacks())
		{
			// IsEffectivelyVisible, not IsVisible: a child of a HIDDEN parent still reports IsVisible
			// true, so with the second vault up an item could be dropped into the character's
			// inventory, bag or stash grids that are no longer on screen.
			if (sack.Container is null || !sack.IsEffectivelyVisible) continue;
			var p = e.GetPosition(sack);
			var b = sack.Bounds;
			if (p.X < 0 || p.Y < 0 || p.X >= b.Width || p.Y >= b.Height) continue;

			int col = (int)Math.Floor((p.X - _grabPxX - SackPanelControl.Border) / SackPanelControl.CellSize + 0.5);
			int row = (int)Math.Floor((p.Y - _grabPxY - SackPanelControl.Border) / SackPanelControl.CellSize + 0.5);
			return (sack, col, row);
		}
		return (null, 0, 0);
	}

	private void UpdateDropPreview(PointerEventArgs e)
	{
		var (target, col, row) = ResolveDropCell(e);

		// Two different rejections, and the original shows them differently (SackPanel.Rendering:
		// CellsUnderDragItem). A footprint that runs off the panel becomes InvalidDragRectangle, whose
		// size is empty, so PaintAreaUnderDragItem returns before drawing — NO shade at all. Only a
		// footprint that fits but covers more than one item gets the red. Treating both as "red" paints
		// the raw footprint unclipped, so the shade spills past the grid onto whatever sits below it.
		bool inBounds = target is not null && target.FitsInBounds(_dragItem, col, row);
		bool ok = inBounds && target.ItemsUnder(_dragItem, col, row).Count <= 1;

		foreach (var sack in AllSacks())
		{
			if (inBounds && ReferenceEquals(sack, target)) sack.SetDropPreview(_dragItem, col, row, ok);
			else sack.ClearDropPreview();
		}

		UpdateEquipmentDropPreview(e);
	}

	/// <summary>
	/// The paperdoll's half of the drop preview. It is not one of <see cref="AllSacks"/> — it is a
	/// separate control with its own slot model — so it needs its own pass, using the same rules the
	/// put-down itself applies: the slot must accept the item's type, the character must meet its
	/// requirements when that setting is on, and a read-only player refuses everything.
	/// </summary>
	private void UpdateEquipmentDropPreview(PointerEventArgs e)
	{
		var panel = _stash?.Equipment;
		if (panel is null) return;

		if (!_dragging || _dragItem is null || !panel.IsEffectivelyVisible)
		{
			panel.ClearDropPreview();
			return;
		}

		var p = e.GetPosition(panel);
		if (p.X < 0 || p.Y < 0 || p.X >= panel.Bounds.Width || p.Y >= panel.Bounds.Height)
		{
			panel.ClearDropPreview();
			return;
		}

		int slot = panel.SlotAt(p);
		if (slot < 0)
		{
			panel.ClearDropPreview();
			return;
		}

		// A two-hander always seats in the right-hand slot of the pair, so preview THAT one.
		if (_dragItem.Is2HWeapon && EquipmentPanel.IsWeaponSlotIndex(slot))
			slot = EquipmentPanel.RightHandOf(slot);

		bool ok = _svc?.Settings.PlayerReadonly != true
			&& panel.AcceptsInSlot(_dragItem, slot)
			&& !(SackPanelControl.RequirementRestriction && _svc is not null && !_svc.PlayerMeetsRequirements(_dragItem));

		panel.SetDropPreview(slot, ok);
	}

	private void MoveGhost(Point overlayPos)
	{
		Canvas.SetLeft(_ghost, overlayPos.X - _grabPxX);
		Canvas.SetTop(_ghost, overlayPos.Y - _grabPxY);
	}

	#endregion

	#region Tooltip

	/// <summary>
	/// Show the item tooltip at the ORIGINAL position (ItemTooltip_Load): to the right of the item's
	/// footprint (x = item right edge + cursor width, y = item top), clamped vertically on overflow.
	/// </summary>
	private void ShowTooltip(Item item, SackPanelControl sack)
	{
		Control content;
		try { content = ItemTooltipBuilder.Build(item, _svc.GetFriendlyNames(item), _svc.Translations); }
		catch { _tip.IsVisible = false; return; }

		_tip.Child = content;
		_tip.IsVisible = true;

		const int usize = SackPanelControl.CellSize;
		const int cursorWidth = 32;   // original: Cursor.Size.Width (32 on Windows)

		var sackOrigin = sack.TranslatePoint(new Point(0, 0), _overlay) ?? new Point(0, 0);
		double x = sackOrigin.X + SackPanelControl.Border + (item.PositionX + Math.Max(1, item.Width)) * usize + cursorWidth;
		double y = sackOrigin.Y + SackPanelControl.Border + item.PositionY * usize;

		_tip.Measure(new Size(480, 4000));
		var sz = _tip.DesiredSize;
		double maxW = _overlay.Bounds.Width > 0 ? _overlay.Bounds.Width : Width;
		double maxH = _overlay.Bounds.Height > 0 ? _overlay.Bounds.Height : Height;

		// Original only clamps vertically ("maximize vertical view"); we also keep it on-window
		// horizontally since our tooltip lives inside the window overlay.
		if (y + sz.Height > maxH) y = Math.Max(0, maxH - sz.Height);
		if (x + sz.Width > maxW) x = Math.Max(4, sackOrigin.X + SackPanelControl.Border + item.PositionX * usize - sz.Width - cursorWidth);

		Canvas.SetLeft(_tip, x);
		Canvas.SetTop(_tip, y);
	}

	/// <summary>
	/// Tooltip for an equipment (paperdoll) item — ItemTooltip_Load's Equipment branch: weapon-slot
	/// items anchor at (weaponOffsetX + 2) cells, amulets at the far side of the whole amulet box.
	/// </summary>
	private void ShowEquipmentTooltip(Item item)
	{
		Control content;
		try { content = ItemTooltipBuilder.Build(item, _svc.GetFriendlyNames(item), _svc.Translations); }
		catch { _tip.IsVisible = false; return; }

		_tip.Child = content;
		_tip.IsVisible = true;

		const int usize = SackPanelControl.CellSize;
		const int cursorWidth = 32;   // original: Cursor.Size.Width (32 on Windows)
		var equip = _stash.Equipment;
		var origin = equip.TranslatePoint(new Point(0, 0), _overlay) ?? new Point(0, 0);

		double x, y;
		if (item.IsInWeaponSlot)
		{
			var slotUL = SackCollection.GetWeaponLocationOffset(item.PositionY);
			x = origin.X + (slotUL.X + 2) * usize;
			y = origin.Y + slotUL.Y * usize;
		}
		else
		{
			x = origin.X + (item.PositionX + Math.Max(1, item.Width)) * usize;
			y = origin.Y + item.PositionY * usize;
			if (item.IsAmulet)
				x += (SackCollection.GetEquipmentLocationSize(1).Width - Math.Max(1, item.Width)) * usize;
		}
		x += cursorWidth;

		_tip.Measure(new Size(480, 4000));
		var sz = _tip.DesiredSize;
		double maxW = _overlay.Bounds.Width > 0 ? _overlay.Bounds.Width : Width;
		double maxH = _overlay.Bounds.Height > 0 ? _overlay.Bounds.Height : Height;
		if (y + sz.Height > maxH) y = Math.Max(0, maxH - sz.Height);
		if (x + sz.Width > maxW) x = Math.Max(4, x - sz.Width - 4 * usize);

		Canvas.SetLeft(_tip, x);
		Canvas.SetTop(_tip, y);
	}

	private void ClearHover()
	{
		_hoverItem = null;
		foreach (var s in AllSacks()) s.SetHover(null);
		_tip.IsVisible = false;
	}

	#endregion

	#region Autosort + bag tooltips

	private void DoAutosort(SackPanelControl sack)
	{
		// Original: refuses to sort while an item is held (SackPanelAutoSortMsg message box).
		if (_dragging)
		{
			_status.Text = "You are currently holding an item. Please place the item down somewhere before sorting.";
			return;
		}
		sack.Autosort();
	}

	/// <summary>Show the bag-contents summary under the hovered tab (original BagButtonTooltip
	/// placement: below the button). Null sack (unloaded stash areas) shows nothing.</summary>
	private void ShowBagTooltip(Control anchor, SackCollection sack)
	{
		if (_svc is null || _dragging || sack is null) return;

		Control content;
		try { content = ItemTooltipBuilder.BuildSackSummary(sack, _svc.GetFriendlyNames); }
		catch { return; }
		if (content is null) return;

		_bagTip.Child = content;
		_bagTip.IsVisible = true;

		var below = anchor.TranslatePoint(new Point(0, anchor.Bounds.Height), _overlay) ?? new Point(0, 0);
		_bagTip.Measure(new Size(480, 4000));
		var sz = _bagTip.DesiredSize;
		double maxW = _overlay.Bounds.Width > 0 ? _overlay.Bounds.Width : Width;
		double maxH = _overlay.Bounds.Height > 0 ? _overlay.Bounds.Height : Height;

		double x = below.X, y = below.Y;
		if (x + sz.Width + 6 > maxW) x = maxW - sz.Width - 6;
		if (y + sz.Height + 6 > maxH) y = below.Y - anchor.Bounds.Height - sz.Height;   // flip above
		if (x < 4) x = 4;
		if (y < 4) y = 4;

		Canvas.SetLeft(_bagTip, x);
		Canvas.SetTop(_bagTip, y);
	}

	private void HideBagTooltip() => _bagTip.IsVisible = false;

	#endregion
}
