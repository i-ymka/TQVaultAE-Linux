using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Application;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Avalonia.SaveGame;
using TQVaultAE.Domain.Entities;
using TQVaultAE.Domain.Helpers;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// The forge: take a base item, give it the prefix, suffix and relics of other items.
///
/// The rules are <see cref="ForgeLogic"/>'s — ported from ForgePanel, verified by --verify-forge.
/// This dialog only collects the five slots and shows why a drop was refused.
///
/// HOW IT DIFFERS FROM THE ORIGINAL, deliberately. The original is a panel that overlays the main
/// window and is filled by dragging items onto it. That drag surface is deeply tied to the WinForms
/// drag pipeline. Here the slots are filled by PICKING from the items you already have, which needs
/// no drag plumbing and cannot leave an item stranded mid-drag. The rules, the modes and the
/// consumption of donors are the original's, unchanged.
/// </summary>
public sealed class ForgeDialog : DialogWindow
{
	private const double W = 620, H = 470;

	private readonly IReadOnlyList<(Item Item, SackCollection Sack, string Label)> _pool;

	private readonly ComboBox _baseCombo, _prefixCombo, _suffixCombo, _relic1Combo, _relic2Combo;
	// God mode lets a slot take ANY of the donor's five properties, which is the whole point of the
	// mode; outside it each slot takes its matching one. These pickers are only enabled there.
	private readonly ComboBox _prefixFrom, _suffixFrom, _relic1From, _relic2From;
	private readonly ComboBox _mode;
	private readonly WinFormsCheckBox _hardcore;
	private readonly WinFormsLabel _message;

	/// <summary>True when the user forged; the caller should repaint and mark things modified.</summary>
	public bool Forged { get; private set; }

	/// <summary>The item that was forged, once <see cref="Forged"/> is set.</summary>
	public Item Result { get; private set; }

	/// <summary>
	/// The sack the forged item lives in. The caller must mark it modified: a forge rewrites the
	/// item IN PLACE and touches no sack, and saving is decided by the SACKS' modified flags
	/// (PlayerCollection.IsModified walks its sacks) — so without this the forge was silently
	/// thrown away on exit unless Hardcore happened to remove a donor and mark a sack that way.
	/// </summary>
	public SackCollection ResultSack { get; private set; }

	/// <summary>
	/// The base item's level requirement lookup. Supplied by the caller because it needs the item
	/// provider; when it is missing that single Game-mode rule is skipped rather than guessed.
	/// </summary>
	private readonly Func<Item, int> _levelOf;

