using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// Message box on the game-styled dialog chrome — stands in for the original's MessageBox.Show
/// (used by MainForm after the settings dialog and by validation errors). OK or Yes/No layouts,
/// MainButton skins, white 15px text.
/// </summary>
public sealed class MessageDialog : DialogWindow
{
	private const double W = 480, H = 200;

	private MessageDialog(string title, string message, bool yesNo) : base(title, W, H)
	{
		var text = new TextBlock
		{
			Text = message,
			Foreground = Brushes.White,
			FontFamily = UiAssets.AlbertusMTLight,
			FontSize = 15,
			TextWrapping = TextWrapping.Wrap,
			Width = W - 60,
		};
		Canvas.SetLeft(text, 30);
		Canvas.SetTop(text, 44);
		Body.Children.Add(text);

		SkinButton MakeButton(string caption, bool result, double x)
		{
			var b = new SkinButton(
				UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
				caption, fontSize: 16, font: UiAssets.AlbertusMTLight)
			{ Width = 137, Height = 30 };
			b.Click += (_, _) => Close(result);
			Canvas.SetLeft(b, x);
			Canvas.SetTop(b, H - 46);
			Body.Children.Add(b);
			return b;
		}

		if (yesNo)
		{
			// The original MessageBox gets OS-localized Yes/No captions; literals here.
			MakeButton("Yes", true, W / 2 - 137 - 8);
			MakeButton("No", false, W / 2 + 8);
		}
		else
		{
			MakeButton(TQRes.GlobalOK, true, (W - 137) / 2);
		}
	}

	/// <summary>
	/// A choice between several named actions plus Cancel — the original reaches for a TaskDialog when
	/// a question has more than two answers (MainForm.Export's "replace this vault / create a new one
	/// / cancel"). Returns the index of the button pressed, or -1 for Cancel.
	/// </summary>
	private MessageDialog(string title, string message, string[] choices) : base(title, ChoiceWidth(choices), H)
	{
		double w = ChoiceWidth(choices);

		var text = new TextBlock
		{
			Text = message,
			Foreground = Brushes.White,
			FontFamily = UiAssets.AlbertusMTLight,
			FontSize = 15,
			TextWrapping = TextWrapping.Wrap,
			Width = w - 60,
		};
		Canvas.SetLeft(text, 30);
		Canvas.SetTop(text, 44);
		Body.Children.Add(text);

		// The buttons sit in one row, Cancel last, centred as a group.
		var captions = new string[choices.Length + 1];
		choices.CopyTo(captions, 0);
		captions[^1] = TQRes.GlobalCancel;

		double totalWidth = captions.Length * 137 + (captions.Length - 1) * 12;
		double x = (w - totalWidth) / 2;

		for (int i = 0; i < captions.Length; i++)
		{
			int index = i == captions.Length - 1 ? -1 : i;
			var b = new SkinButton(
				UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
				captions[i], fontSize: 16, font: UiAssets.AlbertusMTLight)
			{ Width = 137, Height = 30 };
			b.Click += (_, _) => Close(index);
			Canvas.SetLeft(b, x);
			Canvas.SetTop(b, H - 46);
			Body.Children.Add(b);
			x += 137 + 12;
		}
	}

	/// <summary>Wide enough for every button to sit on one row, never narrower than the plain box.</summary>
	private static double ChoiceWidth(string[] choices)
		=> System.Math.Max(W, (choices.Length + 1) * 137 + choices.Length * 12 + 60);

	public static Task<bool> ShowOk(Window owner, string title, string message)
		=> new MessageDialog(title, message, yesNo: false).ShowDialog<bool>(owner);

	public static Task<bool> ShowYesNo(Window owner, string title, string message)
		=> new MessageDialog(title, message, yesNo: true).ShowDialog<bool>(owner);

	/// <summary>Returns the index of the chosen action, or -1 when cancelled.</summary>
	public static Task<int> ShowChoice(Window owner, string title, string message, params string[] choices)
		=> new MessageDialog(title, message, choices).ShowDialog<int>(owner);
}
