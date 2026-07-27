using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// Text metrics of the original that our rasteriser does not reproduce, recovered from the
/// reference capture of the running original.
///
/// The original lays its dialogs out from GDI font metrics (WinForms AutoSize). FreeType gives a
/// tighter line box for the same face — the <c>--verify-font</c> probe measures our height as
/// exactly the em size (15px at 11.25pt) with the ink 1px in, while in the reference the same
/// caption's ink starts 6px into its box. Uncorrected, every text row is ~4px shorter than the
/// original's and the columns drift apart going down.
///
/// These are design-space values, so the root scale transform scales them like everything else.
/// </summary>
public static class WinFormsMetrics
{
	/// <summary>Height of one GDI text line box at the dialog font (11.25pt).</summary>
	public const double GdiLineBox = 19;

	/// <summary>Where the ink starts inside that box, relative to our own tight box.</summary>
	public const double GdiInkOffset = 5;
}

/// <summary>
/// A CheckBox that renders like the original's, instead of like a Fluent widget.
///
/// The stock Avalonia checkbox draws a large rounded box with its own tick, which reads as a
/// different application next to the original. Every number here is a pixel measurement of the
/// reference capture of the running original (the live Windows dialog),
/// not a guess:
///   box            13x13 px
///   unchecked fill #F3F3F3 with a 1px #626262 border
///   checked fill   #005FB8, white tick, no border
/// The tick geometry is the standard Windows check: down-stroke to the low point, then up to the
/// right, drawn with a 2px round-joined pen inside the 13px box.
/// </summary>
public sealed class WinFormsCheckBox : CheckBox
{
	/// <summary>Measured box size at design scale (the tree transform scales it from here).</summary>
	public const double BoxSize = 13;

	/// <summary>
	/// Height of one checkbox row, in design units.
	///
	/// The original does NOT take this from the Designer (its checkboxes are AutoSize = true, so the
	/// Designer's Size(152, 22) is only what the designer surface happened to compute) — WinForms
	/// derives it at runtime from the GDI metrics of Albertus MT Light 11.25pt. We cannot reproduce
	/// those metrics: FreeType reports a tighter line box for the same face (the --verify-font probe
	/// shows our line height equals the em size, where GDI adds ascent/descent leading), so
	/// auto-sizing here would give a different pitch and the columns would drift apart.
	///
	/// So the value is taken from the original's OWN runtime output: consecutive checkbox rows in the
	/// reference capture sit at y = 59, 86, 113, 140, 166, 192, 219, 246, 273 — an average pitch of
	/// (273-59)/8 = 26.75, minus the WinForms FlowLayoutPanel margin (3 top + 3 bottom = 6).
	/// It is a design-space constant, so the root scale transform still scales it like everything else.
	/// </summary>
	public const double RowHeight = 26.75 - 6;

	/// <summary>
	/// A WinForms CheckBox does not draw its box at the control's left edge — the box is inset, and
	/// the caption starts a further gap to its right. Both measured on the reference capture: the
	/// glyph sits 7px into the control and the caption ink begins 18px after the glyph's left edge,
	/// i.e. 13px of box plus a 5px gap.
	/// </summary>
	private const double GlyphInset = 6;
	private const double TextGap = 18 - BoxSize;

	/// <summary>
	/// Assigned on the instance rather than via TemplateProperty.OverrideDefaultValue: the Fluent
	/// theme's ControlTheme for CheckBox still wins over a default value, so the stock rounded widget
	/// came back. A local value beats the theme.
	/// </summary>
	public WinFormsCheckBox() => Template = Tpl;

	private static readonly FuncControlTemplate<WinFormsCheckBox> Tpl =
		new((cb, _) =>
		{
			var glyph = new CheckGlyph
			{
				Width = BoxSize,
				Height = BoxSize,
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(GlyphInset, 0, 0, 0),
			};
			// Follow the control's own state (including the indeterminate null).
			glyph[!CheckGlyph.StateProperty] = cb[!IsCheckedProperty];

			var content = new ContentPresenter
			{
				Name = "PART_ContentPresenter",
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(TextGap, 0, 0, 0),
			};
			content[!ContentPresenter.ContentProperty] = cb[!ContentProperty];
			content[!ContentPresenter.ForegroundProperty] = cb[!ForegroundProperty];
			content[!ContentPresenter.FontFamilyProperty] = cb[!FontFamilyProperty];
			content[!ContentPresenter.FontSizeProperty] = cb[!FontSizeProperty];

			return new StackPanel
			{
				Orientation = Orientation.Horizontal,
				VerticalAlignment = VerticalAlignment.Center,
				Background = Brushes.Transparent,   // keep the whole row clickable
				Children = { glyph, content },
			};
		});

	/// <summary>The box + tick itself, painted rather than themed.</summary>
	private sealed class CheckGlyph : Control
	{
		private static readonly IBrush UncheckedFill = new SolidColorBrush(Color.FromRgb(243, 243, 243));
		private static readonly IBrush CheckedFill = new SolidColorBrush(Color.FromRgb(0, 95, 184));
		private static readonly IPen BoxBorder = new Pen(new SolidColorBrush(Color.FromRgb(98, 98, 98)), 1);
		private static readonly IPen Tick = new Pen(Brushes.White, 2)
		{
			LineJoin = PenLineJoin.Round,
			LineCap = PenLineCap.Round,
		};

		public static readonly StyledProperty<bool?> StateProperty =
			AvaloniaProperty.Register<CheckGlyph, bool?>(nameof(State));

		public bool? State
		{
			get => GetValue(StateProperty);
			set => SetValue(StateProperty, value);
		}

		static CheckGlyph() => AffectsRender<CheckGlyph>(StateProperty);

		public override void Render(DrawingContext ctx)
		{
			// The 1px border is drawn on the pixel centre, hence the 0.5 inset.
			var box = new Rect(0.5, 0.5, BoxSize - 1, BoxSize - 1);

			if (State == true)
			{
				ctx.FillRectangle(CheckedFill, new Rect(0, 0, BoxSize, BoxSize));

				// Standard Windows tick inside a 13px box.
				var geo = new StreamGeometry();
				using (var g = geo.Open())
				{
					g.BeginFigure(new Point(3.0, 6.8), false);
					g.LineTo(new Point(5.4, 9.4));
					g.LineTo(new Point(10.2, 3.8));
					g.EndFigure(false);
				}
				ctx.DrawGeometry(null, Tick, geo);
			}
			else
			{
				ctx.FillRectangle(UncheckedFill, box);
				ctx.DrawRectangle(null, BoxBorder, box);

				// Indeterminate: the accent square inside the box.
				if (State is null)
					ctx.FillRectangle(CheckedFill, new Rect(3, 3, BoxSize - 6, BoxSize - 6));
			}
		}
	}
}
