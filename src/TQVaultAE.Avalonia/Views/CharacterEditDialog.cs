using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Application;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Domain.Entities;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// Port of CharacterEditDialog: level, XP, attribute and skill points, unlocked difficulty, and the
/// five base attributes.
///
/// The arithmetic is NOT reimplemented. Every rule comes from the reused domain:
/// <see cref="PlayerLevel"/> supplies the minimums, the per-point increments, the per-level point
/// awards and <c>GetLevelMinXP</c>; <see cref="PlayerInfo"/> supplies mastery reset; and the result
/// is written through <c>IPlayerCollectionProvider.CommitPlayerInfo</c>, exactly as the original's
/// UpdatePlayerInfo does. This class only collects values and mirrors the original's interactions.
///
/// Layout is the Designer's (client 746x403): attributes group at (31,28) 271x212, leveling group at
/// (329,28) 386x212, OK at (432,350) and Cancel at (578,350), both 137x30.
/// </summary>
public sealed class CharacterEditDialog : DialogWindow
{
	private const double W = 746, H = 403;

	/// <summary>
	/// The original caps the level spinner at 84 in its Designer rather than in the domain
	/// (CharacterEditDialog.Designer.cs:503), so the number is taken from there.
	/// </summary>
	private const int MaxLevel = 84;

	private readonly PlayerInfo _source;
	private readonly Func<PlayerInfo> _blank;

	private readonly NumericBox _level, _attrPoints, _skillPoints;
	private readonly NumericBox _strength, _dexterity, _intelligence, _health, _mana;
	private readonly TextBox _xp;
	private readonly ComboBox _difficulty;
	private readonly WinFormsCheckBox _enableLeveling;

	private bool _loaded;

	/// <summary>The edited values, or null when cancelled. Apply with CommitPlayerInfo.</summary>
	public PlayerInfo Result { get; private set; }

	/// <summary>Set when the user asked for a mastery reset, which the caller must honour.</summary>
	public bool ResetMasteries { get; private set; }

