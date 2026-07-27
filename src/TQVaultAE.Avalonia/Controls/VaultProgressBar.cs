using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using TQVaultAE.Avalonia.Rendering;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// The game-skinned progress bar — port of VaultProgressBar. Two bitmaps: the trough
/// (ProgressBar.png) drawn across the whole control, and the fill (ProgressBarFill.png) clipped to
/// Value/Maximum of the width, which is exactly what its OnPaint does.
/// </summary>
public sealed class VaultProgressBar : Control
{
	private static readonly Bitmap Background = UiAssets.Img("ProgressBar.png");
	private static readonly Bitmap Fill = UiAssets.Img("ProgressBarFill.png");

	public static readonly StyledProperty<int> ValueProperty =
		AvaloniaProperty.Register<VaultProgressBar, int>(nameof(Value));

	public static readonly StyledProperty<int> MaximumProperty =
		AvaloniaProperty.Register<VaultProgressBar, int>(nameof(Maximum));

	static VaultProgressBar()
		=> AffectsRender<VaultProgressBar>(ValueProperty, MaximumProperty, BoundsProperty);

	public VaultProgressBar()
	{
		if (Background is not null)
		{
			Width = Background.Size.Width;
			Height = Background.Size.Height;
		}
	}

	public int Value
	{
		get => GetValue(ValueProperty);
		set => SetValue(ValueProperty, value);
	}

	public int Maximum
	{
		get => GetValue(MaximumProperty);
		set => SetValue(MaximumProperty, value);
	}

	/// <summary>Increment, as the original's Increment(int) does.</summary>
	public void Increment(int by) => Value += by;

	public override void Render(DrawingContext ctx)
	{
		double w = Bounds.Width, h = Bounds.Height;
		if (w <= 0 || h <= 0) return;

		if (Background is not null)
			ctx.DrawImage(Background, new Rect(Background.Size), new Rect(0, 0, w, h));

		// factor = Value / max(1, Maximum) — the original guards the divisor the same way, so a
		// bar that was never given a maximum simply stays empty instead of dividing by zero.
		if (Value > 0 && Fill is not null)
		{
			double factor = Value / System.Math.Max(1.0, Maximum);
			if (factor > 1.0) factor = 1.0;
			ctx.DrawImage(Fill, new Rect(Fill.Size), new Rect(0, 0, w * factor, h));
		}
	}
}
