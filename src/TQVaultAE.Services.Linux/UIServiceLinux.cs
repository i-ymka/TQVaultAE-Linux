using System;
using System.Drawing;
using Microsoft.Extensions.Logging;
using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Domain.Entities;

namespace TQVaultAE.Services.Linux;

/// <summary>
/// Linux implementation of <see cref="IUIService"/>.
///
/// WHY THIS EXISTS. The shared services are meant to be platform-neutral, but two of them —
/// <c>GameFileService</c> and, through it, <c>VaultService</c> — take an <see cref="IUIService"/>.
/// The only implementation was the WinForms-era one in TQVaultAE.Presentation, which decodes item
/// bitmaps through System.Drawing and throws "Unable to load image data" on Linux the moment it is
/// built. That single dependency made otherwise reusable services unusable here, and forced the
/// Avalonia app to reimplement vault file operations it should have been able to call.
///
/// So the rule the port already follows for game paths, sound and file services applies here too:
/// where the original's implementation is Windows-bound, OURS is registered in its place.
///
/// Two deliberate limits:
///
/// - The bitmap members return null. Their return type is <c>System.Drawing.Bitmap</c>, which the
///   Avalonia UI cannot display anyway — this app decodes item art itself through
///   <c>AvaloniaImageConverter</c> / <c>ItemIconRenderer</c> and never asks this service for images.
///   Returning null keeps the contract satisfied without pulling System.Drawing into the process.
///   If a consumer ever does need an image from here, it will get a null rather than a wrong bitmap,
///   which is a visible failure rather than a silent one.
///
/// - Notifications are raised as events and never shown. This service has no window to show them in;
///   the Avalonia layer owns all user-facing dialogs. Anything that wants to surface these can
///   subscribe to <see cref="NotifyUserEvent"/> / <see cref="ShowMessageUserEvent"/>.
/// </summary>
public sealed class UIServiceLinux : IUIService
{
	private const float ITEMUNITSIZE = 32.0F;
	private readonly ILogger<UIServiceLinux> _log;
	private float _scale = 1.0F;

	public UIServiceLinux(ILogger<UIServiceLinux> log) => _log = log;

	/// <summary>Never used by this app; see the type summary.</summary>
	public Bitmap DefaultBitmap => null;

	public float DESIGNDPI => 96.0F;

	public int ItemUnitSize => Convert.ToInt32(ITEMUNITSIZE * Scale);

	public int HalfUnitSize => ItemUnitSize / 2;

	/// <summary>Same 0.4–2.0 clamp as the original, so any shared code sees identical behaviour.</summary>
	public float Scale
	{
		get => _scale;
		set => _scale = value < 0.4F ? 0.4F : (value > 2.0F ? 2.0F : value);
	}

	public Bitmap GetBitmap(Item itm) => null;

	public Bitmap LoadBitmap(RecordId resourceId) => null;

	public Bitmap LoadBitmap(RecordId resourceId, byte[] texData) => null;

	public Bitmap LoadRelicOverlayBitmap() => null;

	public event NotifyUserEventHandler NotifyUserEvent;
	public event ShowMessageUserEventHandler ShowMessageUserEvent;

	public void NotifyUser(string message, TQColor color = TQColor.Turquoise)
		=> NotifyUser(message, color.Color());

	public void NotifyUser(string message, Color color)
	{
		_log?.LogInformation("{Message}", message);
		NotifyUserEvent?.Invoke(this, message, color);
	}

	public ShowMessageUserEventHandlerEventArgs ShowError(string message, Exception exception = null, ShowMessageButtons Buttons = ShowMessageButtons.OKCancel)
		=> Raise(LogLevel.Error, message, exception, Buttons);

	public ShowMessageUserEventHandlerEventArgs ShowWarning(string message, Exception exception = null, ShowMessageButtons Buttons = ShowMessageButtons.OKCancel)
		=> Raise(LogLevel.Warning, message, exception, Buttons);

	public ShowMessageUserEventHandlerEventArgs ShowInfo(string message, ShowMessageButtons Buttons = ShowMessageButtons.OK)
		=> Raise(LogLevel.Information, message, null, Buttons);

	/// <summary>
	/// Raise the message for whoever is listening and report it as accepted. Nothing here can block
	/// on a user, so a caller that asks a question gets "OK" — the same answer the original gets when
	/// its message box is dismissed with the default button.
	/// </summary>
	private ShowMessageUserEventHandlerEventArgs Raise(LogLevel level, string message, Exception error, ShowMessageButtons buttons)
	{
		var args = new ShowMessageUserEventHandlerEventArgs
		{
			Level = level,
			Error = error,
			Message = message,
			Buttons = buttons,
			IsOK = true,
		};

		_log?.Log(level, error, "{Message}", message);
		ShowMessageUserEvent?.Invoke(this, args);
		return args;
	}
}
