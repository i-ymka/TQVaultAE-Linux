using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Styling;
using Avalonia.Layout;
using Avalonia.Media;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// A TextBox drawn like the original's, instead of like a Fluent widget.
///
/// Two problems with the stock one, both measured on the reference capture
/// of the running original:
///   * its chrome is wrong — rounded corners and a themed border, where WinForms draws a flat box
///     with a light top/left edge (#ECECEC) and a darker bottom/right edge (#838383);
///   * its template insets the background, so a control set to 24px rendered a 22px box. The 2px
///     shortfall accumulated down the left column and pushed every group below out of place.
///
/// Fill is white when enabled and #F0F0F0 when disabled, with #6D6D6D text — the values WinForms
/// uses and the reference shows.
/// </summary>
public sealed class WinFormsTextBox : TextBox
{
	public static readonly IBrush EdgeLight = new SolidColorBrush(Color.FromRgb(236, 236, 236));
	public static readonly IBrush EdgeDark = new SolidColorBrush(Color.FromRgb(131, 131, 131));

	public WinFormsTextBox()
	{
		Template = Tpl;
		MinHeight = 0;
		MinWidth = 0;
		Background = Brushes.White;
		Foreground = Brushes.Black;
		BorderThickness = new Thickness(0);
		CornerRadius = new CornerRadius(0);
		Padding = new Thickness(3, 1, 3, 1);
		VerticalContentAlignment = VerticalAlignment.Center;
		// Windows' own selection colours, which is what the reference capture shows.
		SelectionBrush = new SolidColorBrush(Color.FromRgb(0, 120, 215));
		SelectionForegroundBrush = Brushes.White;
	}

	private static readonly FuncControlTemplate<WinFormsTextBox> Tpl = new((tb, ns) =>
	{
		var frame = new FieldFrame();
		frame[!FieldFrame.FillProperty] = tb[!BackgroundProperty];

		var presenter = new TextPresenter
		{
			Name = "PART_TextPresenter",
			VerticalAlignment = VerticalAlignment.Center,
			Margin = tb.Padding,
		};
		presenter[!TextPresenter.TextProperty] = tb[!TextProperty];
		presenter[!TextPresenter.CaretIndexProperty] = tb[!CaretIndexProperty];
		presenter[!TextPresenter.SelectionStartProperty] = tb[!SelectionStartProperty];
		presenter[!TextPresenter.SelectionEndProperty] = tb[!SelectionEndProperty];
		// Without these the presenter has NO selection brushes and selected text renders exactly like
		// unselected text — in every field of the port, not just this one. Caught measuring the vault
		// maintenance dialog, whose target box opens with its default name selected.
		presenter[!TextPresenter.SelectionBrushProperty] = tb[!SelectionBrushProperty];
		presenter[!TextPresenter.SelectionForegroundBrushProperty] = tb[!SelectionForegroundBrushProperty];
		// Foreground / FontFamily / FontSize inherit from the templated parent, so they need no binding.

		// TextBox resolves PART_TextPresenter through the template's name scope; without this it
		// throws "Could not find control 'PART_TextPresenter'" on the first layout pass.
		presenter.RegisterInNameScope(ns);

		return new Panel { Children = { frame, presenter } };
	});

	/// <summary>Flat WinForms field box: a solid fill with a light top/left and dark bottom/right edge.</summary>
	private sealed class FieldFrame : Control
	{
		public static readonly StyledProperty<IBrush> FillProperty =
			AvaloniaProperty.Register<FieldFrame, IBrush>(nameof(Fill), Brushes.White);

		public IBrush Fill
		{
			get => GetValue(FillProperty);
			set => SetValue(FillProperty, value);
		}

		static FieldFrame() => AffectsRender<FieldFrame>(FillProperty);

		public override void Render(DrawingContext ctx)
		{
			double w = Bounds.Width, h = Bounds.Height;
			if (w <= 0 || h <= 0) return;

			ctx.FillRectangle(Fill ?? Brushes.White, new Rect(0, 0, w, h));

			// 1px edges, drawn on pixel centres.
			var light = new Pen(EdgeLight, 1);
			var dark = new Pen(EdgeDark, 1);
			ctx.DrawLine(light, new Point(0, 0.5), new Point(w, 0.5));            // top
			ctx.DrawLine(light, new Point(0.5, 0), new Point(0.5, h));            // left
			ctx.DrawLine(dark, new Point(0, h - 0.5), new Point(w, h - 0.5));     // bottom
			ctx.DrawLine(dark, new Point(w - 0.5, 0), new Point(w - 0.5, h));     // right
		}
	}
}
