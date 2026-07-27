using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// A one-line text prompt in the app's own chrome — the equivalent of the original's InputDialog
/// (TQVaultAE.GUI/InputDialog.cs), used wherever a name has to be typed and there is nowhere
/// sensible to put a field.
/// </summary>
public sealed class TextPromptDialog : DialogWindow
{
	private const double W = 380, H = 170;

	private readonly TextBox _box;

	/// <summary>The typed text, or null when cancelled.</summary>
	public string Value { get; private set; }

	private TextPromptDialog(string title, string caption) : base(title, W, H)
	{
		var label = new WinFormsLabel
		{
			Text = caption,
			Foreground = Brushes.White,
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
		};
		Canvas.SetLeft(label, 16); Canvas.SetTop(label, 38);
		Body.Children.Add(label);

		_box = new WinFormsTextBox
		{
			Width = 348,
			Height = 24,
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			VerticalContentAlignment = VerticalAlignment.Center,
		};
		Canvas.SetLeft(_box, 16); Canvas.SetTop(_box, 62);
		Body.Children.Add(_box);

		var ok = Button(TQRes.GlobalOK);
		ok.Click += (_, _) => { Value = _box.Text?.Trim(); Close(); };
		Canvas.SetLeft(ok, 48); Canvas.SetTop(ok, H - 52);
		Body.Children.Add(ok);

		var cancel = Button(TQRes.GlobalCancel);
		cancel.Click += (_, _) => { Value = null; Close(); };
		Canvas.SetLeft(cancel, 195); Canvas.SetTop(cancel, H - 52);
		Body.Children.Add(cancel);
	}

	/// <summary>
	/// Show the prompt and return what was typed, or null on cancel. Driven from Closed rather than
	/// by awaiting ShowDialog: that continuation has repeatedly failed to resume in this app, losing
	/// everything after it silently.
	/// </summary>
	public static Task<string> Ask(Window owner, string title, string caption)
	{
		var tcs = new TaskCompletionSource<string>();
		var dialog = new TextPromptDialog(title, caption);
		dialog.Closed += (_, _) => tcs.TrySetResult(dialog.Value);
		dialog.Show(owner);
		return tcs.Task;
	}

	private static SkinButton Button(string caption)
		=> new(UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
			caption, fontSize: 16, font: UiAssets.AlbertusMTLight)
		{ Width = 137, Height = 30 };
}
