using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Application.Results;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Avalonia.SaveGame;
using TQVaultAE.Config;
using TQVaultAE.Domain.Entities;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// Port of the original SettingsDialog (SettingsDialog.cs + .Designer.cs): "Configure Settings",
/// dark #2E1F15 body on the VaultForm chrome, three flow columns (left: paths / maps / language /
/// git backup; center: general settings / cheats; right: gfx-audio / pastebin / TQ original) and the
/// OK / Cancel / Reset buttons row. All texts come from the original Presentation resources; fonts
/// are Albertus MT Light 11.25pt = 15px (buttons 12pt = 16px) exactly as the ctor sets them.
/// Behaviour is the original's: settings are read into local fields, every control flips its
/// Changed-flag, OK validates + writes UserSettings, Reset re-reads the saved values.
/// </summary>
public sealed class SettingsDialog : DialogWindow
{
	// Runtime size: SettingsDialog_Shown adjusts Width = skeleton.X(10) + skeleton.Width(1198) +
	// Padding.Right(5) + 5 = 1218; ClientSize height stays 666.
	private const double W = 1218, H = 666;

	private readonly SaveGameService _svc;
	private readonly UserSettings _settings;

	#region Ported state fields (SettingsDialog.cs)

	public string BaseFont { get; private set; }
	public string VaultPath { get; private set; }

	private bool skipTitle, loadLastCharacter, loadLastVault, loadAllFiles, suppressWarnings;
	private bool enableHotReload, enableDetailedTooltipView, playerReadonly, disableAutoStacking;
	private bool allowItemCopy, allowItemEdit, allowCharacterEdit, allowCheats;
	private bool enableItemRequirementRestriction, enableTQVaultSounds, enableEpicLegendaryAffixes;
	private bool detectLanguage, detectGamePath, enableMods;
	private bool enableGitBackup, disableLegacyBackup, enableBackupPlayerSaves, enableOriginalTQSupport;
	private int itemBGColorOpacity;
	private string titanQuestLanguage, titanQuestPath, immortalThronePath, customMap, saveFolderPath;
	private string gitBackupRepository, csvDelimiter, pasteBinApiKey, pasteBinExpiration;

	private bool settingsLoaded;

	public bool ConfigurationChanged { get; private set; }
	public bool VaultPathChanged { get; private set; }
	public bool SaveFolderChanged { get; private set; }
	public bool LanguageChanged { get; private set; }
	public bool GamePathChanged { get; private set; }
	public bool CustomMapsChanged { get; private set; }
	public bool UISettingChanged { get; private set; }
	public bool ItemBGColorOpacityChanged { get; private set; }
	public bool EnableItemRequirementRestrictionChanged { get; private set; }
	public bool EnableCharacterEditChanged { get; private set; }
	public bool EnableHotReloadChanged { get; private set; }
	public bool EnableTQVaultSoundsChanged { get; private set; }
	public bool DisableAutoStackingChanged { get; private set; }
	public bool AllowCheatsChanged { get; private set; }

	#endregion

	#region Controls

	private TextBox _vaultPathBox, _tqPathBox, _itPathBox, _gitRepoBox, _pasteBinKeyBox, _saveFolderBox;
	private CheckBox _skipTitleCb, _loadLastCharCb, _loadLastVaultCb, _loadAllFilesCb, _hotReloadCb;
	private CheckBox _suppressWarningsCb, _detailedTooltipCb, _playerReadonlyCb, _disableAutoStackCb;
	private CheckBox _charEditCb, _itemCopyCb, _itemEditCb, _epicAffixesCb;
	private CheckBox _soundsCb, _itemReqRestrictionCb;
	private CheckBox _disableLegacyBackupCb, _backupPlayerSavesCb;
	private CheckGroupBox _detectGamePathsGroup, _detectLanguageGroup, _customMapsGroup, _gitBackupGroup, _cheatsGroup, _tqOriginalGroup;
	private ComboBox _languageCombo, _mapCombo, _fontCombo, _csvCombo, _pasteBinExpCombo;
	private WinFormsTrackBar _opacitySlider;
	private SkinButton _tqBrowse, _itBrowse, _saveBrowse;

	#endregion

	private sealed record ComboItem(string Value, string DisplayName)
	{
		public override string ToString() => DisplayName;
	}

	// FontFamilyList (Presentation) with its Description attributes.
	private static readonly ComboItem[] FontList =
	{
		new("AlbertusMT", "Albertus MT"),
		new("Arial", "Arial"),
		new("Verdana", "Verdana"),
		new("TimesNewRoman", "Times New Roman"),
	};

	// CsvDelimiter enum (GUI Models) — name + description char.
	private static readonly ComboItem[] CsvList =
	{
		new("Comma", "Comma (,)"),
		new("Tab", "Tab (\t)"),
		new("Pipe", "Pipe (|)"),
		new("Colon", "Colon (:)"),
		new("Semicolon", "Semicolon (;)"),
	};

	private static readonly Dictionary<string, string> PasteBinExpirationOptions = new()
	{
		["10M"] = "10 Minutes",
		["1H"] = "1 Hour",
		["1D"] = "1 Day",
		["1W"] = "1 Week",
		["2W"] = "2 Weeks",
		["1M"] = "1 Month",
		["6M"] = "6 Months",
		["1Y"] = "1 Year",
		["N"] = "Never",
	};

	// lang=regex — SettingsDialog.cs gitUrlRegex verbatim.
	private const string GitUrlRegex = @"((git|ssh|http(s)?)|(git@[\w\.]+))(:(//)?)([\w\.@\:/\-~]+)(\.git)(/)?";

