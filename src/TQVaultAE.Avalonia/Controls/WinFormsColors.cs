using Avalonia.Media;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// Port of <c>ControlPaint</c>'s HLS colour maths (System.Windows.Forms), which the original relies
/// on without ever naming a colour: WinForms renders disabled text with
/// <c>ControlPaint.DrawStringDisabled</c>, i.e. the string in <c>LightLight(backColor)</c> offset by
/// (1,1) and then in <c>Dark(backColor)</c> on top — the classic embossed look.
///
/// Verified against the reference capture rather than assumed. The disabled "How to play..." link
/// there is drawn in exactly two inks, the light one sitting 1px below the dark one, and for the
/// dialog's BackColor (46,31,21) these functions reproduce both values exactly:
///     Dark      -> (16, 11, 7)    == the reference's dark ink
///     LightLight -> (186, 136, 103) == the reference's light ink
/// </summary>
public static class WinFormsColors
{
	private const int HLSMax = 240, RGBMax = 255, Undefined = 160;
	private const int ShadowAdj = -333, HighlightAdj = 500;

	/// <summary>ControlPaint.Dark(baseColor) — HLSColor.Darker(0.5).</summary>
	public static Color Dark(Color c)
	{
		var (hue, lum, sat) = ToHls(c);
		int zeroLum = NewLuma(lum, ShadowAdj);
		return FromHls(hue, zeroLum - (int)(zeroLum * 0.5f), sat);
	}

	/// <summary>ControlPaint.LightLight(baseColor) — HLSColor.Lighter(1.0).</summary>
	public static Color LightLight(Color c)
	{
		var (hue, lum, sat) = ToHls(c);
		int oneLum = NewLuma(lum, HighlightAdj);
		return FromHls(hue, lum + (int)((oneLum - lum) * 1.0f), sat);
	}

	private static (int Hue, int Lum, int Sat) ToHls(Color c)
	{
		int r = c.R, g = c.G, b = c.B;
		int max = r > g ? (r > b ? r : b) : (g > b ? g : b);
		int min = r < g ? (r < b ? r : b) : (g < b ? g : b);
		int sum = max + min;

		int lum = (sum * HLSMax + RGBMax) / (2 * RGBMax);
		int dif = max - min;
		if (dif == 0) return (Undefined, lum, 0);

		int sat = lum <= HLSMax / 2
			? (dif * HLSMax + sum / 2) / sum
			: (dif * HLSMax + (2 * RGBMax - sum) / 2) / (2 * RGBMax - sum);

		int rdif = ((max - r) * 60 * HLSMax / 360 + dif / 2) / dif;
		int gdif = ((max - g) * 60 * HLSMax / 360 + dif / 2) / dif;
		int bdif = ((max - b) * 60 * HLSMax / 360 + dif / 2) / dif;

		int hue = r == max ? bdif - gdif
			: g == max ? HLSMax / 3 + rdif - bdif
			: 2 * HLSMax / 3 + gdif - rdif;
		if (hue < 0) hue += HLSMax;
		if (hue > HLSMax) hue -= HLSMax;
		return (hue, lum, sat);
	}

	/// <summary>
	/// HLSColor.NewLuma. Note the positive branch uses (HLSMax + 1) * n, NOT (241 - luminosity) * n —
	/// getting that wrong puts the light ink at (175,118,80) instead of the reference's (186,136,103).
	/// </summary>
	private static int NewLuma(int lum, int n)
	{
		if (n == 0) return lum;
		if (n > 0) return (int)((lum * (1000L - n) + (HLSMax + 1L) * n) / 1000);
		return lum * (n + 1000) / 1000;
	}

	private static Color FromHls(int hue, int lum, int sat)
	{
		if (sat == 0)
		{
			byte v = (byte)(lum * RGBMax / HLSMax);
			return Color.FromRgb(v, v, v);
		}

		int magic2 = lum <= HLSMax / 2
			? (lum * (HLSMax + sat) + HLSMax / 2) / HLSMax
			: lum + sat - (lum * sat + HLSMax / 2) / HLSMax;
		int magic1 = 2 * lum - magic2;

		byte Component(int h)
		{
			if (h < 0) h += HLSMax;
			if (h > HLSMax) h -= HLSMax;
			int v = h < HLSMax / 6 ? magic1 + ((magic2 - magic1) * h + HLSMax / 12) / (HLSMax / 6)
				: h < HLSMax / 2 ? magic2
				: h < HLSMax * 2 / 3 ? magic1 + ((magic2 - magic1) * (HLSMax * 2 / 3 - h) + HLSMax / 12) / (HLSMax / 6)
				: magic1;
			return (byte)((v * RGBMax + HLSMax / 2) / HLSMax);
		}

		return Color.FromRgb(Component(hue + HLSMax / 3), Component(hue), Component(hue - HLSMax / 3));
	}
}
