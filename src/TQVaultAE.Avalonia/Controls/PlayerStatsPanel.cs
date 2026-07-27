using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Application;
using TQVaultAE.Application.Contracts.Services;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// The character info panel shown on the Equipment tab — StashPanel.DisplayPlayerInfo() in the
/// original. 23 rows in a two-column 60%/40% grid (label right-aligned White, value left-aligned
/// YellowGreen #9ACD32), 7.5pt (=10px) in the SYSTEM font: the original builds the row font from
/// the form's inherited Font family (new Font(this.Font.FontFamily, 7.5f)), which no code replaces
/// with Albertus — so the stats render in the default UI font. Row margin (0,0,0,1) as the original.
/// </summary>
public sealed class PlayerStatsPanel : UserControl
{
	private static readonly IBrush LabelBrush = Brushes.White;
	private static readonly IBrush ValueBrush = new SolidColorBrush(Color.FromRgb(154, 205, 50)); // YellowGreen

	private ITranslationService _tr;

	public PlayerStatsPanel(PlayerInfo pi, ITranslationService tr = null)
	{
		Width = 186;
		// The original rows render in the FORM's font — the system UI font (Segoe UI 7.5pt, measured
		// on the running original), NOT Albertus. Our window sets Albertus globally, so override back
		// to the platform default here.
		FontFamily = FontFamily.Default;
		_tr = tr;

		// UseLayoutRounding OFF is load-bearing, not a tweak. Layout rounding sizes each Auto row UP
		// to a whole pixel, and a text measurement that overshoots 13 by a hair therefore promotes
		// the row to 14. Every row carries the same overshoot, so the error is not a one-off — it
		// ACCUMULATES one pixel per row down the list: measured at 14px against the original's 13,
		// the top rows lined up and "Critical Hits Recv" sat 22px low. Rounding belongs at the single
		// root LayoutTransformControl that maps design units to device pixels, applied once, not
		// per row (measured here: DesiredSize 13, row 14, RenderScaling 1, UIScale 1).
		var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch, UseLayoutRounding = false };
		grid.ColumnDefinitions.Add(new ColumnDefinition(60, GridUnitType.Star));
		grid.ColumnDefinitions.Add(new ColumnDefinition(40, GridUnitType.Star));

		var rows = BuildRows(pi);
		for (int i = 0; i < rows.Count; i++)
			grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

		for (int i = 0; i < rows.Count; i++)
		{
			var (label, value) = rows[i];

			// Measured on the running original: every row label is 12px tall (Segoe UI 7.5pt AutoSize)
			// with a 1px bottom margin — a fixed 13px row pitch. LineHeight pins ours to the same.
			var lbl = new TextBlock
			{
				Text = label,
				Foreground = LabelBrush,
				FontSize = 10,
				Height = 12,   // AutoSize label height measured on the running original; pins the 13px row pitch
				TextAlignment = TextAlignment.Right,
				HorizontalAlignment = HorizontalAlignment.Right,
				// (0,0,0,1) as the original + 3px right: WinForms AutoSize labels carry ~3px of
				// TextRenderer measurement padding that keeps the two columns from touching.
				Margin = new Thickness(0, 0, 3, 1),
			};
			Grid.SetColumn(lbl, 0);
			Grid.SetRow(lbl, i);
			grid.Children.Add(lbl);

			var val = new TextBlock
			{
				Text = value,
				Foreground = ValueBrush,
				FontSize = 10,
				Height = 12,
				TextAlignment = TextAlignment.Left,
				HorizontalAlignment = HorizontalAlignment.Left,
				Margin = new Thickness(0, 0, 0, 1),
			};
			Grid.SetColumn(val, 1);
			Grid.SetRow(val, i);
			grid.Children.Add(val);
		}

		Content = grid;
	}

	private List<(string, string)> BuildRows(PlayerInfo pi)
	{
		// Values are the RAW .ToString() numbers, exactly as DisplayPlayerInfo builds them — no
		// thousand separators, and Time Played is the plain PlayTimeInSeconds value.
		return new List<(string, string)>
		{
			("Level", pi.CurrentLevel.ToString()),
			("Class", ClassName(pi)),
			("Masteries", Masteries(pi)),
			("XP", pi.CurrentXP.ToString()),
			("Difficulty", Difficulty(pi.DifficultyUnlocked)),
			("Money", pi.Money.ToString()),
			("Skill Points", pi.SkillPoints.ToString()),
			("Attribute Points", pi.AttributesPoints.ToString()),
			("Strength", pi.CalculatedStrength.ToString()),
			("Dexterity", pi.CalculatedDexterity.ToString()),
			("Intelligence", pi.CalculatedIntelligence.ToString()),
			("Health", pi.CalculatedHealth.ToString()),
			("Mana", pi.CalculatedMana.ToString()),
			("Time Played", pi.PlayTimeInSeconds.ToString()),
			("Deaths", pi.NumberOfDeaths.ToString()),
			("Kills", pi.NumberOfKills.ToString()),
			("XP From Kills", pi.ExperienceFromKills.ToString()),
			("Health Pots Used", pi.HealthPotionsUsed.ToString()),
			("Mana Pots Used", pi.ManaPotionsUsed.ToString()),
			("Hits Recv", pi.NumHitsReceived.ToString()),
			("Hits Inflicted", pi.NumHitsInflicted.ToString()),
			("Critical Hits", pi.CriticalHitsInflicted.ToString()),
			("Critical Hits Recv", pi.CriticalHitsReceived.ToString()),
		};
	}

	/// <summary>Character class name, translated from the save's xtag via the game text (TranslateXTag).</summary>
	private string ClassName(PlayerInfo pi)
	{
		if (string.IsNullOrEmpty(pi.Class)) return "-";
		if (_tr is not null && _tr.TryTranslateXTag(pi.Class, out var t, removeAllTQTags: true, doCleanup: true) && !string.IsNullOrWhiteSpace(t))
			return t;
		return pi.Class;
	}

	/// <summary>Combined mastery name(s), translated from the class xtag (TranslateMastery).</summary>
	private string Masteries(PlayerInfo pi)
	{
		if (_tr is not null && !string.IsNullOrEmpty(pi.Class))
		{
			try
			{
				var m = _tr.TranslateMastery(pi.Class);
				if (!string.IsNullOrWhiteSpace(m)) return m;
			}
			catch { /* fall through to record-name fallback */ }
		}
		var names = pi.ActiveMasteriesRecordNames ?? Array.Empty<string>();
		var cleaned = new List<string>();
		foreach (var n in names)
		{
			var seg = n.Replace('/', '\\');
			int i = seg.LastIndexOf('\\');
			cleaned.Add(i >= 0 ? seg[(i + 1)..] : seg);
		}
		var joined = string.Join(", ", cleaned);
		return string.IsNullOrEmpty(joined) ? "-" : joined;
	}

	private string Difficulty(int d)
	{
		if (_tr is not null)
		{
			try
			{
				var t = _tr.TranslateDifficulty(d);
				if (!string.IsNullOrWhiteSpace(t)) return t;
			}
			catch { /* fall through */ }
		}
		return d switch { 0 => "Normal", 1 => "Epic", 2 => "Legendary", _ => d.ToString() };
	}
}
