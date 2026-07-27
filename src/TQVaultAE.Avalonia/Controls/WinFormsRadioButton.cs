using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// The original's radio buttons, painted rather than themed — the sibling of
/// <see cref="WinFormsCheckBox"/> and built the same way, for the same reason: the Fluent theme's
/// RadioButton is a large rounded widget that looks nothing like the WinForms one the reference
/// capture shows.
///
/// Same palette as the checkbox (unchecked #F3F3F3 on a #626262 border, checked #005FB8), same 13px
/// glyph, same inset and caption gap, so a column mixing radios and checkboxes keeps one alignment.
/// The difference is only the shape: a circle, and a white centre dot instead of a tick.
/// </summary>
public sealed class WinFormsRadioButton : RadioButton
{
	/// <summary>Glyph size at design scale, matching the checkbox so mixed columns line up.</summary>
	public const double BoxSize = 13;

	/// <summary>
	/// Row height in design units. Unlike the checkbox this one IS in the Designer as a real value:
	/// VaultMaintenanceDialog gives every radio Size(*, 21) and stacks them at y = 20, 44, 68, 92,
	/// i.e. a 24px pitch. So take the Designer's 21 and let the 3px gap come from the layout.
	/// </summary>
	public const double RowHeight = 21;

	private const double GlyphInset = 6;
	private const double TextGap = 18 - BoxSize;

	/// <summary>Local template value — a default would still lose to the Fluent ControlTheme.</summary>
	public WinFormsRadioButton() => Template = Tpl;

	private static readonly FuncControlTemplate<WinFormsRadioButton> Tpl =
		new((rb, _) =>
		{
			var glyph = new RadioGlyph
			{
				Width = BoxSize,
				Height = BoxSize,
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(GlyphInset, 0, 0, 0),
			};
			glyph[!RadioGlyph.StateProperty] = rb[!IsCheckedProperty];

			var content = new ContentPresenter
			{
				Name = "PART_ContentPresenter",
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(TextGap, 0, 0, 0),
			};
			content[!ContentPresenter.ContentProperty] = rb[!ContentProperty];
			content[!ContentPresenter.ForegroundProperty] = rb[!ForegroundProperty];
			content[!ContentPresenter.FontFamilyProperty] = rb[!FontFamilyProperty];
			content[!ContentPresenter.FontSizeProperty] = rb[!FontSizeProperty];

			return new StackPanel
			{
				Orientation = Orientation.Horizontal,
				VerticalAlignment = VerticalAlignment.Center,
				Background = Brushes.Transparent,   // whole row stays clickable, as in the checkbox
				Children = { glyph, content },
			};
		});

	private sealed class RadioGlyph : Control
	{
		private static readonly IBrush UncheckedFill = new SolidColorBrush(Color.FromRgb(243, 243, 243));
		private static readonly IBrush CheckedFill = new SolidColorBrush(Color.FromRgb(0, 95, 184));
		private static readonly IPen BoxBorder = new Pen(new SolidColorBrush(Color.FromRgb(98, 98, 98)), 1);

		public static readonly StyledProperty<bool?> StateProperty =
			AvaloniaProperty.Register<RadioGlyph, bool?>(nameof(State));

		public bool? State
		{
			get => GetValue(StateProperty);
			set => SetValue(StateProperty, value);
		}

		static RadioGlyph() => AffectsRender<RadioGlyph>(StateProperty);

		public override void Render(DrawingContext ctx)
		{
			var centre = new Point(BoxSize / 2, BoxSize / 2);

			if (State == true)
			{
				// Filled accent disc with a white centre dot — the Windows radio in its checked state.
				ctx.DrawEllipse(CheckedFill, null, centre, BoxSize / 2, BoxSize / 2);
				ctx.DrawEllipse(Brushes.White, null, centre, 2.5, 2.5);
			}
			else
			{
				// The 1px border sits on the pixel centre, so the radius loses the same 0.5 the
				// checkbox loses on its rectangle.
				var r = (BoxSize - 1) / 2;
				ctx.DrawEllipse(UncheckedFill, BoxBorder, centre, r, r);
			}
		}
	}
}
