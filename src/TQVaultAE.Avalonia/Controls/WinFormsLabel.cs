using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// A label that renders its disabled state the way WinForms does — embossed, not simply dark.
///
/// WinForms paints disabled text through <c>ControlPaint.DrawStringDisabled</c>: the string in
/// <c>LightLight(backColor)</c> offset by (1,1), then in <c>Dark(backColor)</c> over it. The port
/// previously used only the dark half, which on this dialog's (46,31,21) background is (16,11,7) —
/// nearly the background itself, so a disabled caption like "How to play..." read as a black smudge
/// where the original is legible. Both inks are reproduced exactly by <see cref="WinFormsColors"/>.
///
/// A disabled link also loses its underline: LinkLabel paints a disabled link with the plain font,
/// and the reference confirms it — the ink under "How to play..." is glyph bottoms and the
/// descenders of "p" and "y", never a continuous rule.
///
/// The emboss belongs to the LINK only (see <see cref="IsLink"/>) — that split is WinForms' own,
/// see the property. Both kinds share the dark colour, Dark(BackColor).
///
/// It is a Decorator around a TextBlock rather than a TextBlock subclass because TextBlock.Render is
/// sealed. Measurement passes straight through to the inner TextBlock, so the laid-out size is
/// exactly what it was before — the label row heights here are load-bearing, and two attempts at
/// "correcting" them measured worse (see SettingsDialog.Label). The light copy is drawn in Render,
/// which runs before the child visual, so it lands underneath as WinForms draws it.
/// </summary>
public sealed class WinFormsLabel : Decorator
{
	private readonly TextBlock _text = new();

	public WinFormsLabel() => Child = _text;

	public static readonly StyledProperty<bool> DisabledLookProperty =
		AvaloniaProperty.Register<WinFormsLabel, bool>(nameof(DisabledLook));

	/// <summary>
	/// Whether this label is a LinkLabel, i.e. whether the disabled emboss applies to it.
	///
	/// It does NOT apply to a plain Label. This is the framework's own code, not an inference from
	/// the screenshot (dotnet/winforms):
	///   * <c>Label.OnPaint</c> — when disabled it embosses only in the
	///     <c>UseCompatibleTextRendering</c> branch; the default branch draws flat
	///     <c>TextRenderer.DisabledTextColor(BackColor)</c>, which its own comment describes as
	///     "if the BackColor is darker than Control, we use ControlPaint.Dark(BackColor)".
	///   * <c>LinkLabel</c>'s disabled-control path calls <c>ControlPaint.DrawStringDisabled</c> in
	///     BOTH branches, so a disabled LinkLabel is always embossed.
	///   * <c>Control.DisabledColor</c> is the BackColor ("Normally we use BackColor"), which is why
	///     both inks here derive from it.
	/// The original never sets UseCompatibleTextRendering (checked across the whole source), and its
	/// ScalingLabel is a plain Label subclass that does not paint, so the default branch applies.
	/// Embossing every disabled caption made the plain ones differ from the original.
	/// </summary>
	public static readonly StyledProperty<bool> IsLinkProperty =
		AvaloniaProperty.Register<WinFormsLabel, bool>(nameof(IsLink));

	public bool IsLink
	{
		get => GetValue(IsLinkProperty);
		set => SetValue(IsLinkProperty, value);
	}

	/// <summary>The control's BackColor — the colour WinForms derives both disabled inks from.</summary>
	public static readonly StyledProperty<Color> BackColorProperty =
		AvaloniaProperty.Register<WinFormsLabel, Color>(nameof(BackColor), Color.FromRgb(46, 31, 21));

	public bool DisabledLook
	{
		get => GetValue(DisabledLookProperty);
		set
		{
			SetValue(DisabledLookProperty, value);
			// The dark half of the emboss is the child's own text. Dark(BackColor) is also what a
			// plain disabled Label renders as, so both kinds share it.
			_text.Foreground = value ? new SolidColorBrush(WinFormsColors.Dark(BackColor)) : EnabledForeground;
			// A disabled link is painted with the plain font, so its underline goes.
			_text.TextDecorations = value ? null : EnabledDecorations;
		}
	}

	public Color BackColor
	{
		get => GetValue(BackColorProperty);
		set => SetValue(BackColorProperty, value);
	}

	private IBrush EnabledForeground { get; set; } = Brushes.White;

	private TextDecorationCollection EnabledDecorations { get; set; }

	public string Text
	{
		get => _text.Text;
		set => _text.Text = value;
	}

	public new IBrush Foreground
	{
		get => _text.Foreground;
		set { EnabledForeground = value; if (!DisabledLook) _text.Foreground = value; }
	}

	public new double FontSize
	{
		get => _text.FontSize;
		set => _text.FontSize = value;
	}

	public new FontFamily FontFamily
	{
		get => _text.FontFamily;
		set => _text.FontFamily = value;
	}

	public TextDecorationCollection TextDecorations
	{
		get => _text.TextDecorations;
		set { EnabledDecorations = value; if (!DisabledLook) _text.TextDecorations = value; }
	}

	static WinFormsLabel() => AffectsRender<WinFormsLabel>(DisabledLookProperty, BackColorProperty);

	public override void Render(DrawingContext ctx)
	{
		base.Render(ctx);
		// Only a disabled LinkLabel is embossed; a disabled Label is flat dark text — Label.OnPaint
		// vs LinkLabel's disabled-control path in dotnet/winforms (see IsLink).
		if (!DisabledLook || !IsLink || string.IsNullOrEmpty(_text.Text)) return;

		// DrawStringDisabled's light copy, offset by (1,1); the child paints the dark copy over it.
		var light = new FormattedText(
			_text.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
			new Typeface(_text.FontFamily, _text.FontStyle, _text.FontWeight),
			_text.FontSize, new SolidColorBrush(WinFormsColors.LightLight(BackColor)));

		ctx.DrawText(light, new Point(1, 1));
	}
}