	/// <param name="blank">
	/// Factory for an empty PlayerInfo. It needs an IPathIO, which this dialog has no business
	/// resolving, so the caller supplies it — the original does the same with <c>new PlayerInfo(this.PathIO)</c>.
	/// </param>
	public CharacterEditDialog(PlayerInfo info, Func<PlayerInfo> blank,
		IReadOnlyList<string> masteryLines = null) : base("Character Editor", W, H)
	{
		_source = info ?? throw new ArgumentNullException(nameof(info));
		_blank = blank ?? throw new ArgumentNullException(nameof(blank));

		// ---- Base attributes -------------------------------------------------------------------
		var attrs = new SettingsGroupBox(TQRes.CEAttributes, 271, 212);
		Canvas.SetLeft(attrs, 31); Canvas.SetTop(attrs, 28);
		Body.Children.Add(attrs);

		// The five attributes step by the domain's own increments, and cannot go below its minimums —
		// the same bounds the original puts on its spinners.
		_strength = AttrRow(attrs, TQRes.CEStrength, PlayerLevel.MinStrength, PlayerLevel.AtrributeIncrementPerPoint, info.BaseStrength);
		_dexterity = AttrRow(attrs, TQRes.CEDexterity, PlayerLevel.MinDexterity, PlayerLevel.AtrributeIncrementPerPoint, info.BaseDexterity);
		_intelligence = AttrRow(attrs, TQRes.CEIntelligence, PlayerLevel.MinIntelligence, PlayerLevel.AtrributeIncrementPerPoint, info.BaseIntelligence);
		_health = AttrRow(attrs, TQRes.CEHealth, PlayerLevel.MinHealth, PlayerLevel.HealthAndManaIncrementPerPoint, info.BaseHealth);
		_mana = AttrRow(attrs, TQRes.CEMana, PlayerLevel.MinMana, PlayerLevel.HealthAndManaIncrementPerPoint, info.BaseMana);

		// ---- Leveling --------------------------------------------------------------------------
		var leveling = new SettingsGroupBox(TQRes.CELeveling, 386, 212);
		Canvas.SetLeft(leveling, 329); Canvas.SetTop(leveling, 28);
		Body.Children.Add(leveling);

		// A character can legitimately be past the Designer's ceiling (mods, an earlier cheat, a save
		// from a future patch). The original raises the spinner's Maximum to the character's own value
		// when that happens (CharacterEditDialog.cs:268-283) — without it the box cannot hold the real
		// number, and pressing OK would write the clamped one back and DEMOTE the character.
		_level = LevelRow(leveling, TQRes.CELevel, 1, Math.Max(MaxLevel, info.CurrentLevel), 1, info.CurrentLevel);

		_xp = new WinFormsTextBox
		{
			Width = 160, Height = 24, FontSize = 15, FontFamily = UiAssets.AlbertusMTLight,
			Text = info.CurrentXP.ToString(),
		};
		LabelledRow(leveling, TQRes.CEXp, _xp, alignRight: true);

		_attrPoints = LevelRow(leveling, TQRes.CEAttributePoints, 0, Math.Max(PlayerLevel.MaxAttributePoints, info.AttributesPoints), 1, info.AttributesPoints);
		_skillPoints = LevelRow(leveling, TQRes.CESkillPoints, 0, Math.Max(PlayerLevel.MaxSkillPoints, info.SkillPoints), 1, info.SkillPoints);

		_difficulty = new WinFormsComboBox
		{
			Width = 160, FontSize = 15, FontFamily = UiAssets.AlbertusMTLight,
			ItemsSource = new List<string> { "Normal", "Epic", "Legendary" },
			SelectedIndex = Math.Clamp(info.DifficultyUnlocked, 0, 2),
		};
		LabelledRow(leveling, TQRes.CEDifficulty, _difficulty, alignRight: true);

		// The original gates the level/XP fields behind this box so they cannot be edited by accident.
		_enableLeveling = new WinFormsCheckBox
		{
			Content = TQRes.CEEnableLeveling,
			Foreground = Brushes.White,
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			Height = WinFormsCheckBox.RowHeight,
			MinHeight = 0,
			Margin = new Thickness(0, 6, 0, 0),
		};
		_enableLeveling.IsCheckedChanged += (_, _) => ApplyLevelingEnabled();
		leveling.Content.Children.Add(_enableLeveling);

		// ---- Masteries group (31,246) 684x88, one line per active mastery -----------------------
		var masteries = new SettingsGroupBox(TQRes.Masteries, 684, 88);
		Canvas.SetLeft(masteries, 31); Canvas.SetTop(masteries, 246);
		Body.Children.Add(masteries);
		foreach (var line in masteryLines ?? Array.Empty<string>())
			masteries.Content.Children.Add(new TextBlock
			{
				Text = line,
				Foreground = new SolidColorBrush(Color.FromRgb(154, 205, 50)),   // YellowGreen, as the original
				FontFamily = UiAssets.AlbertusMTLight,
				FontSize = 15,
				HorizontalAlignment = HorizontalAlignment.Center,
			});

		// ---- Buttons: Reset pair bottom-left, OK/Cancel bottom-right (Designer y=350) ----------
		// Order and x from the Designer: ResetMasteries at 31, ResetAttributes at 189.
		var resetMasteries = MainButton(TQRes.ResetMasteriesButton);
		resetMasteries.Click += (_, _) => { ResetMasteries = true; Accept(); };
		Canvas.SetLeft(resetMasteries, 31); Canvas.SetTop(resetMasteries, 350);
		Body.Children.Add(resetMasteries);

		var resetAttrs = MainButton(TQRes.ResetAttributesButton);
		resetAttrs.Click += (_, _) => DoResetAttributes();
		Canvas.SetLeft(resetAttrs, 189); Canvas.SetTop(resetAttrs, 350);
		Body.Children.Add(resetAttrs);

		var ok = MainButton(TQRes.GlobalOK);
		ok.Click += (_, _) => Accept();
		Canvas.SetLeft(ok, 432); Canvas.SetTop(ok, 350);
		Body.Children.Add(ok);

		var cancel = MainButton(TQRes.GlobalCancel);
		cancel.Click += (_, _) => { Result = null; Close(); };
		Canvas.SetLeft(cancel, 578); Canvas.SetTop(cancel, 350);
		Body.Children.Add(cancel);

		// A character that has never been played has nothing to re-level; the original hides the box
		// entirely in that case (CharacterEditDialog.cs:292-296).
		if (_source.HasBeenInGame == 0)
			_enableLeveling.IsVisible = false;

		ApplyLevelingEnabled();

		// Editing a base attribute SPENDS attribute points, and un-editing refunds them — the
		// original's StatsUpDown_ValueChanged (CharacterEditDialog.cs:339-367). It also refuses a
		// change that would drive the pool negative, which is what stops the editor from handing out
		// free stats.
		foreach (var (box, increment) in new[]
		{
			(_strength, PlayerLevel.AtrributeIncrementPerPoint),
			(_dexterity, PlayerLevel.AtrributeIncrementPerPoint),
			(_intelligence, PlayerLevel.AtrributeIncrementPerPoint),
			(_health, PlayerLevel.HealthAndManaIncrementPerPoint),
			(_mana, PlayerLevel.HealthAndManaIncrementPerPoint),
		})
		{
			var target = box;
			var step = increment;
			target.ValueChanged += (previous, current) => OnAttributeChanged(target, step, previous, current);
		}

		_loaded = true;

		// Changing the level re-derives XP and awards points, as LevelNumericUpDown_ValueChanged does.
		_level.ValueChanged += OnLevelChanged;
	}

