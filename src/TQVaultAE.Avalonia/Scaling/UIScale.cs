using System;
using TQVaultAE.Config;

namespace TQVaultAE.Avalonia.Scaling;

/// <summary>
/// Port of the original's UI scaling machinery (UIService.Scale + VaultForm.ScaleForm/
/// ScaleSize/ScalePoint/InitialScaling). This is the single source of truth for "how big is
/// the UI"; nothing in the port may hardcode a measured pixel where the original derives it
/// from Scale.
///
/// HOW THE ORIGINAL SCALES, and how that maps onto Avalonia
/// --------------------------------------------------------
/// WinForms has no rendering transform: every control paints in raw device pixels. So the
/// original scales in two places that must agree:
///   1. the control tree - VaultForm.ScaleForm() ultimately calls `this.Scale(new SizeF(s, s))`,
///      WinForms' own recursive "multiply every child's Location/Size (and Font) by s";
///   2. the custom GDI drawing inside those controls - which cannot inherit (1), so SackPanel
///      &amp; friends multiply by hand through UIService.ItemUnitSize = ITEMUNITSIZE(32) * Scale.
///
/// Avalonia DOES have a rendering/layout transform, so (1) and (2) collapse into one: our whole
/// UI is authored in the original's 1350x910 *design space* (Designer coordinates), and a single
/// LayoutTransform(ScaleTransform(s, s)) on the root reproduces `this.Scale(new SizeF(s, s))`
/// exactly - the same uniform whole-tree scale, applied once. Inside that design space a grid
/// cell therefore stays ITEMUNITSIZE (32) and lands on screen at 32 * Scale, which is precisely
/// the original's ItemUnitSize. Multiplying by Scale *again* inside the panels would square it.
/// <see cref="ItemUnitSize"/> below is that effective on-screen value, for callers that work in
/// device space (and for the --verify-scaling assertions).
///
/// NOTE ON DPI: the original runs AutoScaleMode.Dpi and additionally sets
/// UIService.Scale = CurrentAutoScaleDimensions.Width / DESIGNDPI, because WinForms' autoscaling
/// moved the controls but left the manual GDI drawing at 96 dpi. Avalonia already renders in
/// device-independent pixels and applies the monitor scaling itself (Window.RenderScaling), so
/// that DPI term is handled by the framework - folding RenderScaling in here again would scale
/// the UI twice on a HiDPI screen. What is left for us is the original's *user/window* scale,
/// i.e. UserSettings.Scale, which is what this class owns.
/// </summary>
public static class UIScale
{
	/// <summary>UIService.ITEMUNITSIZE - an item whose bitmap is 32x32 occupies a 1x1 cell.</summary>
	public const int ITEMUNITSIZE = 32;

	/// <summary>UIService.DESIGNDPI - the dpi the Designer coordinates were authored at.</summary>
	public const float DESIGNDPI = 96f;

	/// <summary>VaultForm.NORMAL_FORMWIDTH / NORMAL_FORMHEIGHT - the design size of the main form.</summary>
	public const int NORMAL_FORMWIDTH = 1350;
	public const int NORMAL_FORMHEIGHT = 910;

	/// <summary>Bounds from the UIService.Scale setter: 0.4 covers a 640x480 screen, 2.0 covers large fonts.</summary>
	public const float MINSCALE = 0.4F;
	public const float MAXSCALE = 2.0F;

	private static float _scale = 1.0F;

	/// <summary>Raised whenever <see cref="Scale"/> actually changes, so the window can re-apply it.</summary>
	public static event Action Changed;

	/// <summary>
	/// Port of UIService.Scale - same clamping, applied in the setter so no caller can escape it.
	/// </summary>
	public static float Scale
	{
		get => _scale;
		set
		{
			// Set some bounds for the scale factors (UIService.Scale setter).
			if (value < MINSCALE)
				value = MINSCALE;
			else if (value > MAXSCALE)
				value = MAXSCALE;

			if (_scale == value)
				return;

			_scale = value;
			Changed?.Invoke();
		}
	}

	/// <summary>
	/// Port of UIService.ItemUnitSize - the on-screen (device space) size of one grid cell.
	/// Inside our transformed design space a cell is <see cref="ITEMUNITSIZE"/>; this is what it
	/// measures once the root transform has been applied.
	/// </summary>
	public static int ItemUnitSize => Convert.ToInt32(ITEMUNITSIZE * _scale);

	/// <summary>Port of UIService.HalfUnitSize - integer division AFTER scaling, as in the original.</summary>
	public static int HalfUnitSize => ItemUnitSize / 2;

	/// <summary>Port of VaultForm.ScaleSize - round(size * Scale).</summary>
	public static global::Avalonia.Size ScaleSize(global::Avalonia.Size size)
		=> new(Math.Round(size.Width * _scale), Math.Round(size.Height * _scale));

	/// <summary>Port of VaultForm.ScalePoint - round(point * Scale).</summary>
	public static global::Avalonia.Point ScalePoint(global::Avalonia.Point point)
		=> new(Math.Round(point.X * _scale), Math.Round(point.Y * _scale));

	/// <summary>Scale a single design-space length. round(value * Scale), as ScaleSize/ScalePoint do.</summary>
	public static double ScaleValue(double value) => Math.Round(value * _scale);

	/// <summary>
	/// Port of VaultForm.InitialScaling: if the screen cannot fit the design size, shrink the
	/// persisted scale to fit (first-run on a small screen), then return the client size the
	/// window should open at - round(NORMAL_FORM* * Scale).
	/// </summary>
	public static global::Avalonia.Size InitialScaling(global::Avalonia.Size workingArea, UserSettings settings)
	{
		float current = settings?.Scale ?? 1.0F;
		float fitted = FitToWorkingArea(workingArea, current);

		if (settings is not null && fitted != current)
		{
			settings.Scale = fitted;
			settings.Save();
		}

		// Rescale from last saved value.
		Scale = fitted;

		return ScaledFormSize;
	}