	public SettingsDialog(SaveGameService svc, UserSettings settings) : base(TQRes.SettingsTitle, W, H)
	{
		_svc = svc;
		_settings = settings;

		// Designer BackColor Color.FromArgb(46, 31, 21) — darker than the shared dialog default.
		Background = new SolidColorBrush(Color.FromRgb(46, 31, 21));

		BuildContent();
		LoadSettings();
		UpdateDialogSettings();
	}

	#region Layout

	/// <summary>
	/// The dialog's own Padding(5, 5, 5, 0) — SettingsDialog.Designer.cs:1317. Every Designer
	/// coordinate is relative to the form's DisplayRectangle, which this padding shifts.
	/// </summary>
	private const double PadX = 5, PadY = 5;

	/// <summary>
	/// Top of the columns on the dialog canvas. The skeleton table is at (10,25) and the flow panels
	/// inside it add their own offsets; the extra 3px is absorbed between the table cell and the flow
	/// panel, so the value that lands the columns on the reference is 28, measured.
	/// </summary>
	private const double SkeletonY = 28;

	/// <summary>
	/// Rendered height of a text field / combo, measured on the reference capture (fields there are
	/// 397x24, combos 322x24). Like the label and checkbox row heights this is a GDI AutoSize result
	/// we cannot recompute, and it must match or the column below it drifts.
	/// </summary>
	private const double FieldHeight = 24;

	private static WinFormsLabel Label(string text, IBrush color = null) => new WinFormsLabel
	{
		Text = text,
		Foreground = color ?? Brushes.White,
		FontSize = 15,
		FontFamily = UiAssets.AlbertusMTLight,
		// These labels are left without an explicit height: the FreeType box (15) keeps the rows on
		// the reference, and the group heights that look short because of it are absorbed elsewhere.
	};

	private static WinFormsCheckBox Check(string text, string tooltip = null)
	{
		// WinFormsCheckBox, not the stock Fluent one: the original's 13x13 box with a white tick on
		// #005FB8 (measured from the reference capture), not a large rounded Fluent widget.
		var cb = new WinFormsCheckBox
		{
			Content = text,
			Foreground = Brushes.White,
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			// Row height comes from WinFormsCheckBox.RowHeight (the original's runtime AutoSize
			// height, recovered from the reference capture's row pitch — see that constant).
			// Together with the column's 6px spacing this reproduces the original's 26.75 pitch.
			Height = WinFormsCheckBox.RowHeight,
			MinHeight = 0,
			VerticalContentAlignment = VerticalAlignment.Center,
		};
		if (tooltip is not null) ToolTip.SetTip(cb, tooltip);
		return cb;
	}

	// WinFormsTextBox draws the original's flat box (light top/left, dark bottom/right) and, unlike
	// the Fluent template, fills its full height — the reference measures 397x24.
	private static TextBox PathBox(double width = 397) => new WinFormsTextBox
	{
		Width = width,
		Height = FieldHeight,
		FontSize = 15,
		FontFamily = UiAssets.AlbertusMTLight,
	};

	// WinFormsComboBox draws the system combo the original uses (border, drop-down button face
	// and chevron), instead of the Fluent widget's rounded box and its own arrow glyph. Its
	// height is the measured WinFormsComboBox.BoxHeight, not FieldHeight — on the reference a
	// combo is 26px border-to-border where a text field is 24.
	private static ComboBox Combo(double width) => new WinFormsComboBox
	{
		Width = width,
		FontSize = 15,
		FontFamily = UiAssets.AlbertusMTLight,
	};

	private SkinButton MainButton(string caption, double w = 137, double h = 30)
		=> new(UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
			caption, fontSize: 16, font: UiAssets.AlbertusMTLight)
		{ Width = w, Height = h };

