using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// A ComboBox drawn like the original's, instead of like a Fluent widget.
///
/// The original's combos are <c>ScalingComboBox</c> — a stock WinForms ComboBox in
/// DropDownList mode with OwnerDrawFixed items — so the box chrome is the system's, not
/// something the original paints. Every value below was measured on the reference capture
/// of the running original, on the enabled combos (Csv Delimiter at
/// 506,314; Font at 858,73; Paste Expiration at 984,303) and the disabled ones (Custom Map
/// at 22,275; Game Language at 22,364):
///
///   enabled : 1px #8D8D8D border, white fill, chevron ink #6F6F6F.
///   disabled: 1px #C8C8C8 border, a 1px #FEFEFE ring inside it, #F0F0F0 fill, and the
///             drop-down button area (the rightmost 18px, full inner height) filled #FEFEFE
///             with a #BEBEBE chevron. On the enabled combos that button area is white on
///             white, which is why it is invisible there.
///
/// The chevron is a two-stroke V, core 8px wide and 4px tall, its centre 8.5px left of the
/// right border and vertically centred (measured identically on all three enabled combos:
/// e.g. core x 1120..1127 against a right border at 1132).
///
/// Not a Fluent ComboBox with restyled colours: that one rounds its corners, insets its
/// background and draws a different (larger, offset) arrow glyph.
/// </summary>
public sealed class WinFormsComboBox : ComboBox
{
	/// <summary>
	/// Border-to-border height of a combo, measured on the reference (Csv 313..338, Font
	/// 72..97, Custom Map 275..300, Game Language 364..389 — all 26px). Like
	/// <see cref="WinFormsCheckBox.RowHeight"/> this is a GDI runtime metric, not a Designer
	/// value: WinForms sizes a DropDownList combo from the font, so it cannot be recomputed
	/// here and has to be carried over as a measurement.
	/// </summary>
	public const double BoxHeight = 26;

	/// <summary>Width of the drop-down button area (measured: x 400..417 against a right border at 418).</summary>
	private const double ButtonWidth = 18;

	private static readonly IBrush BorderEnabled = new SolidColorBrush(Color.FromRgb(141, 141, 141));
	private static readonly IBrush BorderDisabled = new SolidColorBrush(Color.FromRgb(200, 200, 200));
	private static readonly IBrush FillEnabled = Brushes.White;
	private static readonly IBrush FillDisabled = new SolidColorBrush(Color.FromRgb(240, 240, 240));
	private static readonly IBrush ButtonFace = new SolidColorBrush(Color.FromRgb(254, 254, 254));
	private static readonly IBrush ChevronEnabled = new SolidColorBrush(Color.FromRgb(111, 111, 111));
	private static readonly IBrush ChevronDisabled = new SolidColorBrush(Color.FromRgb(190, 190, 190));

	/// <summary>
	/// Whether to paint the enabled chrome. False renders the original's disabled combo, which is a
	/// different widget entirely on the reference: #C8C8C8 border, #F0F0F0 fill and a visible
	/// #FEFEFE drop-down button face with a pale chevron.
	/// </summary>
	public static readonly StyledProperty<bool> IsEnabledLookProperty =
		AvaloniaProperty.Register<WinFormsComboBox, bool>(nameof(IsEnabledLook), true);

	public bool IsEnabledLook
	{
		get => GetValue(IsEnabledLookProperty);
		set => SetValue(IsEnabledLookProperty, value);
	}

	public WinFormsComboBox()
	{
		Template = Tpl;
		MinHeight = 0;
		MinWidth = 0;
		Height = BoxHeight;
		Background = Brushes.White;
		Foreground = Brushes.Black;
		BorderThickness = new Thickness(0);
		CornerRadius = new CornerRadius(0);
		// The original draws the item text at e.Bounds.X (ScalingComboBox_DrawItem); on the
		// reference the ink starts 4px inside the fill (combo at 506 -> text from ~510).
		Padding = new Thickness(4, 0, ButtonWidth, 0);
		HorizontalContentAlignment = HorizontalAlignment.Left;
		VerticalContentAlignment = VerticalAlignment.Center;
	}

