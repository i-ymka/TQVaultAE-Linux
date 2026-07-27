using System.Collections.Generic;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// WinForms' disabled-image rendering, ported: <c>ControlPaint.DrawImageDisabled</c> puts the image
/// through <c>DisabledImageAttr</c>, a colour matrix that collapses RGB onto one grey channel with
/// the weights below and then adds a constant, which is what turns the original's gold button skins
/// grey when their group is disabled.
///
/// The weights and offset are the framework's own values. They were checked against the reference
/// capture (the running original): running the gold 47x30 browse-button skin
/// out of SettingsDialog.resx through this transform reproduces the reference's disabled button
/// exactly — mean absolute error 0.0, worst channel error 0.
/// </summary>
public static class DisabledImage
{
	// ControlPaint.DisabledImageAttr: each output channel = 0.2125*R + 0.2577*G + 0.0361*B + 0.38.
	private const double WR = 0.2125, WG = 0.2577, WB = 0.0361, Offset = 0.38;

	private static readonly Dictionary<Bitmap, Bitmap> Cache = new();

	/// <summary>The disabled rendering of <paramref name="src"/>, computed once per bitmap.</summary>
	public static Bitmap Of(Bitmap src)
	{
		if (src is null) return null;
		lock (Cache)
		{
			if (Cache.TryGetValue(src, out var cached)) return cached;
			var made = Transform(src);
			Cache[src] = made;
			return made;
		}
	}

	private static Bitmap Transform(Bitmap src)
	{
		var size = new PixelSize((int)src.Size.Width, (int)src.Size.Height);
		if (size.Width <= 0 || size.Height <= 0) return src;

		int stride = size.Width * 4;
		var pixels = new byte[stride * size.Height];

		var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
		try
		{
			src.CopyPixels(new PixelRect(0, 0, size.Width, size.Height), pin.AddrOfPinnedObject(), pixels.Length, stride);
		}
		finally
		{
			pin.Free();
		}

		// Bgra8888 in memory order: B, G, R, A. Alpha is left alone (the matrix's alpha row is identity).
		for (int i = 0; i < pixels.Length; i += 4)
		{
			double g = (pixels[i + 2] * WR + pixels[i + 1] * WG + pixels[i] * WB) / 255.0 + Offset;
			byte v = (byte)(g <= 0 ? 0 : g >= 1 ? 255 : g * 255 + 0.5);
			pixels[i] = pixels[i + 1] = pixels[i + 2] = v;
		}

		var bmp = new WriteableBitmap(size, src.Dpi, PixelFormat.Bgra8888, AlphaFormat.Unpremul);
		using (var fb = bmp.Lock())
		{
			for (int y = 0; y < size.Height; y++)
				Marshal.Copy(pixels, y * stride, fb.Address + y * fb.RowBytes, stride);
		}
		return bmp;
	}
}
