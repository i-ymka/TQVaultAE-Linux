using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Domain.Entities;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// Search across everything loaded, driving the original's own filter model. This is a compact front
/// end over <see cref="HighlightFilterValues"/> and <c>IHighlightService</c>, offering everything the
/// shared model can express: text with regex, item type, rarity, origin DLC, the has-prefix /
/// has-suffix / has-relic / has-charm / is-set flags, and the level and attribute-requirement ranges.
///
/// Results are shown the way the original shows highlight hits: matching items shade indigo with a
/// red border in every panel, so the answer appears in place instead of in a separate list.
/// </summary>
public sealed class SearchDialog : DialogWindow
{
	private const double W = 470, H = 700;

	private readonly TextBox _text;
	private readonly WinFormsCheckBox _hasPrefix, _hasSuffix, _hasRelic, _hasCharm, _isSet;
	private readonly Dictionary<Rarity, WinFormsCheckBox> _rarity = new();
	private readonly Dictionary<GameDlc, WinFormsCheckBox> _origin = new();
	/// <summary>Item-class facet, keyed by the class value(s) the filter stores (see <see cref="ItemTypes"/>).</summary>
	private readonly Dictionary<string, WinFormsCheckBox> _types = new();
	private readonly TextBox _minLvl, _maxLvl, _minStr, _maxStr, _minDex, _maxDex, _minInt, _maxInt;

	/// <summary>The query typed by the user; null when the dialog was cancelled.</summary>
	public string Query { get; private set; }

	/// <summary>The assembled filter, or null when no facet was chosen.</summary>
	public HighlightFilterValues Filter { get; private set; }

	/// <summary>
	/// The item-type facet, exactly the twenty-two entries HighlightFilters.InitType builds and in its
	/// order. The value is what goes into <c>HighlightFilterValues.ClassItem</c>; the potions entry
	/// carries THREE classes joined by "|", which the original splits on when it assembles the filter
	/// (HighlightFilters.cs:348) — so the split is part of the contract, not a formatting choice.
	/// The label comes from the game's own text via the class tag, with the same trims the original
	/// applies, and falls back to the raw class when no translation is available.
	/// </summary>
	private static readonly (string Value, string Tag, char[] Trim)[] ItemTypes =
	{
		(Item.ICLASS_HEAD, null, new[] { ' ', ':' }),
		(Item.ICLASS_FOREARM, null, new[] { ' ', ':' }),
		(Item.ICLASS_UPPERBODY, null, new[] { ' ', ':' }),
		(Item.ICLASS_LOWERBODY, null, new[] { ' ', ':' }),
		(Item.ICLASS_AXE, null, null),
		(Item.ICLASS_MACE, null, null),
		(Item.ICLASS_SWORD, null, null),
		(Item.ICLASS_SHIELD, null, null),
		(Item.ICLASS_RANGEDONEHAND, null, null),
		(Item.ICLASS_BOW, null, null),
		(Item.ICLASS_SPEAR, null, null),
		(Item.ICLASS_STAFF, null, new[] { ' ', ':' }),
		(Item.ICLASS_AMULET, null, null),
		(Item.ICLASS_RING, null, null),
		(Item.ICLASS_ARTIFACT, null, null),
		(Item.ICLASS_FORMULA, null, null),
		(Item.ICLASS_RELIC, null, null),
		(Item.ICLASS_CHARM, null, null),
		(Item.ICLASS_SCROLL, null, null),
		// Potions: mana + health + eternal scroll under one entry, labelled by its own tag.
		(Item.ICLASS_POTIONMANA + "|" + Item.ICLASS_POTIONHEALTH + "|" + Item.ICLASS_SCROLL_ETERNAL, "tagTutorialTip14Title", null),
		(Item.ICLASS_QUESTITEM, null, null),
		(Item.ICLASS_EQUIPMENT, null, new[] { ' ', '~' }),
		(Item.ICLASS_DYE, null, null),
	};

