using System;
using System.Collections.Generic;
using Avalonia.Media;
using Avalonia.Platform;
using AvBitmap = Avalonia.Media.Imaging.Bitmap;

namespace TQVaultAE.Avalonia.Rendering;

/// <summary>
/// Loads the original TQVaultAE UI assets (backgrounds, borders, button skins) and the Albertus MT
/// font — vendored under <c>Assets/</c> — so the Avalonia UI matches the original 1:1.
/// </summary>
public static class UiAssets
{
	private const string Base = "avares://TQVaultAE.Avalonia/Assets/";
	private static readonly Dictionary<string, AvBitmap> _cache = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>Albertus MT (regular). Family name per the original FontService.</summary>
	public static FontFamily AlbertusMT { get; } =
		new($"{Base}Fonts/albertus mt.ttf#Albertus MT");

	/// <summary>Albertus MT Light — used for most chrome text in the original.</summary>
	public static FontFamily AlbertusMTLight { get; } =
		new($"{Base}Fonts/albertus mt light.ttf#Albertus MT Light");

	/// <summary>Load an image from <c>Assets/Img/&lt;name&gt;</c> (cached). Returns null if missing.</summary>
	public static AvBitmap Img(string name)
	{
		if (_cache.TryGetValue(name, out var cached)) return cached;
		try
		{
			using var s = AssetLoader.Open(new Uri($"{Base}Img/{name}"));
			var bmp = new AvBitmap(s);
			_cache[name] = bmp;
			return bmp;
		}
		catch { return null; }
	}
}
