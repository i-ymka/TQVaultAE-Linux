using System.Collections.Generic;
using Avalonia.LogicalTree;
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// WinForms GroupBox rendered faithfully: an etched (3D groove) border whose top line runs through
/// the vertical middle of the caption with a gap behind the caption text, and the gold caption drawn
/// in that gap. The groove colours are the values the real control emits (sampled from the running
/// original: dark line (98,98,98) outside, light line (205,205,205) one pixel inside). The framed
/// content area (DisplayRectangle) sits below the caption, matching the WinForms layout.
/// </summary>
public class GroupPanel : Grid
{
	protected static readonly IBrush Gold = new SolidColorBrush(Color.FromRgb(255, 215, 0));   // Color.Gold

	protected readonly StackPanel Items;
	protected readonly Control HeaderControl;
	private readonly GroupBorder _border;

	public StackPanel Content => Items;

	/// <param name="height">
	/// Fixed group height, for the groups the original does NOT auto-size (AutoSize is absent on
	/// detectGamePathsCheckBox 466x141, enableCustomMapsCheckBox 466x83, pasteBinGroupBox 316x119 and
	/// checkGroupBoxOriginalTQSupport 316x49), so their Designer Size IS the runtime size. Pinning
	/// them stops our slightly different content heights from drifting everything below them: in the
	/// left column those two fixed groups come first, so the groups underneath start at the
	/// original's y regardless. Null = auto-size from the content, like the original's AutoSize groups.
	/// </param>
	protected GroupPanel(Control header, double width, double? height = null)
	{
		Width = width;
		if (height is not null) Height = height.Value;
		HeaderControl = header;

		RowDefinitions.Add(new RowDefinition(GridLength.Auto));   // caption row
		// Star, not Auto: on a group given a fixed Height the content row has to take the leftover
		// height, otherwise the etched border spans only the content and the frame comes out short
		// (measured: the PasteBin frame drew 101px tall against the reference's 114). With the grid's
		// own height auto, a star row still sizes to its content, so the auto-sized groups are unaffected.
		RowDefinitions.Add(new RowDefinition(GridLength.Star));   // framed content area

		// Etched border layer spanning both rows, drawn behind everything and reading the caption's
		// laid-out bounds to leave the top-line gap. Hit-invisible so it never blocks the controls.
		_border = new GroupBorder(header) { IsHitTestVisible = false };
		SetRow(_border, 0);
		SetRowSpan(_border, 2);
		Children.Add(_border);

		// Caption at the top-left, indented ~8px like a WinForms GroupBox title; it renders on top of
		// the groove, inside the gap left in the top line.
		header.HorizontalAlignment = HorizontalAlignment.Left;
		header.Margin = new Thickness(8, 0, 3, 0);
		SetRow(header, 0);
		Children.Add(header);

		// WinForms FlowLayoutPanel (TopDown) separates children by the SUM of their adjacent margins,
		// and those margins are not uniform in the original: fields and combos carry the default
		// Margin(3) while the AutoSize labels carry Margin(3,0,3,0). The Designer's own numbers show
		// it — pasteBinApiKeyLabel at y=0 is 18 tall and its text box follows at y=21 (18 + 0 + 3),
		// and that box (24 tall) is followed by the next label at y=48 (21 + 24 + 3). So a
		// label-to-field gap is 3px and a field-to-field gap is 6px. A flat Spacing = 6 added 3px
		// under every label, which is where the right column's drift came from.
		// Avalonia's StackPanel stacks margins without collapsing them, so per-child margins
		// reproduce that directly; Spacing stays 0. See ApplyFlowMargin.
		// UseLayoutRounding is off on purpose: a checkbox row is 26.75px tall (WinFormsCheckBox.RowHeight
		// plus the 3+3 margins) and rounding each row to a whole pixel turned that pitch into a flat 27,
		// which drifted the column ~2px lower over the nine General Settings rows. Off, the fractional
		// pitch accumulates the way the original's does (measured reference pitch: 27,27,27,26,26,27,27,27).
		Items = new StackPanel { Orientation = Orientation.Vertical, Spacing = 0, UseLayoutRounding = false };

		// WinForms pins a FlowLayoutPanel's children to the left, while Avalonia's default Stretch
		// CENTRES a child that has an explicit Width. Every fixed-width field and combo in these groups
		// was therefore sitting centred instead of left (e.g. the PasteBin key field, which belongs at
		// x=858, was ~110px further right). Pin each child to the left as it is added.
		Items.Children.CollectionChanged += (_, e) =>
		{
			if (e.NewItems is null) return;
			foreach (var item in e.NewItems)
				if (item is Layoutable c)
				{
					c.HorizontalAlignment = HorizontalAlignment.Left;
					ApplyFlowMargin(c);
				}
		};
		// Content offset from the group's top-left corner: every group's flow panel sits at
		// Location = new Point(3, 20) inside its GroupBox (SettingsDialog.Designer.cs), and the panel
		// is 6px narrower than the group (e.g. 310 inside 316), i.e. 3px in on both sides. The caption
		// row above already occupies WinFormsMetrics.GdiLineBox, so the remainder is the top padding.
		var content = new Border
		{
			Padding = new Thickness(ContentInsetX, 20 - WinFormsMetrics.GdiLineBox, ContentInsetX, 3),
			VerticalAlignment = VerticalAlignment.Top,   // fill the frame's height, keep rows at the top
			Child = Items,
		};
		SetRow(content, 1);
		Children.Add(content);
	}