	private void BuildContent()
	{
		// Skeleton columns (bufferedTableLayoutPanelSkeleton @(10,25)): left flow (3,3) 472 wide,
		// center (486,3) 342, right (839,3) 356 — absolute positions on the dialog canvas.
		var left = Column(466);
		// Designer coordinates are relative to the form's DisplayRectangle, and the original sets
		// Padding = new Padding(5, 5, 5, 0) on the dialog (SettingsDialog.Designer.cs:1317), so the
		// whole skeleton starts 5px in on both axes. Without this every column sat 5px up and to the
		// left of the reference — measured on the fields: ours x=14/501/854 vs the original's
		// 19/506/859. (The button row below is positioned from its own panel and already matches.)
		Canvas.SetLeft(left, 11 + PadX); Canvas.SetTop(left, SkeletonY + PadY);
		var center = Column(336);
		Canvas.SetLeft(center, 495 + PadX); Canvas.SetTop(center, SkeletonY + PadY);
		var right = Column(350);
		Canvas.SetLeft(right, 847 + PadX); Canvas.SetTop(right, SkeletonY + PadY);
		Body.Children.Add(left);
		Body.Children.Add(center);
		Body.Children.Add(right);

		// ---------- LEFT: Vault Path ----------
		// This label is laid out naturally: the left column's groups already land within 1px, so any
		// deficit is absorbed by the row below.
		left.Children.Add(Label(TQRes.SettingsLabel1, new SolidColorBrush(Color.FromRgb(255, 215, 0))));  // "Vault Path", Gold
		_vaultPathBox = PathBox();
		_vaultPathBox.LostFocus += (_, _) =>
		{
			if (!settingsLoaded) return;
			if (!string.Equals(VaultPath, _vaultPathBox.Text?.Trim(), StringComparison.OrdinalIgnoreCase))
			{
				VaultPath = _vaultPathBox.Text?.Trim() ?? string.Empty;
				ConfigurationChanged = VaultPathChanged = true;
			}
		};
		var vaultBrowse = MainButton("...", 47, 30);
		vaultBrowse.Click += async (_, _) => await BrowseFolder(TQRes.SettingsBrowseVault, _vaultPathBox, p =>
		{
			VaultPath = p;
			ConfigurationChanged = VaultPathChanged = true;
		});
		left.Children.Add(Row(_vaultPathBox, vaultBrowse));

		// ---------- LEFT: Autodetect Game Paths (CheckedBehavior.Disable) ----------
		_detectGamePathsGroup = new CheckGroupBox(TQRes.SettingsDetectGamePath, 466, CheckGroupBox.Behavior.Disable, height: 141);
		_detectGamePathsGroup.Content.Children.Add(Label(TQRes.SettingsLabel3));   // "TQ Game Path"
		_tqPathBox = PathBox();
		_tqPathBox.LostFocus += (_, _) =>
		{
			if (!settingsLoaded) return;
			if (!string.Equals(titanQuestPath, _tqPathBox.Text?.Trim(), StringComparison.OrdinalIgnoreCase))
			{
				titanQuestPath = _tqPathBox.Text?.Trim() ?? string.Empty;
				ConfigurationChanged = GamePathChanged = true;
			}
		};
		_tqBrowse = MainButton("...", 47, 30);
		_tqBrowse.Click += async (_, _) => await BrowseFolder(TQRes.SettingsBrowseTQ, _tqPathBox, p =>
		{
			titanQuestPath = p;
			ConfigurationChanged = GamePathChanged = true;
		});
		_detectGamePathsGroup.Content.Children.Add(Row(_tqPathBox, _tqBrowse));
		_detectGamePathsGroup.Content.Children.Add(Label(TQRes.SettingsLabel4));   // "IT Game Path"
		_itPathBox = PathBox();
		_itPathBox.LostFocus += (_, _) =>
		{
			if (!settingsLoaded) return;
			if (!string.Equals(immortalThronePath, _itPathBox.Text?.Trim(), StringComparison.OrdinalIgnoreCase))
			{
				immortalThronePath = _itPathBox.Text?.Trim() ?? string.Empty;
				ConfigurationChanged = GamePathChanged = true;
			}
		};
		_itBrowse = MainButton("...", 47, 30);
		_itBrowse.Click += async (_, _) => await BrowseFolder(TQRes.SettingsBrowseIT, _itPathBox, p =>
		{
			immortalThronePath = p;
			ConfigurationChanged = GamePathChanged = true;
		});
		_detectGamePathsGroup.Content.Children.Add(Row(_itPathBox, _itBrowse));
		_detectGamePathsGroup.CheckedChanged += () =>
		{
			if (!settingsLoaded) return;
			bool detect = _detectGamePathsGroup.IsChecked;
			if (detect != detectGamePath)
			{
				detectGamePath = detect;
				ConfigurationChanged = true;
				if (detect) GamePathChanged = true;   // Force TQVault to restart to autodetect
			}
		};
		left.Children.Add(_detectGamePathsGroup);

		// ---------- LEFT: Enable Custom Maps (Enable) ----------
		_customMapsGroup = new CheckGroupBox(TQRes.SettingsEnableMod, 466, CheckGroupBox.Behavior.Enable, height: 83);
		_customMapsGroup.Content.Children.Add(Label(TQRes.SettingsLabel5));   // "Custom Map"
		_mapCombo = Combo(397);
		_mapCombo.SelectionChanged += (_, _) =>
		{
			if (!settingsLoaded) return;
			var map = (_mapCombo.SelectedItem as GamePathEntry)?.Path ?? string.Empty;
			if (map != customMap)
			{
				customMap = map;
				ConfigurationChanged = CustomMapsChanged = true;
			}
		};
		_customMapsGroup.Content.Children.Add(_mapCombo);
		_customMapsGroup.CheckedChanged += () =>
		{
			if (!settingsLoaded) return;
			bool on = _customMapsGroup.IsChecked;
			if (on != enableMods)
			{
				enableMods = on;
				ConfigurationChanged = CustomMapsChanged = true;
				if (!on) customMap = string.Empty;   // Reset value
			}
		};
		left.Children.Add(_customMapsGroup);

		// ---------- LEFT: Autodetect Language (Disable) ----------
		_detectLanguageGroup = new CheckGroupBox(TQRes.SettingsDetectLanguage, 409, CheckGroupBox.Behavior.Disable);
		_detectLanguageGroup.Content.Children.Add(Label(TQRes.SettingsLabel2));   // "Game Language"
		_languageCombo = Combo(397);
		_languageCombo.SelectionChanged += (_, _) =>
		{
			if (!settingsLoaded) return;
			var gl = _svc?.GameLanguage;
			if (gl is null) return;   // problem getting the game language — ignore changing it
			if (_languageCombo.SelectedItem is not ComboItem item) return;
			titanQuestLanguage = item.Value;
			if (!string.Equals(titanQuestLanguage, gl, StringComparison.OrdinalIgnoreCase))
				LanguageChanged = true;
			ConfigurationChanged = true;
		};
		_detectLanguageGroup.Content.Children.Add(_languageCombo);
		_detectLanguageGroup.CheckedChanged += () =>
		{
			if (!settingsLoaded) return;
			bool detect = _detectLanguageGroup.IsChecked;
			if (detect != detectLanguage)
			{
				detectLanguage = detect;
				ConfigurationChanged = true;
				if (detect) LanguageChanged = true;   // Force TQVault to restart to autodetect
			}
		};
		left.Children.Add(_detectLanguageGroup);

		// ---------- LEFT: Git Backup (Enable) ----------
		_gitBackupGroup = new CheckGroupBox("Git Backup", 409, CheckGroupBox.Behavior.Enable);
		_disableLegacyBackupCb = Check(TQRes.SettingsDisableLegacyBackup, TQRes.SettingsDisableLegacyBackupTT);
		BindCheck(_disableLegacyBackupCb, () => disableLegacyBackup, v => { disableLegacyBackup = v; UISettingChanged = true; });
		_backupPlayerSavesCb = Check(TQRes.SettingsBackupPlayerSaves, TQRes.SettingsBackupPlayerSavesTT);
		BindCheck(_backupPlayerSavesCb, () => enableBackupPlayerSaves, v => { enableBackupPlayerSaves = v; UISettingChanged = true; });
		_gitRepoBox = PathBox();
		_gitRepoBox.TextChanged += (_, _) =>
		{
			if (!settingsLoaded) return;
			if (gitBackupRepository != _gitRepoBox.Text)
			{
				gitBackupRepository = _gitRepoBox.Text ?? string.Empty;
				ConfigurationChanged = UISettingChanged = true;
			}
		};
		_gitBackupGroup.Content.Children.Add(_disableLegacyBackupCb);
		_gitBackupGroup.Content.Children.Add(_backupPlayerSavesCb);
		_gitBackupGroup.Content.Children.Add(Label(TQRes.SettingsGitRepositoryUrl));
		_gitBackupGroup.Content.Children.Add(_gitRepoBox);
		_gitBackupGroup.CheckedChanged += () =>
		{
			if (!settingsLoaded) return;
			bool on = _gitBackupGroup.IsChecked;
			if (on != enableGitBackup)
			{
				enableGitBackup = on;
				ConfigurationChanged = UISettingChanged = true;
			}
			if (!on) _disableLegacyBackupCb.IsChecked = false;   // Restore legacy backup
		};
		left.Children.Add(_gitBackupGroup);

		// ---------- CENTER: General Settings ----------
		var general = new SettingsGroupBox("General Settings", 336);
		_skipTitleCb = Check(TQRes.SettingsSkipTitle, TQRes.SettingsSkipTitleTT);
		BindCheck(_skipTitleCb, () => skipTitle, v => skipTitle = v);
		_loadLastCharCb = Check(TQRes.SettingsLoadChar, TQRes.SettingsLoadCharTT);
		BindCheck(_loadLastCharCb, () => loadLastCharacter, v => loadLastCharacter = v);
		_loadLastVaultCb = Check(TQRes.SettingsLoadVault, TQRes.SettingsLoadVaultTT);
		BindCheck(_loadLastVaultCb, () => loadLastVault, v => loadLastVault = v);
		_loadAllFilesCb = Check(TQRes.SettingsPreLoad, TQRes.SettingsPreLoadTT);
		BindCheck(_loadAllFilesCb, () => loadAllFiles, v => loadAllFiles = v);
		_hotReloadCb = Check(TQRes.SettingsEnableHotReload, TQRes.SettingsEnableHotReloadTT);
		BindCheck(_hotReloadCb, () => enableHotReload, v => { enableHotReload = v; EnableHotReloadChanged = UISettingChanged = true; });
		_suppressWarningsCb = Check(TQRes.SettingsNoWarning, TQRes.SettingsNoWarningTT);
		BindCheck(_suppressWarningsCb, () => suppressWarnings, v => suppressWarnings = v);
		_detailedTooltipCb = Check(TQRes.SettingEnableDetailedTooltipView, TQRes.SettingEnableDetailedTooltipViewTT);
		BindCheck(_detailedTooltipCb, () => enableDetailedTooltipView, v => enableDetailedTooltipView = v);
		_playerReadonlyCb = Check(TQRes.SettingsPlayerReadonly, TQRes.SettingsPlayerReadonlyTT);
		BindCheck(_playerReadonlyCb, () => playerReadonly, v => playerReadonly = v);
		_disableAutoStackCb = Check(TQRes.SettingsDisableAutoStacking, TQRes.SettingsDisableAutoStackingTT);
		BindCheck(_disableAutoStackCb, () => disableAutoStacking, v => { disableAutoStacking = v; DisableAutoStackingChanged = true; });
		_csvCombo = Combo(324);
		foreach (var d in CsvList) _csvCombo.Items.Add(d);
		_csvCombo.SelectionChanged += (_, _) =>
		{
			if (!settingsLoaded) return;
			if (_csvCombo.SelectedItem is ComboItem item && item.Value != csvDelimiter)
			{
				csvDelimiter = item.Value;
				ConfigurationChanged = true;
			}
		};
		general.Content.Children.Add(_skipTitleCb);
		general.Content.Children.Add(_loadLastCharCb);
		general.Content.Children.Add(_loadLastVaultCb);
		general.Content.Children.Add(_loadAllFilesCb);
		general.Content.Children.Add(_hotReloadCb);
		general.Content.Children.Add(_suppressWarningsCb);
		general.Content.Children.Add(_detailedTooltipCb);
		general.Content.Children.Add(_playerReadonlyCb);
		general.Content.Children.Add(_disableAutoStackCb);
		general.Content.Children.Add(Label(TQRes.SettingsCsvDelimiterLabel));
		general.Content.Children.Add(_csvCombo);
		center.Children.Add(general);

		// ---------- CENTER: Allow Cheats (Enable) ----------
		_cheatsGroup = new CheckGroupBox(TQRes.SettingsAllowCheats, 263, CheckGroupBox.Behavior.Enable);
		_charEditCb = Check(TQRes.SettingsAllowEditCE, TQRes.SettingsAllowEditCE);
		BindCheck(_charEditCb, () => allowCharacterEdit, v => { allowCharacterEdit = v; EnableCharacterEditChanged = true; });
		_itemCopyCb = Check(TQRes.SettingsAllowCopy, TQRes.SettingsAllowCopyTT);
		BindCheck(_itemCopyCb, () => allowItemCopy, v => allowItemCopy = v);
		_itemEditCb = Check(TQRes.SettingsAllowEdit, TQRes.SettingsAllowEdit);
		_itemEditCb.IsCheckedChanged += (_, _) =>
		{
			if (!settingsLoaded) return;
			bool on = _itemEditCb.IsChecked == true;
			if (on != allowItemEdit)
			{
				allowItemEdit = on;
				ConfigurationChanged = true;
			}
			// AllowItemEditCheckBoxCheckedChanged: the affixes box follows the edit box.
			_epicAffixesCb.IsEnabled = on;
			if (!on) _epicAffixesCb.IsChecked = false;
		};
		_epicAffixesCb = Check(TQRes.SettingsEnableEpicLegendaryAffixes, TQRes.SettingsEnableEpicLegendaryAffixesTT);
		_epicAffixesCb.IsEnabled = false;   // Designer: Enabled = false until item edit is on
		BindCheck(_epicAffixesCb, () => enableEpicLegendaryAffixes, v => enableEpicLegendaryAffixes = v);
		_cheatsGroup.Content.Children.Add(_charEditCb);
		_cheatsGroup.Content.Children.Add(_itemCopyCb);
		_cheatsGroup.Content.Children.Add(_itemEditCb);
		_cheatsGroup.Content.Children.Add(_epicAffixesCb);
		_cheatsGroup.CheckedChanged += () =>
		{
			if (!settingsLoaded) return;
			bool on = _cheatsGroup.IsChecked;
			if (on != allowCheats)
			{
				allowCheats = on;
				ConfigurationChanged = AllowCheatsChanged = true;
			}
			if (!on)
			{
				// checkGroupBoxCheats_CheckedChanged: unchecking clears the cheat boxes.
				_charEditCb.IsChecked = _itemEditCb.IsChecked = _itemCopyCb.IsChecked = false;
			}
		};
		center.Children.Add(_cheatsGroup);

		// ---------- RIGHT: Gfx / Audio ----------
		// These groups size to their content. The Designer heights are GDI AutoSize results for a font
		// we do not rasterise; pinning them forces our shorter rows to stretch and the group content
		// drifts.
		var gfx = new SettingsGroupBox("Gfx / Audio", 316);
		gfx.Content.Children.Add(Label("Font"));
		_fontCombo = Combo(304);
		foreach (var f in FontList) _fontCombo.Items.Add(f);
		_fontCombo.SelectionChanged += (_, _) =>
		{
			if (!settingsLoaded) return;
			if (_fontCombo.SelectedItem is ComboItem font && font.Value != _settings.BaseFont)
			{
				BaseFont = font.Value;
				ConfigurationChanged = UISettingChanged = true;   // Force restart
			}
		};
		gfx.Content.Children.Add(_fontCombo);
		_soundsCb = Check("Enable TQVault Sounds");
		BindCheck(_soundsCb, () => enableTQVaultSounds, v => { enableTQVaultSounds = v; EnableTQVaultSoundsChanged = true; });
		gfx.Content.Children.Add(_soundsCb);
		_itemReqRestrictionCb = Check(TQRes.SettingsEnableItemRequirementRestriction, TQRes.SettingsEnableItemRequirementRestrictionTT);
		_itemReqRestrictionCb.Foreground = Brushes.Orange;   // Designer ForeColor = Color.Orange
		BindCheck(_itemReqRestrictionCb, () => enableItemRequirementRestriction, v => { enableItemRequirementRestriction = v; EnableItemRequirementRestrictionChanged = true; });
		gfx.Content.Children.Add(_itemReqRestrictionCb);
		var opacityLabel = Label(TQRes.SettingsItemBGColorOpacityLabel);
		ToolTip.SetTip(opacityLabel, TQRes.SettingsItemBGColorOpacityLabelTT);
		gfx.Content.Children.Add(opacityLabel);
		// WinFormsTrackBar, not an Avalonia Slider: the original is a stock WinForms TrackBar
		// (Size 304x45, Maximum 255, TickFrequency 5) with a grooved channel, tick marks and a
		// pennant thumb. The Slider also laid out ~22px taller around its groove, which pushed the
		// two groups below this one down.
		_opacitySlider = new WinFormsTrackBar { Minimum = 0, Maximum = 255, TickFrequency = 5 };
		_opacitySlider.Scroll += (_, _) =>
		{
			if (!settingsLoaded) return;
			int v = (int)Math.Round(_opacitySlider.Value);
			if (v != itemBGColorOpacity)
			{
				itemBGColorOpacity = v;
				ConfigurationChanged = ItemBGColorOpacityChanged = true;
			}
		};
		gfx.Content.Children.Add(_opacitySlider);
		right.Children.Add(gfx);

		// ---------- RIGHT: PasteBin Integration ----------
		var pasteBin = new SettingsGroupBox("PasteBin Integration", 316, height: 119);
		pasteBin.Content.Children.Add(Label("PasteBin API Key:"));
		_pasteBinKeyBox = PathBox(250);
		_pasteBinKeyBox.TextChanged += (_, _) =>
		{
			if (!settingsLoaded) return;
			var v = _pasteBinKeyBox.Text ?? string.Empty;
			if (v != pasteBinApiKey)
			{
				pasteBinApiKey = v;
				ConfigurationChanged = true;
			}
		};
		pasteBin.Content.Children.Add(_pasteBinKeyBox);
		_pasteBinExpCombo = Combo(150);
		foreach (var kvp in PasteBinExpirationOptions) _pasteBinExpCombo.Items.Add(new ComboItem(kvp.Key, kvp.Value));
		_pasteBinExpCombo.SelectionChanged += (_, _) =>
		{
			if (!settingsLoaded) return;
			if (_pasteBinExpCombo.SelectedItem is ComboItem item && item.Value != pasteBinExpiration)
			{
				pasteBinExpiration = item.Value;
				ConfigurationChanged = true;
			}
		};
		// pasteBinFlowPanel is a 2-column table (SettingsDialog.Designer.cs): the API-key label
		// and its text box span both columns, but "Paste Expiration:" sits in column 0 with the
		// combo beside it in column 1 — one row, not two. Column 0 auto-sizes to the label, so
		// the combo's x follows the label's measured width plus the 3+3px WinForms margins.
		pasteBin.Content.Children.Add(Row(
			new Border
			{
				// Column 0 of pasteBinFlowPanel auto-sizes to this label, whose runtime width the
				// Designer records as 119 (pasteBinExpirationLabel.Size). Our FreeType box for the
				// same string measures ~105, which put the combo at x=968.6 against the reference's
				// 983 — so the cell keeps the original's width rather than ours.
				Width = 119,
				Child = Label("Paste Expiration:"),
				VerticalAlignment = VerticalAlignment.Center,
			},
			_pasteBinExpCombo));
		right.Children.Add(pasteBin);

		// ---------- RIGHT: TQ original support (Enable) ----------
		_tqOriginalGroup = new CheckGroupBox(TQRes.SettingsOriginalTQSupport, 316, CheckGroupBox.Behavior.Enable, height: 49);
		var howTo = new WinFormsLabel
		{
			IsLink = true,   // linkLabelTQOriginalSupport — embossed when disabled, unlike a plain Label
			Text = TQRes.SettingsHowToPlay,
			Foreground = new SolidColorBrush(TQColor.Aqua.Color().ToAvalonia()),   // linkLabelTQOriginalSupport.LinkColor
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			TextDecorations = TextDecorations.Underline,
			Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
		};
		howTo.PointerPressed += (_, _) =>
		{
			try
			{
				System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
				{
					FileName = _settings.TQOriginalHowtoUrl,
					UseShellExecute = true,
				});
			}
			catch { /* no browser available */ }
		};
		_tqOriginalGroup.Content.Children.Add(howTo);
		_tqOriginalGroup.CheckedChanged += () =>
		{
			if (!settingsLoaded) return;
			bool on = _tqOriginalGroup.IsChecked;
			if (on != enableOriginalTQSupport)
			{
				enableOriginalTQSupport = on;
				ConfigurationChanged = UISettingChanged = true;
			}
		};
		right.Children.Add(_tqOriginalGroup);