	public ForgeDialog(IReadOnlyList<(Item Item, SackCollection Sack, string Label)> pool, Func<Item, int> levelOf = null, string tinkererName = null)
		: base("Forge", W, H)
	{
		_pool = pool ?? Array.Empty<(Item, SackCollection, string)>();
		_levelOf = levelOf;

		double y = 36;

		// The original's four radios, in its order and with its own (localized) captions and tooltips.
		_mode = Combo(new[] { TQRes.ForgeGameMode, TQRes.ForgeStrictMode, TQRes.ForgeRelaxMode, TQRes.ForgeGodMode }, 0);
		ToolTip.SetTip(_mode, string.Join("\n",
			$"{TQRes.ForgeGameMode}: {TQRes.ForgeGameModeTT}",
			$"{TQRes.ForgeStrictMode}: {TQRes.ForgeStrictModeTT}",
			$"{TQRes.ForgeRelaxMode}: {string.Format(TQRes.ForgeRelaxModeTT, tinkererName ?? "of the Tinkerer")}",
			$"{TQRes.ForgeGodMode}: {TQRes.ForgeGodModeTT}"));
		Row("Mode", _mode, ref y);

		// Hardcore DESTROYS the donor items. The original leaves it OFF (its Designer sets no
		// Checked, ForgePanel.Designer.cs:532-545) and paints the caption red at runtime
		// (ForgePanel.cs:205) precisely because it is the destructive option. It defaults to OFF
		// and the caption is red so the materials are not consumed by accident.
		var tqRed = TQColor.Red.Color();
		_hardcore = new WinFormsCheckBox
		{
			Content = TQRes.GlobalHardcore,
			Foreground = new SolidColorBrush(Color.FromRgb(tqRed.R, tqRed.G, tqRed.B)),
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			Height = WinFormsCheckBox.RowHeight,
			MinHeight = 0,
			IsChecked = false,
		};
		ToolTip.SetTip(_hardcore, TQRes.ForgeHardcoreTT);
		Canvas.SetLeft(_hardcore, 130); Canvas.SetTop(_hardcore, y);
		Body.Children.Add(_hardcore);
		y += 34;

		_baseCombo = Combo(Labels(), -1);
		Row("Base item", _baseCombo, ref y);

		(_prefixCombo, _prefixFrom) = SlotRow("Prefix from", ForgeLogic.Source.Prefix, ref y);
		(_suffixCombo, _suffixFrom) = SlotRow("Suffix from", ForgeLogic.Source.Suffix, ref y);
		(_relic1Combo, _relic1From) = SlotRow("Relic 1 from", ForgeLogic.Source.Relic1, ref y);
		(_relic2Combo, _relic2From) = SlotRow("Relic 2 from", ForgeLogic.Source.Relic2, ref y);

		_mode.SelectionChanged += (_, _) => ApplyModeToPickers();
		ApplyModeToPickers();

		_message = new WinFormsLabel
		{
			Text = string.Empty,
			Foreground = new SolidColorBrush(Color.FromRgb(255, 120, 120)),
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			Width = W - 40,
			Height = 40,
		};
		Canvas.SetLeft(_message, 20); Canvas.SetTop(_message, y + 6);
		Body.Children.Add(_message);

		var forge = MainButton("Forge");
		forge.Click += (_, _) => DoForge();
		Canvas.SetLeft(forge, 160); Canvas.SetTop(forge, H - 52);
		Body.Children.Add(forge);

		var cancel = MainButton(TQRes.GlobalCancel);
		cancel.Click += (_, _) => { Forged = false; Close(); };
		Canvas.SetLeft(cancel, 320); Canvas.SetTop(cancel, H - 52);
		Body.Children.Add(cancel);
	}

	private void DoForge()
	{
		_message.Text = string.Empty;

		var baseItem = Pick(_baseCombo, withNone: false);
		if (baseItem is null)
		{
			_message.Text = "Select a base item.";
			return;
		}

		var mode = (ForgeLogic.Mode)Math.Max(0, _mode.SelectedIndex);

		var prefix = Pick(_prefixCombo, withNone: true);
		var suffix = Pick(_suffixCombo, withNone: true);
		var relic1 = Pick(_relic1Combo, withNone: true);
		var relic2 = Pick(_relic2Combo, withNone: true);

		if (prefix is null && suffix is null && relic1 is null && relic2 is null)
		{
			_message.Text = "Select at least one item to take a property from.";
			return;
		}

		// Every donor is validated the way the original validates a drop — per SLOT, since the rules
		// differ between the prefix/suffix pair and the relics — and the FIRST failure stops the whole
		// forge, so nothing is half-applied.
		var bench = new ForgeLogic.Bench(baseItem, prefix, suffix, relic1, relic2);
		foreach (var (donor, slot) in new[]
		{
			(prefix, ForgeLogic.Source.Prefix),
			(suffix, ForgeLogic.Source.Suffix),
			(relic1, ForgeLogic.Source.Relic1),
			(relic2, ForgeLogic.Source.Relic2),
		})
		{
			if (donor is null) continue;
			if (ReferenceEquals(donor, baseItem))
			{
				_message.Text = "An item cannot take a property from itself.";
				return;
			}

			var verdict = ForgeLogic.CanUseAsDonor(bench, donor, mode, slot, _levelOf);
			if (verdict.Rejected)
			{
				_message.Text = verdict.Reason;
				return;
			}
		}

		// Outside God mode every slot takes its own property, exactly as the original does; in God
		// mode each picker chooses which of the donor's five to take.
		bool god = mode == ForgeLogic.Mode.God;
		ForgeLogic.Merge(baseItem,
			prefix is null ? null : (prefix, god ? SourceOf(_prefixFrom) : ForgeLogic.Source.Prefix),
			suffix is null ? null : (suffix, god ? SourceOf(_suffixFrom) : ForgeLogic.Source.Suffix),
			relic1 is null ? null : (relic1, god ? SourceOf(_relic1From) : ForgeLogic.Source.Relic1),
			relic2 is null ? null : (relic2, god ? SourceOf(_relic2From) : ForgeLogic.Source.Relic2),
			god);

		ForgeLogic.ConsumeDonors(_hardcore.IsChecked == true,
			Pair(prefix), Pair(suffix), Pair(relic1), Pair(relic2));

		Result = baseItem;
		ResultSack = _pool.FirstOrDefault(p => ReferenceEquals(p.Item, baseItem)).Sack;
		Forged = true;
		Close();
	}