	/// <summary>
	/// Distance from the group's frame to its content: the flow panel's Location.X = 3 plus the
	/// control's own Margin(3). Measured on the reference, which puts the group frames at x =
	/// 16/500/852 and the fields inside them at 22/506/858.
	/// </summary>
	internal const double ContentInsetX = 6;

	/// <summary>
	/// The WinForms Margin the original gives this kind of control, as the vertical part of the
	/// flow layout: AutoSize labels use Margin(3,0,3,0) and everything else the default Margin(3).
	/// Horizontal margins are left to the content Border's padding, which already places x.
	/// </summary>
	internal static void ApplyFlowMargin(Layoutable c)
	{
		// A label already carrying a margin (the nested path rows set their own) keeps it.
		if (c.Margin != default) return;
		double v = c is TextBlock or WinFormsLabel ? 0 : 3;
		c.Margin = new Thickness(0, v, 0, v);
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		var s = base.ArrangeOverride(finalSize);
		_border.InvalidateVisual();   // caption bounds are known now — redraw the groove/gap around it
		return s;
	}
}

/// <summary>
/// The etched GroupBox border: ControlPaint.DrawBorder3D(Etched) as the original renders it — a dark
/// line (98,98,98) with a light companion (205,205,205) one pixel inside, all four edges, the top
/// line split around the caption. Colours are the values the live WinForms control emits (sampled).
/// </summary>
internal sealed class GroupBorder : Control
{
	private static readonly IPen GrooveDark = new Pen(new SolidColorBrush(Color.FromRgb(98, 98, 98)), 1);
	private static readonly IPen GrooveLight = new Pen(new SolidColorBrush(Color.FromRgb(205, 205, 205)), 1);

	private readonly Control _caption;

	public GroupBorder(Control caption) => _caption = caption;

	public override void Render(DrawingContext ctx)
	{
		double w = Bounds.Width, h = Bounds.Height;
		if (w <= 0 || h <= 0) return;

		var cap = _caption.Bounds;
		double topY = Math.Round(cap.Y + cap.Height / 2.0);      // groove top line = caption middle
		double gapL = cap.X - 2, gapR = cap.X + cap.Width + 2;   // gap in the top line for the caption

		void HLine(IPen pen, double y, double x0, double x1) { if (x1 > x0) ctx.DrawLine(pen, new Point(x0, y), new Point(x1, y)); }
		void VLine(IPen pen, double x, double y0, double y1) { if (y1 > y0) ctx.DrawLine(pen, new Point(x, y0), new Point(x, y1)); }

		double l = 0.5, r = w - 0.5, t = topY + 0.5, b = h - 0.5;

		// Top edge, split around the caption gap.
		HLine(GrooveDark, t, l, Math.Min(gapL, r));
		HLine(GrooveDark, t, Math.Max(gapR, l), r);
		HLine(GrooveLight, t + 1, l + 1, Math.Min(gapL, r));
		HLine(GrooveLight, t + 1, Math.Max(gapR, l), r - 1);
		// Left / right / bottom edges.
		VLine(GrooveDark, l, t, b);
		VLine(GrooveLight, l + 1, t + 1, b - 1);
		VLine(GrooveDark, r, t, b);
		VLine(GrooveLight, r - 1, t + 1, b - 1);
		HLine(GrooveDark, b, l, r);
		HLine(GrooveLight, b - 1, l + 1, r - 1);
	}
}

/// <summary>Plain GroupBox (gold title label).</summary>
public sealed class SettingsGroupBox : GroupPanel
{
	public SettingsGroupBox(string title, double width, double? height = null)
		: base(new TextBlock
		{
			Text = title,
			Foreground = Gold,
			FontSize = 15,   // 11.25pt = 15px, dialog-wide font
			// GDI's taller line box, so the framed content below starts at the same y as the
			// original's (see WinFormsMetrics).
			Height = WinFormsMetrics.GdiLineBox,
		}, width, height)
	{
	}
}

/// <summary>
/// Port of the original CheckGroupBox (UIToolbox): a GroupBox whose header is a checkbox; checking
/// it enables (CheckedBehavior.Enable) or disables (CheckedBehavior.Disable) the content.
/// </summary>
public sealed class CheckGroupBox : GroupPanel
{
	public enum Behavior { Enable, Disable }