		// ---------- RIGHT: Save Folder — a Linux escape hatch not in the Windows original. On Windows
		//            the game path comes from the registry; on Linux the saves live in the Proton
		//            prefix and auto-detection can miss an unusual layout, so let the user point at
		//            their own save folder. The resolver is flexible about the exact level chosen. ----
		var saveGroup = new SettingsGroupBox("Save Folder", 316);
		saveGroup.Content.Children.Add(Label("Set this if the app can't find your characters:"));
		_saveFolderBox = PathBox(255);
		_saveFolderBox.LostFocus += (_, _) =>
		{
			if (!settingsLoaded) return;
			var v = _saveFolderBox.Text?.Trim() ?? string.Empty;
			if (!string.Equals(saveFolderPath, v, StringComparison.OrdinalIgnoreCase))
			{
				saveFolderPath = v;
				ConfigurationChanged = SaveFolderChanged = true;
			}
		};
		_saveBrowse = MainButton("...", 47, 30);
		_saveBrowse.Click += async (_, _) => await BrowseFolder("Locate your Titan Quest save folder", _saveFolderBox, p =>
		{
			saveFolderPath = p;
			ConfigurationChanged = SaveFolderChanged = true;
		});
		saveGroup.Content.Children.Add(Row(_saveFolderBox, _saveBrowse));
		right.Children.Add(saveGroup);

