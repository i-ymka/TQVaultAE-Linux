using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Domain.Entities;
using TQVaultAE.Domain.Helpers;
using TQVaultAE.Domain.Results;
using AvColor = Avalonia.Media.Color;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// Builds the hover tooltip for an item — a 1:1 port of the original ItemTooltip.FillToolTip()
/// (classic display) with the exact Designer chrome: outer 1px DarkGray edge (form BackColor +
/// Padding 1), #0A0A0A body with 2px padding, opacity 0.9; every row is Albertus MT Light 10pt
/// (=13.33px) with TQ color-tag parsing, TOOLTIPSPACER blank rows and 3px DarkGray TOOLTIPDELIM
/// dividers (BaseTooltip.MakeRow).
/// </summary>
public static class ItemTooltipBuilder
{
	/// <summary>
	/// USettings.EnableDetailedTooltipView, kept in sync by the settings dialog. Static for the same
	/// reason as SackPanelControl.UserAlpha: the original reads USettings straight from the tooltip
	/// build, which has no other route to the settings here.
	/// </summary>
	public static bool DetailedView { get; set; }

	private const string TOOLTIPDELIM = "TOOLTIPDELIM";
	private const string TOOLTIPSPACER = "TOOLTIPSPACER";
	private const double RowFontSize = 10.0 * 4 / 3;   // WinForms 10pt -> px

