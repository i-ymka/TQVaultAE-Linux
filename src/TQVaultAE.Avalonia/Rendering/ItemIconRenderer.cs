using TQVaultAE.Avalonia.Scaling;
using System;
using System.Collections.Generic;
using TQVaultAE.Avalonia.Imaging;
using TQVaultAE.Domain.Entities;
using AvBitmap = Avalonia.Media.Imaging.Bitmap;

namespace TQVaultAE.Avalonia.Rendering;

/// <summary>
/// Decodes an item's raw <c>.tex</c> bytes (already loaded by <c>ItemProvider.GetDBData</c>) into an
/// Avalonia bitmap, caching by resource id, and derives the item's cell footprint the same way the
/// original WinForms UIService did: cell count = round(pixels / <see cref="ItemUnitSize"/>).
/// </summary>
public sealed class ItemIconRenderer
{
	/// <summary>
	/// Authored pixel size of one inventory cell. The cell FOOTPRINT of an item is scale-independent
	/// in the original too: UIService.cs:279 computes
	/// <c>itm.Width = bmp.Width * Scale / ItemUnitSize</c>, and since ItemUnitSize is
	/// <c>ITEMUNITSIZE * Scale</c>, the Scale cancels out and it reduces to
	/// <c>bmp.Width / ITEMUNITSIZE</c>. So this stays the unscaled database unit.
	/// </summary>
	public const int ItemUnitSize = UIScale.ITEMUNITSIZE;

	/// <summary>
	/// The relic-socket overlay texture (<c>Items\Relic\ItemRelicOverlay.tex</c>) the original draws on
	/// the bottom-right cell of items with a relic/charm (UIService.LoadRelicOverlayBitmap). Set by
	/// SaveGameService after the database is loaded.
	/// </summary>
	public AvBitmap RelicOverlay { get; set; }

	private readonly Dictionary<string, AvBitmap> _cache = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, AvBitmap> _dimmedCache = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// The item's icon DIMMED, for the empty half of a two-handed weapon's slot pair. The original
	/// draws it through a colour matrix of RGB x0.80 and alpha x0.60
	/// (EquipmentPanel.DrawItemShaded, EquipmentPanel.cs:1287-1294) — plain transparency alone is
	/// lighter than that, so the channels are multiplied here the same way the item accent is tinted.
	/// Cached per texture, like the normal icon. Null when the item has no texture.
	/// </summary>
	public AvBitmap GetDimmedBitmap(Item item)
	{
		if (item is null) return null;

		var key = item.TexImageResourceId?.Raw;
		if (!string.IsNullOrEmpty(key) && _dimmedCache.TryGetValue(key, out var cached))
			return cached;

		if (item.TexImage is not { Length: > 0 }) return null;

		AvBitmap result = null;
		try
		{
			using var img = AvaloniaImageConverter.DecodeTex(item.TexImage);
			if (img is not null)
			{
				img.Evaluate(ImageMagick.Channels.Red, ImageMagick.EvaluateOperator.Multiply, 0.80);
				img.Evaluate(ImageMagick.Channels.Green, ImageMagick.EvaluateOperator.Multiply, 0.80);
				img.Evaluate(ImageMagick.Channels.Blue, ImageMagick.EvaluateOperator.Multiply, 0.80);
				img.Alpha(ImageMagick.AlphaOption.Set);
				img.Evaluate(ImageMagick.Channels.Alpha, ImageMagick.EvaluateOperator.Multiply, 0.60);
				result = AvaloniaImageConverter.ToAvaloniaBitmap(img);
			}
		}
		catch { result = null; }

		if (!string.IsNullOrEmpty(key)) _dimmedCache[key] = result;
		return result;
	}

	/// <summary>
	/// Returns the decoded icon for an item and, as a side effect, sets <see cref="Item.Width"/>/
	/// <see cref="Item.Height"/> (in cells) if not already set. Returns null when the item has no
	/// texture; callers should fall back to a 1x1 footprint (already applied here).
	/// </summary>
	public AvBitmap GetBitmap(Item item)
	{
		if (item is null)
			return null;

		AvBitmap bmp = null;
		var key = item.TexImageResourceId?.Raw;

		if (!string.IsNullOrEmpty(key) && _cache.TryGetValue(key, out var cached))
		{
			bmp = cached;
		}
		else if (item.TexImage is { Length: > 0 })
		{
			try { bmp = AvaloniaImageConverter.FromTexBytes(item.TexImage); }
			catch { bmp = null; }

			if (bmp is not null && !string.IsNullOrEmpty(key))
				_cache[key] = bmp;
		}

		if (bmp is not null)
		{
			if (item.Width <= 0)
				item.Width = Math.Max(1, (int)Math.Round(bmp.PixelSize.Width / (double)ItemUnitSize));
			if (item.Height <= 0)
				item.Height = Math.Max(1, (int)Math.Round(bmp.PixelSize.Height / (double)ItemUnitSize));
		}
		else
		{
			if (item.Width <= 0) item.Width = 1;
			if (item.Height <= 0) item.Height = 1;
		}

		return bmp;
	}
}