	public SearchDialog(string initialQuery, TQVaultAE.Application.Contracts.Services.ITranslationService translations = null)
		: base("Search", W, H)
	{
		double y = 34;

		Body.Children.Add(At(Label("Text (regular expressions supported)"), 14, y));
		y += 22;
		_text = Field(424);
		_text.Text = initialQuery ?? string.Empty;
		Body.Children.Add(At(_text, 14, y));
		y += 38;

		// Flags — the model's simple booleans.
		Body.Children.Add(At(Label("Item has"), 14, y));
		y += 22;
		_hasPrefix = Check("Prefix");
		_hasSuffix = Check("Suffix");
		_hasRelic = Check("Relic");
		_hasCharm = Check("Charm");
		_isSet = Check("Is a set item");
		Body.Children.Add(At(Row(_hasPrefix, _hasSuffix, _hasRelic, _hasCharm), 14, y));
		y += 26;
		Body.Children.Add(At(_isSet, 14, y));
		y += 34;

		// Item type — the original's Types checked-list (HighlightFilters.InitType). Scrolls inside a
		// fixed box so the twenty-two entries do not push the rest of the dialog off the screen.
		Body.Children.Add(At(Label("Type"), 14, y));
		y += 22;
		var typeWrap = new WrapPanel { Width = 404, Orientation = Orientation.Horizontal };
		foreach (var (value, tag, trim) in ItemTypes)
		{
			var cb = Check(TypeLabel(translations, value, tag, trim));
			cb.Width = 134;
			_types[value] = cb;
			typeWrap.Children.Add(cb);
		}
		Body.Children.Add(At(new ScrollViewer
		{
			Width = 424,
			Height = 118,
			HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
			VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
			Content = typeWrap,
		}, 14, y));
		y += 130;

		// Rarity — EVERY value, NoGear included. Many items report NoGear, so omitting it would hide
		// them from rarity search entirely.
		Body.Children.Add(At(Label("Rarity"), 14, y));
		y += 22;
		var rarityRow = new WrapPanel { Width = 424, Orientation = Orientation.Horizontal };
		foreach (var r in Enum.GetValues<Rarity>())
		{
			var cb = Check(r == Rarity.NoGear ? "Not gear" : r.ToString());
			cb.Width = 105;
			_rarity[r] = cb;
			rarityRow.Children.Add(cb);
		}
		Body.Children.Add(At(rarityRow, 14, y));
		y += 56;

		// Origin — which game or expansion the item comes from.
		Body.Children.Add(At(Label("Origin"), 14, y));
		y += 22;
		var originRow = new WrapPanel { Width = 424, Orientation = Orientation.Horizontal };
		foreach (GameDlc d in Enum.GetValues<GameDlc>())
		{
			var cb = Check(d.ToString());
			cb.Width = 141;
			_origin[d] = cb;
			originRow.Children.Add(cb);
		}
		Body.Children.Add(At(originRow, 14, y));
		y += 56;

		// Ranges. Blank means "no bound", which is how the model reads a zero.
		Body.Children.Add(At(Label("Ranges (leave blank for no limit)"), 14, y));
		y += 22;
		(_minLvl, _maxLvl) = RangeRow("Level", 14, y); y += 26;
		(_minStr, _maxStr) = RangeRow("Strength", 14, y); y += 26;
		(_minDex, _maxDex) = RangeRow("Dexterity", 14, y); y += 26;
		(_minInt, _maxInt) = RangeRow("Intelligence", 14, y); y += 34;

		var search = MainButton("Search");
		search.Click += (_, _) => Accept();
		Body.Children.Add(At(search, 88, H - 52));

		var cancel = MainButton(TQRes.GlobalCancel);
		cancel.Click += (_, _) => { Query = null; Filter = null; Close(); };
		Body.Children.Add(At(cancel, 245, H - 52));
	}