	public static Control Build(Item item, ToFriendlyNameResult fr, ITranslationService tr = null)
	{
		var stack = new StackPanel { Spacing = 0 };
		void Row(string text = TOOLTIPSPACER, System.Drawing.Color? fg = null, bool bold = false)
			=> AddRow(stack, text, fg, bold);

		var descColor = item.ExtractTextColorOrItemColor(fr.BaseItemInfoDescription);

		// Fullname
		Row(fr.FullName, descColor, bold: true);

		// Thrown
		if (fr.Item.IsThrownWeapon)
			Row(fr.BaseItemInfoStyle);

		// Artifact Level
		if (fr.Item.IsArtifact)
			Row(fr.ArtifactClass);

		// Relic Completion
		if (fr.Item.IsRelicOrCharm)
			Row(fr.RelicCompletionFormat, descColor);

		// Recipe Label
		if (fr.Item.IsFormulae)
			Row(fr.ArtifactRecipe);

		// Flavor text
		if (fr.FlavorText.Any())
		{
			foreach (var str in fr.FlavorText) Row(str);
			Row(TOOLTIPSPACER);
		}

		// Required Reagents
		if (fr.Item.IsFormulae)
		{
			Row(TOOLTIPSPACER);
			Row(fr.FormulaeFormat);
		}

		// Attributes. USettings.EnableDetailedTooltipView (ItemTooltip.cs:230) picks between two
		// layouts: the classic flat list, or a grouped one where each origin gets a spacer and a bold
		// caption built from that group's own description line. Note the group ORDER differs between
		// them — detailed is prefix / base / suffix, classic is base / prefix / suffix.
		if (DetailedView)
		{
			// InsertAfterColorPrefix keeps the game's colour tag first, so the label inherits the
			// group's colour; a description with no tag falls back to the relic colour.
			string Caption(string tqText, string label)
			{
				tqText = tqText.InsertAfterColorPrefix($"{label} : ");
				return tqText.HasColorPrefix() ? tqText : $"{ItemStyle.Relic.TQColor().ColorTag()}{tqText}";
			}

			if (fr.PrefixAttributes.Any())
			{
				Row(TOOLTIPSPACER);
				Row(Caption(fr.PrefixInfoDescription, TQRes.ItemPropertiesLabelPrefixProperties), bold: true);
				foreach (var str in fr.PrefixAttributes) Row(str);
			}
			if (fr.BaseAttributes.Any())
			{
				Row(TOOLTIPSPACER);
				Row(Caption(fr.BaseItemInfoDescription, TQRes.ItemPropertiesLabelBaseItemProperties), bold: true);
				foreach (var str in fr.BaseAttributes) Row(str);
			}
			if (fr.SuffixAttributes.Any())
			{
				Row(TOOLTIPSPACER);
				Row(Caption(fr.SuffixInfoDescription, TQRes.ItemPropertiesLabelSuffixProperties), bold: true);
				foreach (var str in fr.SuffixAttributes) Row(str);
			}
		}
		else
		{
			foreach (var str in fr.BaseAttributes) Row(str);
			foreach (var str in fr.PrefixAttributes) Row(str);
			foreach (var str in fr.SuffixAttributes) Row(str);
		}

		// formula Artifact Details goes after formula attributes
		if (fr.FormulaeArtifactAttributes.Any())
		{
			Row(TOOLTIPSPACER);
			Row(fr.FormulaeArtifactName, descColor, bold: true);
			Row(fr.FormulaeArtifactClass, ItemStyle.Broken.TQColor().Color());
			foreach (var str in fr.FormulaeArtifactAttributes) Row(str);
		}

		// Relic attributes after items attributes with delimiter
		var relicColor = ItemStyle.Relic.TQColor().Color();
		if (fr.Item.HasRelicOrCharm)
		{
			if (fr.Relic1Attributes.Any())
			{
				Row(TOOLTIPDELIM);
				Row(fr.RelicInfo1Description, relicColor, bold: true);          // Name
				Row(fr.RelicInfo1CompletionResolved, relicColor);               // Completion label
				foreach (var str in fr.Relic1Attributes) Row(str);
				Row(fr.RelicInfo1CompletionBonusResolved, relicColor);          // Bonus Completion label
				foreach (var str in fr.RelicBonus1Attributes) Row(str);
			}
			if (fr.Relic2Attributes.Any())
			{
				Row(TOOLTIPDELIM);
				Row(fr.RelicInfo2Description, relicColor, bold: true);
				Row(fr.RelicInfo2CompletionResolved, relicColor);
				foreach (var str in fr.Relic2Attributes) Row(str);
				Row(fr.RelicInfo2CompletionBonusResolved, relicColor);
				foreach (var str in fr.RelicBonus2Attributes) Row(str);
			}
		}
		else if (fr.Item.IsArtifact)
		{
			if (fr.RelicBonus1Attributes.Any())
			{
				Row(TOOLTIPSPACER);
				Row(fr.ArtifactBonus, relicColor);
				foreach (var str in fr.RelicBonus1Attributes) Row(str);
			}
		}
		else if (fr.Item.IsRelicOrCharm)
		{
			if (fr.RelicBonus1Attributes.Any())
			{
				Row(TOOLTIPSPACER);
				Row(fr.RelicBonusTitle, relicColor);
				foreach (var str in fr.RelicBonus1Attributes) Row(str);
			}
		}

		Row(TOOLTIPDELIM);

		// Add the item seed
		Row(fr.ItemSeed, ItemStyle.Broken.TQColor().Color());

		// DLC clause
		if (tr is not null)
		{
			if (fr.Item.IsAtlantis) Row(tr.ItemAtlantis, TQColor.Green.Color());
			else if (fr.Item.IsEmbers) Row(tr.ItemEmbers, TQColor.Green.Color());
			else if (fr.Item.IsRagnarok) Row(tr.ItemRagnarok, TQColor.Green.Color());
			else if (fr.Item.IsImmortalThrone) Row(tr.ItemIT, TQColor.Green.Color());
		}

		// ItemSet
		if (fr.ItemSet?.setMembers.Any() ?? false)
		{
			Row(TOOLTIPDELIM);
			foreach (var str in fr.ItemSet.Translations) Row(str.Value);
		}

		if (fr.Requirements.Any())
		{
			Row(TOOLTIPDELIM);
			foreach (var str in fr.Requirements) Row(str, ItemStyle.Broken.TQColor().Color());
		}

		// Chrome: form BackColor DarkGray + Padding 1 = 1px DarkGray edge; flow panel #0A0A0A,
		// FixedSingle border, Padding 2; Opacity 0.9 (ItemTooltip.Designer.cs).
		return new Border
		{
			Background = new SolidColorBrush(AvColor.FromRgb(10, 10, 10)),
			BorderBrush = new SolidColorBrush(TQColor.DarkGray.Color().ToAvalonia()),
			BorderThickness = new Thickness(1),
			Padding = new Thickness(4, 3),
			Opacity = 0.9,
			Child = stack,
		};
	}

	/// <summary>BaseTooltip.MakeRow: spacer, 3px DarkGray delimiter, or a TQ-tag-colored text row
	/// (default White, leading/mid tags switch runs, {^N} = newline), Albertus MT Light 10pt.</summary>
	private static void AddRow(StackPanel stack, string text, System.Drawing.Color? fg, bool bold)
	{
		text ??= string.Empty;

		if (text == TOOLTIPSPACER)
		{
			stack.Children.Add(new TextBlock { Text = " ", FontSize = RowFontSize });
			return;
		}

		if (text == TOOLTIPDELIM)
		{
			stack.Children.Add(new Border
			{
				Background = new SolidColorBrush(TQColor.DarkGray.Color().ToAvalonia()),
				Height = 3,
				Margin = new Thickness(2, 3, 2, 3),
			});
			return;
		}

		text = text.Replace(StringHelper.TQNewLineTag, "\n");
		var def = fg?.ToAvalonia() ?? Colors.White;   // MakeSingleColorLabel default = TQColor.White

		var tb = new TextBlock
		{
			FontSize = RowFontSize,
			TextWrapping = TextWrapping.Wrap,
			FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
			HorizontalAlignment = HorizontalAlignment.Left,
		};
		foreach (var run in TQColorConverter.ParseLine(text, def))
			tb.Inlines!.Add(new Run(run.Text) { Foreground = new SolidColorBrush(run.Color) });

		stack.Children.Add(tb);
	}