	/// <summary>The five properties a God-mode slot may take, in the original's order.</summary>
	private static readonly (string Label, ForgeLogic.Source Source)[] Sources =
	{
		(TQRes.ForgeUseBase, ForgeLogic.Source.Base),
		(TQRes.ForgeUsePrefix, ForgeLogic.Source.Prefix),
		(TQRes.ForgeUseSuffix, ForgeLogic.Source.Suffix),
		(TQRes.ForgeUseRelic1, ForgeLogic.Source.Relic1),
		(TQRes.ForgeUseRelic2, ForgeLogic.Source.Relic2),
	};

	private static ForgeLogic.Source SourceOf(ComboBox picker)
	{
		int i = picker?.SelectedIndex ?? -1;
		return i >= 0 && i < Sources.Length ? Sources[i].Source : ForgeLogic.Source.Base;
	}

	private (ComboBox Donor, ComboBox From) SlotRow(string caption, ForgeLogic.Source natural, ref double y)
	{
		var donor = Combo(LabelsWithNone(), 0);
		donor.Width = 300;

		var from = Combo(Sources.Select(s => s.Label), Array.FindIndex(Sources, s => s.Source == natural));
		from.Width = 142;

		var label = new WinFormsLabel
		{
			Text = caption,
			Foreground = Brushes.White,
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			Width = 110,
		};
		Canvas.SetLeft(label, 20); Canvas.SetTop(label, y + 3);
		Body.Children.Add(label);

		Canvas.SetLeft(donor, 130); Canvas.SetTop(donor, y);
		Body.Children.Add(donor);

		Canvas.SetLeft(from, 438); Canvas.SetTop(from, y);
		Body.Children.Add(from);

		y += 34;
		return (donor, from);
	}

	/// <summary>Only God mode may cross the wires, so the pickers are dead everywhere else.</summary>
	private void ApplyModeToPickers()
	{
		bool god = (ForgeLogic.Mode)Math.Max(0, _mode.SelectedIndex) == ForgeLogic.Mode.God;
		foreach (var picker in new[] { _prefixFrom, _suffixFrom, _relic1From, _relic2From })
			if (picker is not null) picker.IsEnabled = god;
	}

	private (SackCollection, Item) Pair(Item item)
	{
		if (item is null) return (null, null);
		var entry = _pool.FirstOrDefault(p => ReferenceEquals(p.Item, item));
		return (entry.Sack, item);
	}

	private Item Pick(ComboBox combo, bool withNone)
	{
		int i = combo.SelectedIndex;
		if (withNone)
		{
			if (i <= 0) return null;
			i--;
		}
		return i >= 0 && i < _pool.Count ? _pool[i].Item : null;
	}

	private List<string> Labels() => _pool.Select(p => p.Label).ToList();

	private List<string> LabelsWithNone()
	{
		var list = new List<string> { "(none)" };
		list.AddRange(Labels());
		return list;
	}

	private void Row(string caption, Control field, ref double y)
	{
		var label = new WinFormsLabel
		{
			Text = caption,
			Foreground = Brushes.White,
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			Width = 110,
		};
		Canvas.SetLeft(label, 20); Canvas.SetTop(label, y + 3);
		Body.Children.Add(label);

		Canvas.SetLeft(field, 130); Canvas.SetTop(field, y);
		Body.Children.Add(field);

		y += 34;
	}

	private static ComboBox Combo(IEnumerable<string> items, int selected) => new WinFormsComboBox
	{
		Width = 450,
		FontSize = 15,
		FontFamily = UiAssets.AlbertusMTLight,
		ItemsSource = items.ToList(),
		SelectedIndex = selected,
	};

	private static SkinButton MainButton(string caption)
		=> new(UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
			caption, fontSize: 16, font: UiAssets.AlbertusMTLight)
		{ Width = 137, Height = 30 };
}