	private static readonly FuncControlTemplate<WinFormsComboBox> Tpl = new((cb, ns) =>
	{
		var frame = new ComboFrame();
		// The frame paints the disabled state itself. It follows DisabledLook rather than IsEnabled
		// because a CheckGroupBox disables its content by colouring the controls (the way WinForms
		// renders it) instead of flipping IsEnabled -- see GroupBoxes.ApplyStateColours.
		frame[!ComboFrame.IsOnProperty] = cb[!IsEnabledLookProperty];

		var content = new ContentControl
		{
			Name = "PART_SelectedContentPresenter",
			VerticalAlignment = VerticalAlignment.Center,
			HorizontalAlignment = HorizontalAlignment.Left,
			Margin = cb.Padding,
		};
		content[!ContentControl.ContentProperty] = cb[!SelectionBoxItemProperty];
		content.RegisterInNameScope(ns);

		var itemsPresenter = new ItemsPresenter { Name = "PART_ItemsPresenter" };
		itemsPresenter.RegisterInNameScope(ns);

		var popup = new Popup
		{
			Name = "PART_Popup",
			PlacementTarget = cb,
			Placement = PlacementMode.BottomEdgeAlignedLeft,
			IsLightDismissEnabled = true,
			Child = new Border
			{
				Background = Brushes.White,
				BorderBrush = BorderEnabled,
				BorderThickness = new Thickness(1),
				Child = new ScrollViewer { Content = itemsPresenter },
			},
		};
		popup[!Popup.IsOpenProperty] = cb[!IsDropDownOpenProperty];
		popup.RegisterInNameScope(ns);

		return new Panel { Children = { frame, content, popup } };
	});

	/// <summary>The WinForms combo box: border, fill, drop-down button face and chevron.</summary>
	private sealed class ComboFrame : Control
	{
		public static readonly StyledProperty<bool> IsOnProperty =
			AvaloniaProperty.Register<ComboFrame, bool>(nameof(IsOn), true);

		public bool IsOn
		{
			get => GetValue(IsOnProperty);
			set => SetValue(IsOnProperty, value);
		}

		static ComboFrame() => AffectsRender<ComboFrame>(IsOnProperty);

		public override void Render(DrawingContext ctx)
		{
			double w = Bounds.Width, h = Bounds.Height;
			if (w <= 0 || h <= 0) return;

			bool on = IsOn;
			var fill = on ? FillEnabled : FillDisabled;
			var border = on ? BorderEnabled : BorderDisabled;
			var button = on ? FillEnabled : ButtonFace;
			var chevron = on ? ChevronEnabled : ChevronDisabled;

			ctx.FillRectangle(fill, new Rect(0, 0, w, h));

			// 1px ring just inside the border (#FEFEFE on the disabled combos; white-on-white
			// when enabled, which is why the reference shows it only in the disabled state).
			if (!on)
			{
				var ring = new Pen(ButtonFace, 1);
				ctx.DrawRectangle(null, ring, new Rect(1.5, 1.5, w - 3, h - 3));
				// Drop-down button face: the rightmost 18px over the full inner height.
				ctx.FillRectangle(button, new Rect(w - 1 - ButtonWidth, 1, ButtonWidth, h - 2));
			}

			ctx.DrawRectangle(null, new Pen(border, 1), new Rect(0.5, 0.5, w - 1, h - 1));

			// Chevron: core 8x4, centre 8.5px left of the right border, vertically centred.
			double cx = w - 8.5, cy = h / 2;
			var pen = new Pen(chevron, 1);
			ctx.DrawLine(pen, new Point(cx - 4, cy - 2), new Point(cx, cy + 2));
			ctx.DrawLine(pen, new Point(cx, cy + 2), new Point(cx + 4, cy - 2));
		}
	}
}