	/// <summary>
	/// The found-items summary — port of FoundResultsTooltip.FillToolTip. Same grouping and colours
	/// as the bag summary ("N x Name", sorted, in the item's own colour), and the same guard: past
	/// 250 results it refuses to draw a list and says so, because the tooltip stops being readable
	/// long before that and the search needs narrowing.
	/// </summary>
	public static Control BuildResultsSummary(IReadOnlyList<ToFriendlyNameResult> results)
	{
		var stack = new StackPanel { Spacing = 0 };

		if (results is null || results.Count == 0)
			AddRow(stack, "<EMPTY>", ItemStyle.Broken.Color(), bold: false);
		else if (results.Count > 250)
			AddRow(stack, TQVaultAE.Presentation.Resources.SearchTooManyResultToDisplay,
				ItemStyle.Broken.Color(), bold: false);
		else
		{
			var friendlylist = results
				.OrderBy(d => d.FullNameBagTooltipClean)
				.GroupBy(d => d.FullNameBagTooltip)
				.Select(g => new
				{
					FullName = g.Key.InsertAfterColorPrefix($"{g.Count()} x "),
					Data = g.First()
				});

			foreach (var item in friendlylist)
				AddRow(stack, item.FullName,
					item.Data.Item.ExtractTextColorOrItemColor(item.Data.BaseItemInfoDescription), bold: false);
		}

		return Chrome(stack);
	}

	/// <summary>A bag tab's custom label — port of BagButtonLabelTooltip, shown when one is set.</summary>
	public static Control BuildLabelTooltip(string label)
	{
		if (string.IsNullOrWhiteSpace(label)) return null;
		var stack = new StackPanel { Spacing = 0 };
		AddRow(stack, label, TQColor.White.Color(), bold: false);
		return Chrome(stack);
	}

	/// <summary>The shared tooltip chrome (BagButtonTooltip.Designer matches ItemTooltip.Designer).</summary>
	private static Control Chrome(Control content)
		=> new Border
		{
			Background = new SolidColorBrush(AvColor.FromRgb(10, 10, 10)),
			BorderBrush = new SolidColorBrush(TQColor.DarkGray.Color().ToAvalonia()),
			BorderThickness = new Thickness(1),
			Padding = new Thickness(4, 3),
			Opacity = 0.9,
			Child = content,
		};

	/// <summary>
	/// Bag-contents summary for a bag/stash tab tooltip — port of BagButtonTooltip.FillSackToolTip():
	/// empty sack → "&lt;EMPTY&gt;" in ItemStyle.Broken color; otherwise one row per distinct item,
	/// "N x " inserted after the color prefix, ordered by clean name, colored by the item's text/style
	/// color. Rows use the original 10pt (=13.33px) regular font. Returns null when there is no sack.
	/// </summary>
	public static Control BuildSackSummary(SackCollection sack, Func<Item, ToFriendlyNameResult> getNames)
	{
		if (sack is null) return null;

		var stack = new StackPanel { Spacing = 0 };

		if (sack.IsEmpty)
			AddRow(stack, "<EMPTY>", ItemStyle.Broken.Color(), bold: false);
		else
		{
			var friendlylist = sack
				.Where(i => !RecordId.IsNullOrEmpty(i.BaseItemId))   // skip empty items
				.Select(i => getNames(i))
				.OrderBy(d => d.FullNameBagTooltipClean)
				.GroupBy(d => d.FullNameBagTooltip)
				.Select(g => new
				{
					FullName = g.Key.InsertAfterColorPrefix($"{g.Count()} x "),
					Data = g.First()
				});

			foreach (var item in friendlylist)
			{
				var color = item.Data.Item.ExtractTextColorOrItemColor(item.Data.BaseItemInfoDescription);
				AddRow(stack, item.FullName, color, bold: false);
			}
		}

		// Same chrome as the item tooltip (BagButtonTooltip.Designer matches ItemTooltip.Designer).
		return new Border
		{
			Background = new SolidColorBrush(AvColor.FromRgb(10, 10, 10)),
			BorderBrush = new SolidColorBrush(TQColor.DarkGray.Color().ToAvalonia()),
			BorderThickness = new Thickness(1),
			Padding = new Thickness(4, 3),
			Opacity = 0.9,
			Child = stack,
		};
	}
}
