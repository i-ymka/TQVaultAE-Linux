using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// A button skinned with the original TQVault graphics: three bitmaps (Up / Over / Down) swapped on
/// pointer state, transparent chrome, centered text. Mirrors the WinForms <c>ScalingButton</c> with
/// <c>UseCustomGraphic = true</c> (skin swap on enter/press, dark-brown #332C1C text over the skin).
/// </summary>
public sealed class SkinButton : Button
{
	private readonly Bitmap _up, _over, _down;
	private Image _img;

	/// <summary>
	/// WinForms Flat buttons draw their Image in the CONTENT rectangle, which is inset by (1,1) —
	/// the skin lands one pixel right/down with its last row/column clipped (measured against the
	/// running original). True for every ScalingButton-derived button; the self-painting
	/// controls (autosort, bag tabs) draw at (0,0) and don't use this.
	/// </summary>
	public bool WinFormsContentInset { get; init; }

	public SkinButton(Bitmap up, Bitmap over, Bitmap down, string text = null,
		double fontSize = 12, FontFamily font = null)
	{
		_up = up; _over = over; _down = down;

		Background = Brushes.Transparent;
		BorderThickness = new Thickness(0);
		Padding = new Thickness(0);
		Foreground = new SolidColorBrush(Color.FromRgb(51, 44, 28)); // #332C1C
		FontSize = fontSize;
		if (font is not null) FontFamily = font;
		if (text is not null) Content = text;
		if (up is not null) { Width = up.Size.Width; Height = up.Size.Height; }
		HorizontalContentAlignment = HorizontalAlignment.Center;
		VerticalContentAlignment = VerticalAlignment.Center;
		Cursor = new Cursor(StandardCursorType.Hand);

		Template = new FuncControlTemplate<SkinButton>((b, ns) =>
		{
			var img = new Image { Stretch = Stretch.Fill, Source = _up };
			if (b.WinFormsContentInset)
			{
				img.RenderTransform = new TranslateTransform(1, 1);
				b.ClipToBounds = true;   // the shifted last row/column clips, as WinForms does
			}
			img.Name = "PART_Skin";
			ns.Register("PART_Skin", img);

			var cp = new ContentPresenter
			{
				Name = "PART_ContentPresenter",
				HorizontalContentAlignment = HorizontalAlignment.Center,
				VerticalContentAlignment = VerticalAlignment.Center,
				[!ContentPresenter.ContentProperty] = b[!ContentProperty],
				[!ContentPresenter.FontFamilyProperty] = b[!FontFamilyProperty],
				[!ContentPresenter.FontSizeProperty] = b[!FontSizeProperty],
				[!ContentPresenter.ForegroundProperty] = b[!ForegroundProperty],
			};

			var panel = new Panel();
			panel.Children.Add(img);
			panel.Children.Add(cp);
			return panel;
		});
	}

	protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
	{
		base.OnApplyTemplate(e);
		_img = e.NameScope.Find<Image>("PART_Skin");
		// DisabledLook is usually set while the group is being built, before there is a template to
		// paint into; re-apply it now or the template's plain skin wins and the button stays gold.
		SetSkin(_up);
	}

	private void SetSkin(Bitmap b)
	{
		if (_img is null || b is null) return;
		_img.Source = DisabledLook ? DisabledImage.Of(b) : b;
	}

	/// <summary>
	/// Draw the skin the way WinForms draws a disabled button's Image (ControlPaint.DrawImageDisabled).
	/// The original's browse buttons live inside "Autodetect Game Paths", so on the reference capture
	/// they are disabled and render grey while the same gold skin next to them (the always-enabled
	/// vault browse button) stays gold — a difference that read as a wrong asset until measured.
	/// Verified: putting our gold skin through <see cref="DisabledImage"/> reproduces the reference's
	/// grey button with a mean absolute error of 0.0 (worst channel error 0) across the whole button.
	/// </summary>
	public bool DisabledLook
	{
		get => _disabledLook;
		set
		{
			if (_disabledLook == value) return;
			_disabledLook = value;
			SetSkin(_up);
		}
	}

	private bool _disabledLook;

	protected override void OnPointerEntered(PointerEventArgs e)
	{
		base.OnPointerEntered(e);
		SetSkin(_over ?? _up);
	}

	protected override void OnPointerExited(PointerEventArgs e)
	{
		base.OnPointerExited(e);
		SetSkin(_up);
	}

	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		SetSkin(_down ?? _up);
	}

	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		SetSkin(IsPointerOver ? (_over ?? _up) : _up);
	}
}