	private void Accept()
	{
		Query = _text.Text?.Trim();

		var f = new HighlightFilterValues
		{
			HavingPrefix = _hasPrefix.IsChecked == true,
			HavingSuffix = _hasSuffix.IsChecked == true,
			HavingRelic = _hasRelic.IsChecked == true,
			HavingCharm = _hasCharm.IsChecked == true,
			IsSetItem = _isSet.IsChecked == true,
			Rarity = _rarity.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList(),
			Origin = _origin.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList(),
			// MUST be a list, never null: FindHighlight calls ClassItem.Any() unguarded
			// (HighlightService.cs:149) and a null here throws ArgumentNullException. The potions
			// entry contributes three classes, which is why this flattens on "|" the way the original
			// does (HighlightFilters.cs:348).
			ClassItem = _types.Where(kv => kv.Value.IsChecked == true)
				.SelectMany(kv => kv.Key.Split('|'))
				.ToList(),
			MinLvl = Num(_minLvl), MaxLvl = Num(_maxLvl),
			MinStr = Num(_minStr), MaxStr = Num(_maxStr),
			MinDex = Num(_minDex), MaxDex = Num(_maxDex),
			MinInt = Num(_minInt), MaxInt = Num(_maxInt),
		};

		// The service only looks at the min/max blocks when these are set, mirroring the original's
		// "Min requirement" / "Max requirement" toggles.
		f.MinRequierement = f.MinLvl != 0 || f.MinStr != 0 || f.MinDex != 0 || f.MinInt != 0;
		f.MaxRequierement = f.MaxLvl != 0 || f.MaxStr != 0 || f.MaxDex != 0 || f.MaxInt != 0;

		bool anyFacet = f.HavingPrefix || f.HavingSuffix || f.HavingRelic || f.HavingCharm || f.IsSetItem
			|| f.Rarity.Count > 0 || f.Origin.Count > 0 || f.ClassItem.Count > 0
			|| f.MinRequierement || f.MaxRequierement;

		Filter = anyFacet ? f : null;
		Close();
	}

	private static int Num(TextBox box)
		=> int.TryParse(box.Text?.Trim(), out var v) && v > 0 ? v : 0;

	/// <summary>
	/// The label for one item-type entry: the game's own translated name for that item class, trimmed
	/// the way the original trims it. Falls back to the raw class value, so an untranslatable entry
	/// is still tickable rather than blank.
	/// </summary>
	private static string TypeLabel(TQVaultAE.Application.Contracts.Services.ITranslationService tr,
		string value, string tag, char[] trim)
	{
		string label = null;
		try
		{
			var xtag = tag ?? Item.GetClassTagName(value);
			if (tr is not null && !string.IsNullOrEmpty(xtag)) label = tr.TranslateXTag(xtag);
		}
		catch { label = null; }

		if (string.IsNullOrWhiteSpace(label))
			label = value.Split('|')[0];

		return trim is null ? label.Trim() : label.Trim(trim);
	}

	private static T At<T>(T c, double x, double y) where T : Control
	{
		Canvas.SetLeft(c, x); Canvas.SetTop(c, y);
		return c;
	}

	private (TextBox Min, TextBox Max) RangeRow(string caption, double x, double y)
	{
		Body.Children.Add(At(Label(caption), x, y + 3));
		var min = Field(64); var max = Field(64);
		Body.Children.Add(At(Label("min"), x + 150, y + 3));
		Body.Children.Add(At(min, x + 185, y));
		Body.Children.Add(At(Label("max"), x + 262, y + 3));
		Body.Children.Add(At(max, x + 300, y));
		return (min, max);
	}

	private static StackPanel Row(params Control[] children)
	{
		var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
		foreach (var c in children) sp.Children.Add(c);
		return sp;
	}

	private static WinFormsLabel Label(string text) => new()
	{
		Text = text,
		Foreground = Brushes.White,
		FontSize = 15,
		FontFamily = UiAssets.AlbertusMTLight,
	};

	private static WinFormsCheckBox Check(string text) => new()
	{
		Content = text,
		Foreground = Brushes.White,
		FontSize = 15,
		FontFamily = UiAssets.AlbertusMTLight,
		Height = WinFormsCheckBox.RowHeight,
		MinHeight = 0,
		VerticalContentAlignment = VerticalAlignment.Center,
	};

	private static TextBox Field(double width) => new WinFormsTextBox
	{
		Width = width,
		Height = 24,
		FontSize = 15,
		FontFamily = UiAssets.AlbertusMTLight,
	};

	private static SkinButton MainButton(string caption)
		=> new(UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
			caption, fontSize: 16, font: UiAssets.AlbertusMTLight)
		{ Width = 137, Height = 30 };
}
