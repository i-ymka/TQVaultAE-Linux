using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Domain.Entities;
using TQVaultAE.Domain.Helpers;
using TQVaultAE.Domain.Results;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// "Item Properties" — port of the original's ItemProperties form. Three columns of attribute
/// rows (base item / prefix / suffix), each column hidden when the item has none, above a
/// "Filter Extra Info" switch that re-reads the properties with extra scopes filtered out.
///
/// Geometry from its Designer: client 944x461, name label at 15,30, the three column headers at
/// y=101 (x 12 / 324 / 655), the three grids at y=123 (x 12 / 327 / 655) 292x269 for the first two
/// and 262x269 for the last, the filter check at 763,42 and OK at 781,419 137x30.
///
/// The property text itself is NOT rebuilt: it comes from
/// <c>IItemProvider.GetFriendlyNames(item, ItemFullDisplay, filterExtra)</c>, the same call the
/// original makes, so the lines, their order and their colour tags are the reused ones. The
/// unfiltered view also leads each column with the record id in the relic colour, as it does.
/// </summary>
public sealed class ItemPropertiesDialog : DialogWindow
{
	private const double W = 944, H = 461;

	private readonly Item _item;
	private readonly System.Func<Item, bool, ToFriendlyNameResult> _describe;
	private readonly Canvas _columns = new();
	private readonly TextBlock _name;
	// The Designer opens with the box CHECKED, so the initial view must match it.
	private bool _filterExtra = true;

	private ItemPropertiesDialog(Item item, System.Func<Item, bool, ToFriendlyNameResult> describe)
		: base(TQRes.ItemPropertiesText, W, H)
	{
		_item = item;
		_describe = describe;

		_name = new TextBlock
		{
			FontSize = 20,
			FontFamily = UiAssets.AlbertusMTLight,
			Width = 730,
			TextWrapping = TextWrapping.Wrap,
		};
		Canvas.SetLeft(_name, 15); Canvas.SetTop(_name, 30);
		Body.Children.Add(_name);

		var filter = new WinFormsCheckBox
		{
			Content = TQRes.ItemPropertiesCheckBoxLabelFilterExtraInfo,
			Foreground = Brushes.White,
			// Designer: Font("Albertus MT Light", 11.25F) = 15px, not 14.
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			// Designer: checkBoxFilterExtraInfo.Checked = true (ItemProperties.Designer.cs:160). It
			// opens CHECKED so the dialog shows the same set of properties as the original does on the
			// same item.
			IsChecked = true,
		};
		filter.IsCheckedChanged += (_, _) => { _filterExtra = filter.IsChecked == true; Rebuild(); };
		// Designer Location (763,42).
		Canvas.SetLeft(filter, 763); Canvas.SetTop(filter, 42);
		Body.Children.Add(filter);

		Body.Children.Add(_columns);

		var ok = new SkinButton(UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"),
			UiAssets.Img("MainButtonDown.jpg"), TQRes.GlobalOK, fontSize: 16, font: UiAssets.AlbertusMTLight)
		{ Width = 137, Height = 30 };
		ok.Click += (_, _) => Close();
		Canvas.SetLeft(ok, 781); Canvas.SetTop(ok, 419);
		Body.Children.Add(ok);

		Rebuild();
	}

	private void Rebuild()
	{
		_columns.Children.Clear();

		var data = _describe(_item, _filterExtra);
		if (data is null) return;

		_name.Text = data.FullNameClean;
		_name.Foreground = new SolidColorBrush(
			_item.ExtractTextColorOrItemColor(data.BaseItemInfoDescription).ToAvalonia());

		// Column x/width from the Designer; the suffix column is narrower there.
		Column(12, 292, TQRes.ItemPropertiesLabelBaseItemProperties, data.BaseAttributes,
			data.BaseItemId?.Normalized);
		Column(327, 292, TQRes.ItemPropertiesLabelPrefixProperties, data.PrefixAttributes,
			data.PrefixInfoRecords?.Id.Normalized);
		Column(655, 262, TQRes.ItemPropertiesLabelSuffixProperties, data.SuffixAttributes,
			data.SuffixInfoRecords?.Id.Normalized);
	}

	/// <summary>
	/// One column: header at y=101, list at y=123. Hidden entirely when the item has no attributes
	/// of that kind, which is what the original does with Show()/Hide() on both controls.
	/// </summary>
	private void Column(double x, double width, string header, IEnumerable<string> attributes, string recordId)
	{
		var lines = attributes?.ToList();
		if (lines is null || lines.Count == 0) return;

		var label = new TextBlock
		{
			Text = header,
			Foreground = Brushes.White,
			// Designer: Albertus MT Light 11.25pt = 15px.
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
		};
		// The Designer puts each column header 3px LEFT of its grid (labelPrefixProperties at 324 for
		// a grid at 327); only the base column shares its grid's x.
		Canvas.SetLeft(label, x == 12 ? x : x - 3); Canvas.SetTop(label, 101);
		_columns.Children.Add(label);

		var stack = new StackPanel { Spacing = 1, Width = width };

		// Unfiltered, the original leads with the record id in the relic colour.
		if (!_filterExtra && !string.IsNullOrWhiteSpace(recordId))
			stack.Children.Add(Row(recordId, ItemStyle.Relic.Color().ToAvalonia()));

		foreach (var line in lines)
			stack.Children.Add(Row(line, null));

		var scroll = new ScrollViewer
		{
			Width = width,
			Height = 269,
			Content = stack,
			HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
			VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
			Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0A, 0x0A)),
		};
		Canvas.SetLeft(scroll, x); Canvas.SetTop(scroll, 123);
		_columns.Children.Add(scroll);
	}

	/// <summary>
	/// One property line. The colour comes from the line's own TQ tag when it has one — the original
	/// pulls it out the same way in AddGridRow — and TQNewLine becomes a real line break.
	/// </summary>
	private static Control Row(string text, Color? defaultColor)
	{
		text = text.Replace(StringHelper.TQNewLineTag, "\n");

		// GetColorFromTaggedString + RemoveLeadingColorTag, exactly as AddGridRow does.
		var colour = defaultColor ?? Colors.White;
		var tqColor = text.GetColorFromTaggedString();
		if (tqColor.HasValue)
		{
			colour = tqColor.Value.Color().ToAvalonia();
			text = text.RemoveLeadingColorTag();
		}

		return new TextBlock
		{
			Text = text.RemoveAllTQTags(),
			Foreground = new SolidColorBrush(colour),
			FontSize = 13,
			FontFamily = UiAssets.AlbertusMTLight,
			TextWrapping = TextWrapping.Wrap,
			Margin = new global::Avalonia.Thickness(4, 1),
		};
	}

	/// <summary>
	/// Show the properties window. Driven from Closed rather than by awaiting ShowDialog — that
	/// continuation does not resume in this app.
	/// </summary>
	public static Task Show(Window owner, Item item, System.Func<Item, bool, ToFriendlyNameResult> describe)
	{
		var tcs = new TaskCompletionSource();
		var dialog = new ItemPropertiesDialog(item, describe);
		dialog.Closed += (_, _) => tcs.TrySetResult();
		dialog.Show(owner);
		return tcs.Task;
	}
}
