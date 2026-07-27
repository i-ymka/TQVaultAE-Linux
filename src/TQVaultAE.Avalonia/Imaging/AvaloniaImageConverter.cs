using System;
using System.Buffers.Binary;
using System.IO;
using AvaloniaBitmap = Avalonia.Media.Imaging.Bitmap;
using ImageMagick;

namespace TQVaultAE.Avalonia.Imaging;

/// <summary>
/// Decodes game texture / image bytes into an Avalonia <see cref="AvaloniaBitmap"/>.
/// The Windows build converts decoded pixels into a System.Drawing.Bitmap (GDI+, Windows-only);
/// here we go straight from ImageMagick (cross-platform, already a project dependency) to an
/// Avalonia bitmap via an in-memory PNG, so item icons render natively on Linux.
/// </summary>
public static class AvaloniaImageConverter
{
	/// <summary>Decode raw image bytes (DDS/PNG/JPG/… anything ImageMagick reads) to an Avalonia bitmap.</summary>
	public static AvaloniaBitmap FromImageBytes(byte[] data)
	{
		if (data is null || data.Length == 0)
			return null;
		using var image = new MagickImage(data);
		return ToAvaloniaBitmap(image);
	}

	/// <summary>Decode a TQ ".tex" resource (as returned by Database.LoadResource) to an Avalonia bitmap.</summary>
	public static AvaloniaBitmap FromTexBytes(byte[] tex)
	{
		using var image = DecodeTex(tex);
		return image is null ? null : ToAvaloniaBitmap(image);
	}

	/// <summary>Decode a TQ ".tex" resource to a MagickImage (caller disposes). Null if unrecognised.</summary>
	public static MagickImage DecodeTex(byte[] tex)
	{
		var dds = TexToDds(tex, 0, tex?.Length ?? 0);
		return dds is null ? null : new MagickImage(dds);
	}

	/// <summary>Convert a decoded <see cref="MagickImage"/> to an Avalonia bitmap (via 32-bit PNG).</summary>
	public static AvaloniaBitmap ToAvaloniaBitmap(MagickImage image)
	{
		using var ms = new MemoryStream();
		image.Format = MagickFormat.Png32;
		image.Write(ms);
		ms.Position = 0;
		return new AvaloniaBitmap(ms);
	}

	/// <summary>
	/// Unwrap a TQ ".tex" file into a plain DDS byte buffer that ImageMagick can read.
	/// A .tex is a 12-byte header followed by a DDS whose magic/pixel-format need fixing.
	/// (Same transform as Presentation.BitmapService.LoadFromTexMemory, kept dependency-free
	/// so the Avalonia layer needs no System.Drawing.) Returns null if the data is not a TEX/DDS.
	/// </summary>
	public static byte[] TexToDds(byte[] data, int offset, int count)
	{
		if (data is null || data.Length < 12)
			return null;

		var span = new ReadOnlySpan<byte>(data);
		uint magic = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(offset));

		int newTextureOffsetAdd;
		if (magic == 0x01584554) newTextureOffsetAdd = 0;         // "TEX\x01"
		else if (magic == 39339348) newTextureOffsetAdd = 1;      // alternate Atlantis/Embers variant
		else return null;

		int textureOffset = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(offset + 4));
		if (textureOffset < 0 || textureOffset > (count - offset))
			return null;

		int textureLength = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(offset + 8 + newTextureOffsetAdd));
		if (textureLength < 128 || textureLength > (count - offset - textureOffset))
			return null;

		int realOffset = offset + textureOffset + 12 + newTextureOffsetAdd;
		uint textureMagic = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(realOffset));

		// "DDS " or "DDSR"
		if (!(textureMagic == 0x52534444 || textureMagic == 0x20534444))
			return null;

		if (BinaryPrimitives.ReadInt32LittleEndian(span.Slice(realOffset + 4)) != 124 ||
			BinaryPrimitives.ReadInt32LittleEndian(span.Slice(realOffset + 76)) != 32)
			return null;

		var dds = new byte[textureLength];
		span.Slice(realOffset, textureLength).CopyTo(dds);

		dds[3] = 0x20; // "DDSR" -> "DDS "

		int bitDepth = BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan().Slice(88));
		if (bitDepth >= 24)
		{
			// Red mask
			dds[92] = 0; dds[93] = 0; dds[94] = 0xff; dds[95] = 0;
			// Green mask
			dds[96] = 0; dds[97] = 0xff; dds[98] = 0; dds[99] = 0;
			// Blue mask
			dds[100] = 0xff; dds[101] = 0; dds[102] = 0; dds[103] = 0;

			if (bitDepth == 32)
			{
				dds[80] |= 1; // DDPF_ALPHAPIXELS
				// Alpha mask
				dds[104] = 0; dds[105] = 0; dds[106] = 0; dds[107] = 0xff;
			}
		}

		dds[109] |= 0x10; // DDS caps flag

		return dds;
	}
}
