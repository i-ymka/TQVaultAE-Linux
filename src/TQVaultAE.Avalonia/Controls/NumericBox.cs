using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Avalonia.Rendering;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// The original's NumericUpDown: a text field with up/down buttons, bounded and stepped.
///
/// Not Avalonia's NumericUpDown, for the same reason the checkbox and combo are ours — the Fluent
/// widget looks nothing like the WinForms one. Values are held as int because everything this edits
/// (levels, points, attributes) is an int in the domain, and stepping is by the domain's own
/// increment so an attribute can never land on a value the game could not produce.
/// </summary>
public sealed class NumericBox : UserControl
{
	private readonly TextBox _text;
	private readonly int _min, _max, _step;
	private int _value;
	private bool _updating;

	/// <summary>Raised with (previous, current) after a successful change.</summary>
	public event Action<int, int> ValueChanged;

	public int Value => _value;

	public NumericBox(int min, int max, int step = 1)
	{
		_min = min;
		_max = max;
		_step = Math.Max(1, step);
		_value = min;

		_text = new WinFormsTextBox
		{
			Height = 24,
			MinHeight = 0,
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			VerticalContentAlignment = VerticalAlignment.Center,
			Text = _value.ToString(),
		};
		// Commit on every edit, but silently ignore anything unparseable so a half-typed number does
		// not snap back under the caret.
		_text.TextChanged += (_, _) =>
		{
			if (_updating) return;
			if (int.TryParse(_text.Text?.Trim(), out var typed)) Commit(typed, echo: false);
		};
		_text.LostFocus += (_, _) => Echo();

		var up = StepButton("▲", +1);
		var down = StepButton("▼", -1);

		var buttons = new StackPanel { Orientation = Orientation.Vertical, Spacing = 0, Width = 16 };
		buttons.Children.Add(up);
		buttons.Children.Add(down);

		var root = new DockPanel { LastChildFill = true };
		DockPanel.SetDock(buttons, Dock.Right);
		root.Children.Add(buttons);
		root.Children.Add(_text);

		Height = 24;
		Content = root;
	}

	/// <summary>Set the value if it is inside the bounds; returns false when it was rejected.</summary>
	public bool TrySetValue(int candidate)
	{
		if (candidate < _min || candidate > _max) return false;
		Commit(candidate, echo: true);
		return true;
	}

	private void Commit(int candidate, bool echo)
	{
		var clamped = Math.Clamp(candidate, _min, _max);
		if (clamped == _value)
		{
			if (echo) Echo();
			return;
		}

		var previous = _value;
		_value = clamped;
		if (echo) Echo();
		ValueChanged?.Invoke(previous, _value);
	}

	private void Echo()
	{
		_updating = true;
		try { _text.Text = _value.ToString(); }
		finally { _updating = false; }
	}

	private Button StepButton(string glyph, int direction)
	{
		var b = new Button
		{
			Content = glyph,
			FontSize = 7,
			Width = 16,
			Height = 12,
			Padding = new Thickness(0),
			MinWidth = 0,
			MinHeight = 0,
			CornerRadius = new CornerRadius(0),
			HorizontalContentAlignment = HorizontalAlignment.Center,
			VerticalContentAlignment = VerticalAlignment.Center,
			Background = new SolidColorBrush(Color.FromRgb(240, 240, 240)),
			Foreground = Brushes.Black,
			BorderBrush = new SolidColorBrush(Color.FromRgb(122, 122, 122)),
			BorderThickness = new Thickness(1),
		};
		b.Click += (_, _) => Commit(_value + direction * _step, echo: true);
		return b;
	}
}
