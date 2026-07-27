using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// The original's Item BG Alpha slider is a stock WinForms <c>TrackBar</c>
/// (ItemBGColorOpacityTrackBar, Size 304x45, Maximum 255, TickFrequency 5), so its look is the
/// system's. An Avalonia <c>Slider</c> looks nothing like it and, worse, lays out differently: it
/// reserved a tall box with the groove centred, which put our groove 22px below the reference's and
/// made the whole Gfx / Audio group 10px too tall, drifting the two groups underneath it.
///
/// Every number is measured on the reference capture of the running original,
/// stated relative to the control's top-left (the control sits at 858,176 there):
///   groove  x 8..295 (288 wide), y 6..9 — outer rows #D6D6D6, the two inner rows #E7EAEA
///   ticks   1px wide, 3px tall at y 20..22, #C4C4C4, one per TickFrequency step
///   thumb   11 wide, 19 tall: a rectangle down to y 13 then a triangle tip at y 18, #0078D7
///   travel  thumb centre runs x 13..290, i.e. the groove inset by half a thumb at each end
/// The thumb centre measured at x=887 on the reference works back to value 15 through that travel,
/// which is exactly the Designer's TrackBar.Value — the geometry is self-consistent.
/// </summary>
public sealed class WinFormsTrackBar : Control
{
	/// <summary>Designer Size of ItemBGColorOpacityTrackBar.</summary>
	public const double DesignWidth = 304, DesignHeight = 45;

	private const double GrooveInset = 8;      // groove starts 8px in on both sides
	private const double GrooveTop = 6, GrooveHeight = 4;
	private const double ThumbWidth = 11, ThumbHeight = 19, ThumbBodyHeight = 14;
	private const double TickTop = 20, TickHeight = 3;

	private static readonly IBrush GrooveEdge = new SolidColorBrush(Color.FromRgb(214, 214, 214));
	private static readonly IBrush GrooveFill = new SolidColorBrush(Color.FromRgb(231, 234, 234));
	private static readonly IBrush TickBrush = new SolidColorBrush(Color.FromRgb(196, 196, 196));
	private static readonly IBrush ThumbBrush = new SolidColorBrush(Color.FromRgb(0, 120, 215));

	public static readonly StyledProperty<double> MinimumProperty =
		AvaloniaProperty.Register<WinFormsTrackBar, double>(nameof(Minimum), 0);

	public static readonly StyledProperty<double> MaximumProperty =
		AvaloniaProperty.Register<WinFormsTrackBar, double>(nameof(Maximum), 255);

	public static readonly StyledProperty<double> ValueProperty =
		AvaloniaProperty.Register<WinFormsTrackBar, double>(nameof(Value), 0);

	public static readonly StyledProperty<double> TickFrequencyProperty =
		AvaloniaProperty.Register<WinFormsTrackBar, double>(nameof(TickFrequency), 5);

	public double Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
	public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
	public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
	public double TickFrequency { get => GetValue(TickFrequencyProperty); set => SetValue(TickFrequencyProperty, value); }

	/// <summary>Raised as the value changes, like the original's Scroll event.</summary>
	public event EventHandler Scroll;

	static WinFormsTrackBar()
	{
		AffectsRender<WinFormsTrackBar>(ValueProperty, MinimumProperty, MaximumProperty, TickFrequencyProperty);
	}

	public WinFormsTrackBar()
	{
		Width = DesignWidth;
		Height = DesignHeight;
		Focusable = true;
		Cursor = new Cursor(StandardCursorType.Hand);
	}

	private double TravelStart => GrooveInset + ThumbWidth / 2;
	private double TravelEnd => Bounds.Width - GrooveInset - ThumbWidth / 2;

	private double ThumbCentre
	{
		get
		{
			double span = Math.Max(1, Maximum - Minimum);
			double t = Math.Clamp((Value - Minimum) / span, 0, 1);
			return TravelStart + t * (TravelEnd - TravelStart);
		}
	}

	public override void Render(DrawingContext ctx)
	{
		double w = Bounds.Width;
		if (w <= 0) return;

		// Groove: a 4px bar, its top and bottom rows a shade darker than the two inside.
		double gx = GrooveInset, gw = w - 2 * GrooveInset;
		ctx.FillRectangle(GrooveEdge, new Rect(gx, GrooveTop, gw, GrooveHeight));
		ctx.FillRectangle(GrooveFill, new Rect(gx, GrooveTop + 1, gw, GrooveHeight - 2));

		// Ticks, one per TickFrequency step across the thumb's travel.
		double span = Math.Max(1, Maximum - Minimum), step = Math.Max(1, TickFrequency);
		for (double v = Minimum; v <= Maximum + 0.001; v += step)
		{
			double x = Math.Round(TravelStart + (v - Minimum) / span * (TravelEnd - TravelStart));
			ctx.FillRectangle(TickBrush, new Rect(x, TickTop, 1, TickHeight));
		}

		// Thumb: rectangle with a triangular tip pointing down at the ticks (TickStyle.BottomRight).
		double cx = ThumbCentre, half = ThumbWidth / 2;
		var geo = new StreamGeometry();
		using (var g = geo.Open())
		{
			g.BeginFigure(new Point(cx - half, 0), true);
			g.LineTo(new Point(cx + half, 0));
			g.LineTo(new Point(cx + half, ThumbBodyHeight));
			g.LineTo(new Point(cx, ThumbHeight));
			g.LineTo(new Point(cx - half, ThumbBodyHeight));
			g.EndFigure(true);
		}
		ctx.DrawGeometry(ThumbBrush, null, geo);
	}

	private bool _dragging;

	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);
		_dragging = true;
		e.Pointer.Capture(this);
		SetValueFromPointer(e.GetPosition(this).X);
	}

	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		if (_dragging) SetValueFromPointer(e.GetPosition(this).X);
	}

	protected override void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);
		_dragging = false;
		e.Pointer.Capture(null);
	}

	private void SetValueFromPointer(double x)
	{
		double lo = TravelStart, hi = TravelEnd;
		double t = hi > lo ? Math.Clamp((x - lo) / (hi - lo), 0, 1) : 0;
		double v = Math.Round(Minimum + t * (Maximum - Minimum));
		if (Math.Abs(v - Value) < 0.5) return;
		Value = v;
		Scroll?.Invoke(this, EventArgs.Empty);
	}
}