	/// <summary>
	/// The pure half of <see cref="InitialScaling"/>: if the screen cannot fit the design size, the
	/// scale shrinks to whichever axis is tighter; it is never grown. Split out so the formula can be
	/// asserted headlessly without writing UserConfig.xml.
	/// </summary>
	public static float FitToWorkingArea(global::Avalonia.Size workingArea, float currentScale)
	{
		// The scale at which the design size exactly fills the working area.
		var fitScale = (float)Math.Min(
			workingArea.Width / (double)NORMAL_FORMWIDTH,
			workingArea.Height / (double)NORMAL_FORMHEIGHT);

		// DELIBERATE FIX vs the original. VaultForm.InitialScaling only enters this branch when the
		// working area is smaller than the DESIGN size (1350x910), so a persisted scale of e.g. 1.5
		// still asks for a 2025x1365 window on a 1920x1080 screen. On Windows that just overflows;
		// on X11 the window manager clamps (and often maximizes) the window instead, which breaks the
		// locked aspect ratio. We apply the same intent - never open larger than the screen - to the
		// SCALED size rather than only the design size. Below the design size the two agree exactly.
		if (currentScale > fitScale)
			return fitScale;

		return currentScale;
	}

	/// <summary>
	/// Port of the MaximizedBounds block in MainForm.Lifecycle (SetupFormSize): maximizing must not
	/// break the locked aspect ratio, so the maximized window is the LARGEST design-ratio rectangle
	/// that fits the working area, centred on whichever axis has slack.
	///
	/// The original assigns this to <c>Form.MaximizedBounds</c>, which makes the WINDOW itself that
	/// size. Avalonia has no equivalent property, so <c>MainWindow</c> applies the rectangle by hand.
	/// Getting this wrong is visible: letting the window keep the full working area and only fitting
	/// the CONTENT inside it leaves bands of bare background either side of the UI - the window looks
	/// like it never maximized. Same numbers, wrong place.
	/// </summary>
	public static (double X, double Y, double Width, double Height) MaximizedBounds(global::Avalonia.Size workingArea)
	{
		// FormDesignRatio = Height / Width, exactly as MainForm computes it.
		var ratio = NORMAL_FORMHEIGHT / (double)NORMAL_FORMWIDTH;

		// Wide screen (the usual case): height is the tight axis, so pillar-box horizontally.
		var heightIfFullWidth = Math.Round(workingArea.Width * ratio);
		if (heightIfFullWidth < workingArea.Height)
			return (0, Math.Round((workingArea.Height - heightIfFullWidth) / 2), workingArea.Width, heightIfFullWidth);

		// Tall screen: width is the tight axis, so letter-box vertically.
		var widthIfFullHeight = Math.Round(workingArea.Height / ratio);
		return (Math.Round((workingArea.Width - widthIfFullHeight) / 2), 0, widthIfFullHeight, workingArea.Height);
	}

	/// <summary>
	/// Port of ScaleForm(scaleFactor, useRelativeScaling: true): the new scale is the current one
	/// multiplied by the factor, and the whole operation is REJECTED (not clamped) when it would
	/// leave the 0.40-2.0 band - the original returns early rather than pinning to the bound.
	/// </summary>
	/// <returns>true when the scale was applied.</returns>
	public static bool ApplyRelative(float scaleFactor)
	{
		if (scaleFactor == 1.0F)
			return false;

		float newDBScale = _scale * scaleFactor;
		if (newDBScale > MAXSCALE || newDBScale < MINSCALE)
			return false;

		Scale = newDBScale;
		return true;
	}

	/// <summary>
	/// Port of VaultForm.ResizeFormCallback's ScaleOnResize branch - the path the Ctrl+Plus /
	/// Ctrl+Minus / Ctrl+Home shortcuts take. Unlike <see cref="ApplyRelative"/> this is ADDITIVE
	/// (UIService.Scale + delta), a delta of exactly 1.0 means "go to 1.0" rather than "+100%", and
	/// the guard is the original's own 0.39/2.01 window, which it uses to REJECT rather than clamp.
	/// </summary>
	/// <returns>true when the scale was applied.</returns>
	public static bool ApplyDelta(float delta)
	{
		if (delta == 0.0F)
			return false;

		float scale = delta == 1.0F ? delta : _scale + delta;

		if (scale < 0.39F || scale > 2.01F)
			return false;

		if (scale == _scale)
			return false;

		Scale = scale;
		return true;
	}

	/// <summary>
	/// Port of ScaleForm(1.0F, ...) / ButtonScaleTo1_Click - back to the design size.
	/// </summary>
	public static void ResetToOne() => Scale = 1.0F;

	/// <summary>
	/// Port of VaultForm.NormalizeBox: the "scale back to normal size" button only exists while
	/// the UI is actually scaled.
	/// </summary>
	public static bool NormalizeBoxVisible => _scale != 1.0F;

	/// <summary>Design size scaled to the current factor - what the window's client area should measure.</summary>
	public static global::Avalonia.Size ScaledFormSize => new(
		Math.Round(NORMAL_FORMWIDTH * (double)_scale),
		Math.Round(NORMAL_FORMHEIGHT * (double)_scale));

	/// <summary>
	/// Persist the scale the way the original does (VaultForm.ScaleForm and MainForm.Loading:
	/// USettings.Scale = UIService.Scale; USettings.Save()).
	/// </summary>
	public static void Persist(UserSettings settings)
	{
		if (settings is null || settings.Scale == _scale)
			return;

		settings.Scale = _scale;
		settings.Save();
	}
}