	/// <summary>Guards the point-pool bookkeeping against re-entering itself.</summary>
	private bool _adjusting;

	/// <summary>
	/// Port of StatsUpDown_ValueChanged: moving an attribute by one of its increments moves one point
	/// the other way, and a change that would leave the pool negative is rolled back.
	/// </summary>
	private void OnAttributeChanged(NumericBox box, int increment, int previous, int current)
	{
		if (!_loaded || _adjusting || increment <= 0) return;

		int pool = _attrPoints.Value + (previous - current) / increment;

		_adjusting = true;
		try
		{
			if (pool < 0) box.TrySetValue(previous);
			else _attrPoints.TrySetValue(pool);
		}
		finally { _adjusting = false; }
	}

	/// <summary>
	/// Port of LevelNumericUpDown_ValueChanged: the new level sets XP to one past that level's
	/// minimum, and the difference in levels awards (or removes) attribute and skill points at the
	/// domain's per-level rates. Both awards are clamped to the spinner bounds, as in the original.
	/// </summary>
	private void OnLevelChanged(int previous, int current)
	{
		if (!_loaded) return;

		_xp.Text = (PlayerLevel.GetLevelMinXP(current) + 1).ToString();

		int levels = current - previous;
		_attrPoints.TrySetValue(_attrPoints.Value + levels * PlayerLevel.AtrributePointsPerLevel);
		_skillPoints.TrySetValue(_skillPoints.Value + levels * PlayerLevel.SkillPointsPerLevel);
	}

	/// <summary>
	/// Port of the mustResetAttributes branch of UpdatePlayerInfo: everything drops to the domain
	/// minimums and the points that were invested come back into the pool, divided by the same
	/// per-point increments used to spend them.
	/// </summary>
	private void DoResetAttributes()
	{
		int refunded = _source.AttributesPoints
			+ (_source.BaseStrength - PlayerLevel.MinStrength) / PlayerLevel.AtrributeIncrementPerPoint
			+ (_source.BaseDexterity - PlayerLevel.MinDexterity) / PlayerLevel.AtrributeIncrementPerPoint
			+ (_source.BaseIntelligence - PlayerLevel.MinIntelligence) / PlayerLevel.AtrributeIncrementPerPoint
			+ (_source.BaseHealth - PlayerLevel.MinHealth) / PlayerLevel.HealthAndManaIncrementPerPoint
			+ (_source.BaseMana - PlayerLevel.MinMana) / PlayerLevel.HealthAndManaIncrementPerPoint;

		// The refund is computed in one go above, so the per-box bookkeeping must not also fire.
		_adjusting = true;
		try
		{
			_strength.TrySetValue(PlayerLevel.MinStrength);
			_dexterity.TrySetValue(PlayerLevel.MinDexterity);
			_intelligence.TrySetValue(PlayerLevel.MinIntelligence);
			_health.TrySetValue(PlayerLevel.MinHealth);
			_mana.TrySetValue(PlayerLevel.MinMana);
			_attrPoints.TrySetValue(refunded);
		}
		finally { _adjusting = false; }
	}

