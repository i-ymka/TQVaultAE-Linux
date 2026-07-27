using System;
using Avalonia.Threading;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// Port of the original's TypeAssistant: raises <see cref="Idled"/> once the user has stopped
/// typing for <see cref="WaitingMilliSeconds"/>, so a search runs on a finished word rather than on
/// every keystroke. Each keystroke restarts the wait.
///
/// Uses a DispatcherTimer rather than a threading timer so <see cref="Idled"/> arrives on the UI
/// thread — the original's fires on a pool thread and WinForms marshals it back through the control;
/// here there is no control in between, and a handler touching the UI off-thread would be lost.
/// </summary>
public sealed class TypeAssistant
{
	private readonly DispatcherTimer _timer;

	public event EventHandler Idled;

	public int WaitingMilliSeconds
	{
		get => (int)_timer.Interval.TotalMilliseconds;
		set => _timer.Interval = TimeSpan.FromMilliseconds(value);
	}

	public TypeAssistant(int waitingMilliSeconds = 1000)
	{
		_timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(waitingMilliSeconds) };
		_timer.Tick += (_, _) =>
		{
			_timer.Stop();
			Idled?.Invoke(this, EventArgs.Empty);
		};
	}

	/// <summary>Restart the wait — called on every keystroke.</summary>
	public void TextChanged()
	{
		_timer.Stop();
		_timer.Start();
	}
}
