using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using TQVaultAE.Avalonia.Rendering;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// Draws the original TQVault decorative window border (top strip with the centered title text,
/// left/right sides, bottom strip and the two bottom corners) as a hit-test-invisible overlay.
/// Geometry follows VaultForm.cs:740-826: top BorderTop.png stretched edge-to-edge (17px) painted
/// first, then sides BorderSide.png (4px) from y=3 over it, bottom BorderBottom.png (4px), bottom
/// corners at native 30x30. No top corners (top spans full width). Title: Albertus MT Light 9.5pt
/// (=12.67px), TitleTextColor #332C1C (MainForm.Designer.cs:621), centered in the 17px strip; when
/// wider than 114*factor the center 126px of BorderTop are re-stretched behind it (VaultForm.cs:757-770).
/// </summary>
public sealed class WindowFrame : Control
{
	private static readonly Bitmap Top = UiAssets.Img("BorderTop.png");
	private static readonly Bitmap Side = UiAssets.Img("BorderSide.png");
	private static readonly Bitmap Bottom = UiAssets.Img("BorderBottom.png");
	private static readonly Bitmap CornerBL = UiAssets.Img("BorderBottomLeftCorner.png");
	private static readonly Bitmap CornerBR = UiAssets.Img("BorderBottomRightCorner.png");

	public const double TopHeight = 17;
	public const double SideWidth = 4;
	public const double BottomHeight = 4;
	private const double Corner = 30;

	private static readonly Color TitleTextColor = Color.FromRgb(51, 44, 28);
	private const double TitleFontSize = 9.5 * 4 / 3; // WinForms 9.5pt -> px

	/// <summary>Window title drawn centered in the top border strip (original Form.Text).</summary>
	public static readonly StyledProperty<string> TitleProperty =
		AvaloniaProperty.Register<WindowFrame, string>(nameof(Title));

	public string Title
	{
		get => GetValue(TitleProperty);
		set => SetValue(TitleProperty, value);
	}

	static WindowFrame()
	{
		// Re-paint when the window (and thus this overlay) resizes.
		AffectsRender<WindowFrame>(BoundsProperty, TitleProperty);
	}

	public WindowFrame()
	{
		IsHitTestVisible = false;
	}

	public override void Render(DrawingContext ctx)
	{
		double w = Bounds.Width, h = Bounds.Height;
		if (w <= 0 || h <= 0) return;

		// Order mirrors VaultForm.PaintCallback: top strip (with title) first, then the sides are
		// painted OVER it starting at y = 3 * (topHeight/nativeTopHeight) = 3 at scale 1.
		if (Top is not null)
		{
			ctx.DrawImage(Top, new Rect(Top.Size), new Rect(0, 0, w, TopHeight));

			var title = Title;
			if (!string.IsNullOrEmpty(title))
			{
				var ft = new FormattedText(
					title, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
					new Typeface(UiAssets.AlbertusMTLight), TitleFontSize,
					new SolidColorBrush(TitleTextColor));
				double textX = (w - ft.Width) / 2;
				double textY = (TopHeight - ft.Height) / 2;

				// Widen the title background strip when the text outgrows it (VaultForm.cs:757-770).
				double factor = w / Top.Size.Width;
				double textBackgroundWidth = 114.0 * factor;
				if (ft.Width > textBackgroundWidth)
				{
					var srcRect = new Rect(Top.Size.Width / 2 - 61, 0, 126, Top.Size.Height);
					var destRect = new Rect(textX - 6.0 * factor, 0, ft.Width + 12.0 * factor, TopHeight);
					ctx.DrawImage(Top, srcRect, destRect);
				}

				ctx.DrawText(ft, new Point(textX, textY));
			}
		}

		double sideTop = 3;
		if (Side is not null && h > sideTop)
		{
			ctx.DrawImage(Side, new Rect(Side.Size), new Rect(0, sideTop, SideWidth, h - sideTop));
			ctx.DrawImage(Side, new Rect(Side.Size), new Rect(w - SideWidth, sideTop, SideWidth, h - sideTop));
		}
		if (Bottom is not null)
			ctx.DrawImage(Bottom, new Rect(Bottom.Size), new Rect(0, h - BottomHeight, w, BottomHeight));
		if (CornerBL is not null)
			ctx.DrawImage(CornerBL, new Rect(CornerBL.Size), new Rect(0, h - Corner, Corner, Corner));
		if (CornerBR is not null)
			ctx.DrawImage(CornerBR, new Rect(CornerBR.Size), new Rect(w - Corner, h - Corner, Corner, Corner));
	}
}