	private void ApplyLevelingEnabled()
	{
		bool on = _enableLeveling?.IsChecked == true;
		if (_level is not null) _level.IsEnabled = on;
		if (_xp is not null) _xp.IsEnabled = on;
		if (_difficulty is not null) _difficulty.IsEnabled = on;
	}

	/// <summary>
	/// Build the edited PlayerInfo the way UpdatePlayerInfo does, including the mastery allowance
	/// that follows from the level (none below 2, one below 8, two above).
	/// </summary>
	private void Accept()
	{
		// Built fresh and copied field by field, exactly as UpdatePlayerInfo does — the skill list and
		// money come across untouched, everything else from the form.
		var edited = _blank();
		edited.SkillRecordList.AddRange(_source.SkillRecordList);
		edited.Money = _source.Money > 0 ? _source.Money : 0;

		edited.CurrentLevel = _level.Value;
		edited.MasteriesAllowed = edited.CurrentLevel < 2 ? 0 : edited.CurrentLevel < 8 ? 1 : 2;

		if (int.TryParse(_xp.Text?.Trim(), out var xp)) edited.CurrentXP = xp;

		edited.DifficultyUnlocked = _enableLeveling.IsChecked == true
			? Math.Max(0, _difficulty.SelectedIndex)
			: _source.DifficultyUnlocked;

		edited.SkillPoints = _skillPoints.Value;
		edited.AttributesPoints = _attrPoints.Value;
		edited.BaseStrength = _strength.Value;
		edited.BaseDexterity = _dexterity.Value;
		edited.BaseIntelligence = _intelligence.Value;
		edited.BaseHealth = _health.Value;
		edited.BaseMana = _mana.Value;

		// UpdateMoneySituation (CharacterEditDialog.cs:80-95): unlocking a harder difficulty carries a
		// money floor, because the game's own progression would have left the character with at least
		// that much by the time it got there. Only applied when the difficulty actually changed.
		if (edited.DifficultyUnlocked != _source.DifficultyUnlocked)
		{
			if (edited.DifficultyUnlocked == 1 && edited.Money < 5_000_000) edited.Money = 5_000_000;
			if (edited.DifficultyUnlocked == 2 && edited.Money < 7_500_000) edited.Money = 7_500_000;
		}

		Result = edited;
		Close();
	}

	// ---- small builders ------------------------------------------------------------------------

	private NumericBox AttrRow(SettingsGroupBox group, string caption, int min, int step, int value)
	{
		var box = new NumericBox(min, int.MaxValue, step) { Width = 65 };
		box.TrySetValue(value);
		LabelledRow(group, caption, box, alignRight: true);
		return box;
	}

	private NumericBox LevelRow(SettingsGroupBox group, string caption, int min, int max, int step, int value)
	{
		var box = new NumericBox(min, max, step) { Width = 160 };
		box.TrySetValue(value);
		LabelledRow(group, caption, box, alignRight: true);
		return box;
	}

	// alignRight: the Base Attributes labels are MiddleRight in the Designer (strengthLabel etc.),
	// the Leveling labels MiddleLeft.
	private static void LabelledRow(SettingsGroupBox group, string caption, Control field, bool alignRight = false)
	{
		var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 6) };
		row.Children.Add(new TextBlock
		{
			Text = caption,
			Foreground = Brushes.White,
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			Width = 110,
			TextAlignment = alignRight ? TextAlignment.Right : TextAlignment.Left,
			VerticalAlignment = VerticalAlignment.Center,
		});
		row.Children.Add(field);
		group.Content.Children.Add(row);
	}

	private static SkinButton MainButton(string caption)
		=> new(UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
			caption, fontSize: 16, font: UiAssets.AlbertusMTLight)
		{ Width = 137, Height = 30 };
}
