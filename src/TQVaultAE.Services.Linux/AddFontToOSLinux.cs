using System.Drawing;
using TQVaultAE.Application.Contracts.Services;

namespace TQVaultAE.Services.Linux;

/// <summary>
/// Linux stub for <see cref="IAddFontToOS"/>.
/// The Windows build hot-loads the game font (Albertus MT) into GDI+ so WinForms
/// can render with it. On Linux the Avalonia UI loads fonts natively (embedded
/// Avalonia FontFamily), so this loader is never exercised. It exists only so the
/// legacy WinForms-oriented FontService can still be constructed by the DI container.
/// </summary>
public class AddFontToOSLinux : IAddFontToOS
{
	public FontFamily AddFontToOS(string fontName, byte[] fontData) => null;
}