	private readonly CheckBox _check;
	private readonly Behavior _behavior;

	public event Action CheckedChanged;

	public CheckGroupBox(string title, double width, Behavior behavior, double? height = null)
		// WinFormsCheckBox: the original's 13x13 box, not the stock Fluent widget.
		: base(new WinFormsCheckBox
		{
			Content = title,
			Foreground = Gold,
			FontSize = 15,
			MinHeight = 0,
			// Same GDI line box as the plain caption, so a checked group's header sits at the same
			// height as an unchecked one and the content below starts level.
			Height = WinFormsMetrics.GdiLineBox,
		}, width, height)
	{
		_behavior = behavior;
		_check = (CheckBox)HeaderControl;
		_check.IsCheckedChanged += (_, _) =>
		{
			ApplyEnabled();
			CheckedChanged?.Invoke();
		};
		ApplyEnabled();
	}

	public bool IsChecked
	{
		get => _check.IsChecked == true;
		set { _check.IsChecked = value; ApplyEnabled(); }
	}

	// Disabled colours measured on the reference capture: a disabled field keeps a light box — fill
	// #F0F0F0 with #6D6D6D (SystemColors.GrayText) text — and a disabled caption is drawn very dark,
	// close to the dialog background.
	private static readonly IBrush DisabledFieldFill = new SolidColorBrush(Color.FromRgb(240, 240, 240));
	private static readonly IBrush DisabledFieldText = new SolidColorBrush(Color.FromRgb(109, 109, 109));
	private static readonly IBrush DisabledCaption = new SolidColorBrush(Color.FromRgb(16, 11, 7));

	private static readonly IBrush EnabledFieldFill = Brushes.White;
	private static readonly IBrush EnabledFieldText = Brushes.Black;

	private void ApplyEnabled()
	{
		bool enabled = _behavior == Behavior.Enable ? _check.IsChecked == true : _check.IsChecked != true;

		// The previous port dimmed the whole subtree with Opacity 0.45. That is not what WinForms
		// does: over this dark dialog it turned the light fields grey-brown (~#8C8478) where the
		// original keeps them at #F0F0F0, which alone accounted for ~6% of the pixel difference.
		// Apply the state as COLOURS on each control, the way WinForms renders it.
		Items.IsHitTestVisible = enabled;
		Items.Opacity = 1.0;
		ApplyStateColours(Items, enabled);
	}

	/// <summary>Foreground each control had while enabled, so it can be restored exactly.</summary>
	private readonly Dictionary<Control, IBrush> _enabledForeground = new();

	/// <summary>TextDecorations each label had while enabled (a disabled link loses its underline).</summary>
	private readonly Dictionary<WinFormsLabel, TextDecorationCollection> _enabledDecorations = new();

	/// <summary>Walk the group's content and paint each control in its enabled/disabled colours.</summary>
	private void ApplyStateColours(Control root, bool enabled)
	{
		foreach (var child in root.GetLogicalChildren())
		{
			if (child is not Control c)
				continue;

			switch (c)
			{
				case TextBox tb:
					tb.Background = enabled ? EnabledFieldFill : DisabledFieldFill;
					tb.Foreground = enabled ? EnabledFieldText : DisabledFieldText;
					break;

				case ComboBox cb:
					cb.Background = enabled ? EnabledFieldFill : DisabledFieldFill;
					cb.Foreground = enabled ? EnabledFieldText : DisabledFieldText;
					// The chrome differs too, not just the fill (see WinFormsComboBox).
					if (cb is WinFormsComboBox wcb) wcb.IsEnabledLook = enabled;
					break;

				// A skinned button inside a disabled group renders its skin through the WinForms
				// disabled-image transform — see DisabledImage (verified against the reference).
				case SkinButton sb:
					sb.DisabledLook = !enabled;
					break;

				// A WinForms label renders its disabled state embossed (ControlPaint.DrawStringDisabled),
				// not just dark — see WinFormsLabel. Its underline goes too, as a disabled LinkLabel
				// is painted with the plain font.
				case WinFormsLabel wl:
					wl.DisabledLook = !enabled;
					if (!_enabledDecorations.TryGetValue(wl, out var decorations))
						_enabledDecorations[wl] = decorations = wl.TextDecorations;
					wl.TextDecorations = enabled ? decorations : null;
					break;

				case TextBlock or CheckBox:
					if (!_enabledForeground.TryGetValue(c, out var original))
					{
						original = c is TextBlock t ? t.Foreground : ((CheckBox)c).Foreground;
						_enabledForeground[c] = original;
					}
					var brush = enabled ? original : DisabledCaption;
					if (c is TextBlock tbl) tbl.Foreground = brush;
					else ((CheckBox)c).Foreground = brush;
					break;
			}

			ApplyStateColours(c, enabled);
		}
	}
}