		// ---------- Buttons row (tableLayoutPanelButtons @(3,577) inside the skeleton @(10,25)):
		//            okay (446,3) → abs (459,605); cancel (609,3) → (622,605); reset (1052,3) → (1065,605). ----
		var ok = MainButton(TQRes.GlobalOK);
		ok.Click += (_, _) => OkayButtonClick();
		Canvas.SetLeft(ok, 459); Canvas.SetTop(ok, 605);
		Body.Children.Add(ok);

		var cancel = MainButton(TQRes.GlobalCancel);
		cancel.Click += (_, _) => Close(false);
		Canvas.SetLeft(cancel, 622); Canvas.SetTop(cancel, 605);
		Body.Children.Add(cancel);

		var reset = MainButton(TQRes.SettingsReset);
		ToolTip.SetTip(reset, TQRes.SettingsResetTT);
		reset.Click += (_, _) =>
		{
			// ResetButtonClick: reload the last saved configuration.
			if (ConfigurationChanged)
			{
				LoadSettings();
				UpdateDialogSettings();
			}
		};
		Canvas.SetLeft(reset, 1065); Canvas.SetTop(reset, 605);
		Body.Children.Add(reset);
	}

	private static StackPanel Row(params Control[] items)
	{
		var p = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 6,
			// Left 3 = the nested panel's Location.X; vertical 3 = the row's own WinForms margin,
			// the same one a field carries (see GroupPanel.ApplyFlowMargin).
			Margin = new Thickness(3, 3, 0, 3),
			// The row panel is 33 TALL, not 30 (SettingsDialog.Designer.cs:1108,
			// bufferedFlowLayoutPanelTQPath.Size = 456x33): the browse button is 30 with
			// Margin(3,0,3,3), so its bottom margin adds the third pixel row inside the panel.
			// Taking the button's bare height instead left every path row 3px short, and with three
			// of them stacked the whole left column crept upward against the reference — the same
			// accumulating-pitch shape the stats panel had. The number is the Designer's, not a nudge.
			MinHeight = 33,
		};
		foreach (var c in items) p.Children.Add(c);
		return p;
	}

	/// <summary>
	/// Same left-pinning issue one level up: the groups are children of the column panels, and a group
	/// narrower than its column (409 in 466, 263 in 336, 316 in 350) was being CENTRED by Avalonia's
	/// default Stretch. The PasteBin key field sat at x=874 against the reference's 858, exactly the
	/// (350-316)/2 offset. WinForms pins flow-panel children left, so do the same here.
	/// </summary>
	private static StackPanel Column(double width)
	{
		// Spacing 0 + per-child margins, like the group panels: the skeleton columns are
		// FlowLayoutPanels too, so a group (Margin 3) follows a group by 6px while the Vault Path
		// label (Margin(3,0,3,0)) is followed by its row by 3px -- which is exactly what the
		// Designer records for the left column (label at y=0, its row at y=21, first group at y=60).
		var col = new StackPanel { Orientation = Orientation.Vertical, Spacing = 0, Width = width };
		col.Children.CollectionChanged += (_, e) =>
		{
			if (e.NewItems is null) return;
			foreach (var item in e.NewItems)
				if (item is Layoutable c)
				{
					c.HorizontalAlignment = HorizontalAlignment.Left;
					GroupPanel.ApplyFlowMargin(c);
					// The column's own top (SkeletonY) already accounts for the first child's
					// WinForms top margin, so adding it again pushed the group-first columns 3px
					// below the reference (measured: our Gfx / Audio group at y=36 against 33).
					if (col.Children.Count == 1)
						c.Margin = new Thickness(c.Margin.Left, 0, c.Margin.Right, c.Margin.Bottom);
				}
		};
		return col;
	}

	/// <summary>The common CheckedChanged shape (set field + ConfigurationChanged when it flips).</summary>
	private void BindCheck(CheckBox cb, Func<bool> get, Action<bool> set)
	{
		cb.IsCheckedChanged += (_, _) =>
		{
			if (!settingsLoaded) return;
			bool v = cb.IsChecked == true;
			if (v != get())
			{
				set(v);
				ConfigurationChanged = true;
			}
		};
	}

	private async System.Threading.Tasks.Task BrowseFolder(string title, TextBox box, Action<string> apply)
	{
		var picker = await StorageProvider.OpenFolderPickerAsync(new global::Avalonia.Platform.Storage.FolderPickerOpenOptions
		{
			Title = title,
			AllowMultiple = false,
		});
		var path = picker.FirstOrDefault()?.Path.LocalPath;
		if (string.IsNullOrEmpty(path)) return;
		if (!string.Equals(path.Trim(), box.Text?.Trim(), StringComparison.OrdinalIgnoreCase))
		{
			box.Text = path.Trim();
			apply(path.Trim());
		}
	}

	#endregion

	#region Behaviour (ported from SettingsDialog.cs)

	private void LoadSettings()
	{
		BaseFont = _settings.BaseFont;
		skipTitle = _settings.SkipTitle;
		VaultPath = _settings.VaultPath;
		saveFolderPath = _settings.ForceSavePath;
		allowItemCopy = _settings.AllowItemCopy;
		allowItemEdit = _settings.AllowItemEdit;
		allowCharacterEdit = _settings.AllowCharacterEdit;
		loadLastCharacter = _settings.LoadLastCharacter;
		loadLastVault = _settings.LoadLastVault;
		detectLanguage = _settings.AutoDetectLanguage;
		enableDetailedTooltipView = _settings.EnableDetailedTooltipView;
		itemBGColorOpacity = _settings.ItemBGColorOpacity;
		enableItemRequirementRestriction = _settings.EnableItemRequirementRestriction;
		enableHotReload = _settings.EnableHotReload;
		enableTQVaultSounds = _settings.EnableTQVaultSounds;
		enableEpicLegendaryAffixes = _settings.EnableEpicLegendaryAffixes;
		disableAutoStacking = _settings.DisableAutoStacking;
		allowCheats = _settings.AllowCheats;
		enableGitBackup = _settings.GitBackupEnabled;
		disableLegacyBackup = _settings.DisableLegacyBackup;
		gitBackupRepository = _settings.GitBackupRepository;
		enableBackupPlayerSaves = _settings.GitBackupPlayerSavesEnabled;
		enableOriginalTQSupport = _settings.EnableOriginalTQSupport;
		pasteBinApiKey = _settings.PasteBinApiKey ?? string.Empty;
		pasteBinExpiration = _settings.PasteBinExpiration ?? "1M";
		csvDelimiter = _settings.CSVDelimiter;

		// Force English since there was some issue with getting the proper language setting.
		titanQuestLanguage = _svc?.GameLanguage ?? "English";

		detectGamePath = _settings.AutoDetectGamePath;
		titanQuestPath = _svc?.GamePathTQ ?? _settings.TQPath;
		immortalThronePath = _svc?.GamePathTQIT ?? _settings.TQITPath;
		enableMods = _settings.ModEnabled;
		customMap = _settings.CustomMap;
		loadAllFiles = _settings.LoadAllFiles;
		suppressWarnings = _settings.SuppressWarnings;
		playerReadonly = _settings.PlayerReadonly;

		settingsLoaded = true;
		ConfigurationChanged = false;
		VaultPathChanged = false;
		LanguageChanged = false;
		GamePathChanged = false;
		UISettingChanged = false;
	}

	private void UpdateDialogSettings()
	{
		if (!settingsLoaded) return;
		settingsLoaded = false;   // suppress the change handlers while values are pushed in

		// Language combo from the GameLanguages iso list (UpdateDialogSettings verbatim).
		_languageCombo.Items.Clear();
		ComboItem[] languages;
		try
		{
			languages = _settings.GameLanguages.Split(',')
				.Select(iso =>
				{
					var ci = new CultureInfo(iso.Trim().ToUpperInvariant(), true);
					return new ComboItem(ci.EnglishName, ci.DisplayName);
				})
				.OrderBy(cb => cb.DisplayName)
				.ToArray();
		}
		catch
		{
			languages = Array.Empty<ComboItem>();
		}
		if (!languages.Any()) languages = new[] { new ComboItem("English", "English") };
		foreach (var l in languages) _languageCombo.Items.Add(l);

		_vaultPathBox.Text = VaultPath;
		_saveFolderBox.Text = saveFolderPath;
		_skipTitleCb.IsChecked = skipTitle;
		_itemEditCb.IsChecked = allowItemEdit;
		_itemCopyCb.IsChecked = allowItemCopy;
		_charEditCb.IsChecked = allowCharacterEdit;
		_loadLastCharCb.IsChecked = loadLastCharacter;
		_loadLastVaultCb.IsChecked = loadLastVault;
		_detectLanguageGroup.IsChecked = detectLanguage;
		_detectGamePathsGroup.IsChecked = detectGamePath;
		_tqPathBox.Text = titanQuestPath;
		_itPathBox.Text = immortalThronePath;
		_loadAllFilesCb.IsChecked = loadAllFiles;
		_suppressWarningsCb.IsChecked = suppressWarnings;
		_playerReadonlyCb.IsChecked = playerReadonly;
		_detailedTooltipCb.IsChecked = enableDetailedTooltipView;
		_opacitySlider.Value = itemBGColorOpacity;
		_itemReqRestrictionCb.IsChecked = enableItemRequirementRestriction;
		_hotReloadCb.IsChecked = enableHotReload;
		_soundsCb.IsChecked = enableTQVaultSounds;
		_epicAffixesCb.IsChecked = enableEpicLegendaryAffixes;
		_epicAffixesCb.IsEnabled = allowItemEdit;
		_disableAutoStackCb.IsChecked = disableAutoStacking;
		_cheatsGroup.IsChecked = allowCheats;
		_gitBackupGroup.IsChecked = enableGitBackup;
		_disableLegacyBackupCb.IsChecked = disableLegacyBackup;
		_gitRepoBox.Text = gitBackupRepository;
		_backupPlayerSavesCb.IsChecked = enableBackupPlayerSaves;
		_tqOriginalGroup.IsChecked = enableOriginalTQSupport;
		_pasteBinKeyBox.Text = pasteBinApiKey;
		_pasteBinExpCombo.SelectedItem = _pasteBinExpCombo.Items.OfType<ComboItem>().FirstOrDefault(i => i.Value == pasteBinExpiration);

		_customMapsGroup.IsChecked = enableMods;
		_mapCombo.Items.Clear();
		var maps = _svc?.GetCustomMapList();
		if (maps is not null)
			foreach (var m in maps) _mapCombo.Items.Add(m);
		_mapCombo.SelectedItem = maps?.FirstOrDefault(m => m.Path == customMap);

		_languageCombo.SelectedItem = languages.FirstOrDefault(cb => cb.Value.Equals(titanQuestLanguage, StringComparison.InvariantCultureIgnoreCase));

		_fontCombo.SelectedItem = FontList.FirstOrDefault(i => i.Value == BaseFont) ?? FontList[0];
		_csvCombo.SelectedItem = CsvList.FirstOrDefault(i => i.Value == csvDelimiter) ?? CsvList[0];

		settingsLoaded = true;
	}

	private async void OkayButtonClick()
	{
		// Validation (OkayButtonClick verbatim): a checked Git Backup needs a valid git url.
		if (enableGitBackup && (string.IsNullOrEmpty(gitBackupRepository) || !Regex.IsMatch(gitBackupRepository, GitUrlRegex)))
		{
			await MessageDialog.ShowOk(this, "TQVaultAE", "You must enter a valid Git Url.");
			return;
		}

		if (ConfigurationChanged)
		{
			_settings.SkipTitle = skipTitle;
			_settings.VaultPath = VaultPath;
			_settings.ForceSavePath = saveFolderPath;
			_settings.AllowItemCopy = allowItemCopy;
			_settings.AllowItemEdit = allowItemEdit;
			_settings.AllowCharacterEdit = allowCharacterEdit;
			_settings.LoadLastCharacter = loadLastCharacter;
			_settings.LoadLastVault = loadLastVault;
			_settings.AutoDetectLanguage = detectLanguage;
			_settings.TQLanguage = titanQuestLanguage;
			_settings.AutoDetectGamePath = detectGamePath;
			_settings.TQITPath = immortalThronePath;
			_settings.TQPath = titanQuestPath;
			_settings.ModEnabled = enableMods;
			_settings.CustomMap = customMap;
			_settings.LoadAllFiles = loadAllFiles;
			_settings.SuppressWarnings = suppressWarnings;
			_settings.PlayerReadonly = playerReadonly;
			_settings.BaseFont = BaseFont;
			_settings.EnableDetailedTooltipView = enableDetailedTooltipView;
			_settings.ItemBGColorOpacity = itemBGColorOpacity;
			_settings.EnableItemRequirementRestriction = enableItemRequirementRestriction;
			_settings.EnableHotReload = enableHotReload;
			_settings.EnableTQVaultSounds = enableTQVaultSounds;
			_settings.DisableAutoStacking = disableAutoStacking;
			_settings.AllowCheats = allowCheats;
			_settings.GitBackupEnabled = enableGitBackup;
			_settings.DisableLegacyBackup = disableLegacyBackup;
			_settings.GitBackupRepository = gitBackupRepository;
			_settings.GitBackupPlayerSavesEnabled = enableBackupPlayerSaves;
			_settings.EnableOriginalTQSupport = enableOriginalTQSupport;
			_settings.PasteBinApiKey = pasteBinApiKey;
			_settings.PasteBinExpiration = pasteBinExpiration;
			_settings.EnableEpicLegendaryAffixes = _epicAffixesCb.IsEnabled && _epicAffixesCb.IsChecked == true;
			_settings.CSVDelimiter = csvDelimiter;
		}

		Close(true);
	}

	#endregion
}
