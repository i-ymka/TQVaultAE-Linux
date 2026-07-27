using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// Colour chooser for character tags.
///
/// The original opens the Windows <c>ColorDialog</c> here — an OS dialog that looks nothing like
/// TQVault's own chrome, so there is no original appearance to reproduce. What matters is the CHOICE
/// it offers, so this mirrors the basic-colour grid that dialog leads with, in our own chrome, plus a
/// hex field for anything not on it (the equivalent of its "custom colours" half).
///
/// Tag colours are the background a tag chip is drawn on, so the grid is deliberately light: a dark
/// swatch would render the tag's black text unreadable.
/// </summary>
public sealed class ColorPickerDialog : DialogWindow
{
	private const double W = 372, H = 300;
	private const int Cols = 8, Cell = 34, Gap = 4, GridLeft = 24, GridTop = 44;

	// The light two thirds of the ColorDialog basic palette — see the class remark on readability.
	private static readonly string[] Palette =
	{
		"#FFFFFF", "#C0C0C0", "#FFC0C0", "#FFE0C0", "#FFFFC0", "#C0FFC0", "#C0FFFF", "#C0C0FF",
		"#FFD700", "#F0E68C", "#FFA07A", "#FFB6C1", "#DDA0DD", "#ADD8E6", "#90EE90", "#F5DEB3",
		"#E9967A", "#DEB887", "#BDB76B", "#8FBC8F", "#66CDAA", "#87CEEB", "#B0C4DE", "#D8BFD8",
		"#FF6347", "#FF8C00", "#FFFF00", "#7FFF00", "#40E0D0", "#1E90FF", "#BA55D3", "#FF69B4",
	};

	private readonly TextBox _hex;

	/// <summary>The chosen colour, or null when cancelled.</summary>
	public Color? Value { get; private set; }

	private ColorPickerDialog(string title, Color current) : base(title, W, H)
	{
		var label = new WinFormsLabel
		{
			Text = "Tag colour:",
			Foreground = Brushes.White,
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
		};
		Canvas.SetLeft(label, GridLeft); Canvas.SetTop(label, 20);
		Body.Children.Add(label);

		for (int i = 0; i < Palette.Length; i++)
		{
			var colour = Color.Parse(Palette[i]);
			var swatch = new Border
			{
				Width = Cell,
				Height = Cell,
				Background = new SolidColorBrush(colour),
				BorderBrush = Brushes.Black,
				BorderThickness = new global::Avalonia.Thickness(1),
				Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
			};
			swatch.PointerPressed += (_, _) => _hex.Text = ToHex(colour);
			Canvas.SetLeft(swatch, GridLeft + (i % Cols) * (Cell + Gap));
			Canvas.SetTop(swatch, GridTop + (i / Cols) * (Cell + Gap));
			Body.Children.Add(swatch);
		}

		var hexLabel = new WinFormsLabel
		{
			Text = "Hex:",
			Foreground = Brushes.White,
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
		};
		Canvas.SetLeft(hexLabel, GridLeft); Canvas.SetTop(hexLabel, 208);
		Body.Children.Add(hexLabel);

		_hex = new WinFormsTextBox
		{
			Width = 100,
			Height = 24,
			Text = ToHex(current),
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			VerticalContentAlignment = VerticalAlignment.Center,
		};
		Canvas.SetLeft(_hex, GridLeft + 46); Canvas.SetTop(_hex, 204);
		Body.Children.Add(_hex);

		// Live preview, so an unreadable pick is visible before it is applied.
		var preview = new Border
		{
			Width = 150,
			Height = 24,
			BorderBrush = Brushes.Black,
			BorderThickness = new global::Avalonia.Thickness(1),
			Child = new TextBlock
			{
				Text = "Tag",
				Foreground = Brushes.Black,
				FontSize = 14,
				FontFamily = UiAssets.AlbertusMTLight,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
			},
		};
		Canvas.SetLeft(preview, GridLeft + 172); Canvas.SetTop(preview, 204);
		Body.Children.Add(preview);

		void Repaint()
			=> preview.Background = new SolidColorBrush(TryParse(_hex.Text) ?? current);
		_hex.TextChanged += (_, _) => Repaint();
		Repaint();

		var ok = Button(TQRes.GlobalOK);
		ok.Click += (_, _) => { Value = TryParse(_hex.Text); Close(); };
		Canvas.SetLeft(ok, 44); Canvas.SetTop(ok, H - 50);
		Body.Children.Add(ok);

		var cancel = Button(TQRes.GlobalCancel);
		cancel.Click += (_, _) => { Value = null; Close(); };
		Canvas.SetLeft(cancel, 191); Canvas.SetTop(cancel, H - 50);
		Body.Children.Add(cancel);
	}

	private static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

	private static Color? TryParse(string text)
	{
		if (string.IsNullOrWhiteSpace(text)) return null;
		var t = text.Trim();
		if (!t.StartsWith('#')) t = "#" + t;
		return Color.TryParse(t, out var c) ? c : null;
	}

	/// <summary>
	/// Show the chooser and return the pick, or null on cancel. Driven from Closed rather than by
	/// awaiting ShowDialog — that continuation does not resume in this app.
	/// </summary>
	public static Task<Color?> Ask(Window owner, string title, Color current)
	{
		var tcs = new TaskCompletionSource<Color?>();
		var dialog = new ColorPickerDialog(title, current);
		dialog.Closed += (_, _) => tcs.TrySetResult(dialog.Value);
		dialog.Show(owner);
		return tcs.Task;
	}

	private static SkinButton Button(string caption)
		=> new(UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
			caption, fontSize: 16, font: UiAssets.AlbertusMTLight)
		{ Width = 137, Height = 30 };
}
