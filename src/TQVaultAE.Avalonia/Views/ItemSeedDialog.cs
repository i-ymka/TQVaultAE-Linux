using System.Globalization;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Domain.Entities;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// "Change Item Seed" — port of the original's ItemSeedDialog. Geometry from its Designer
/// (ClientSize 512x418, explanation label at 15,36 604x196, seed box at 99,281 105x35, Random at
/// 245,280 171x38, OK at 68,356 and Cancel at 268,356, both 171x38) and every string from its
/// resources, including the explanation of what the seed does.
///
/// The rule is the original's too: the seed must parse and fall strictly between 1 and 0x7fff,
/// otherwise it refuses with SeedRange and keeps the dialog open. That bound is not cosmetic — the
/// seed is written into the save, and the game reads it back.
/// </summary>
public sealed class ItemSeedDialog : DialogWindow
{
	private const double W = 512, H = 418;

	private readonly TextBox _seed;
	private readonly TextBlock _error;
	private readonly Item _item;

	/// <summary>True when the seed was changed and applied.</summary>
	public bool Applied { get; private set; }

	private ItemSeedDialog(Item item) : base(TQRes.SeedText, W, H)
	{
		_item = item;

		var info = new WinFormsLabel
		{
			Text = TQRes.SeedLabel1,
			Foreground = Brushes.White,
			FontSize = 15,          // 11.25pt
			FontFamily = UiAssets.AlbertusMTLight,
			Width = 482,
		};
		Canvas.SetLeft(info, 15); Canvas.SetTop(info, 36);
		Body.Children.Add(info);

		_seed = new WinFormsTextBox
		{
			Width = 105,
			// Designer: itemSeedBox.Size = 105x35 (:82).
			Height = 35,
			Text = item.Seed.ToString(CultureInfo.CurrentCulture),
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			VerticalContentAlignment = VerticalAlignment.Center,
		};
		Canvas.SetLeft(_seed, 99); Canvas.SetTop(_seed, 281);
		Body.Children.Add(_seed);

		var random = Button(TQRes.SeedBtnRandom, 171);
		random.Click += (_, _) => _seed.Text = Item.GenerateSeed().ToString(CultureInfo.CurrentCulture);
		Canvas.SetLeft(random, 245); Canvas.SetTop(random, 280);
		Body.Children.Add(random);

		// The original raises a message box for a bad value; an inline line says the same thing
		// without a second window on top of a small dialog.
		_error = new TextBlock
		{
			Text = string.Empty,
			Foreground = Brushes.IndianRed,
			FontSize = 14,
			FontFamily = UiAssets.AlbertusMTLight,
			Width = 482,
			TextWrapping = TextWrapping.Wrap,
		};
		Canvas.SetLeft(_error, 15); Canvas.SetTop(_error, 320);
		Body.Children.Add(_error);

		var ok = Button(TQRes.GlobalOK, 171);
		ok.Click += (_, _) => Apply();
		Canvas.SetLeft(ok, 68); Canvas.SetTop(ok, 356);
		Body.Children.Add(ok);

		var cancel = Button(TQRes.GlobalCancel, 171);
		cancel.Click += (_, _) => Close();
		Canvas.SetLeft(cancel, 268); Canvas.SetTop(cancel, 356);
		Body.Children.Add(cancel);
	}

	private void Apply()
	{
		// int.TryParse plus > 0 and < 0x7fff, exactly as OKButton_Click checks.
		if (int.TryParse(_seed.Text, out int newSeed) && newSeed > 0 && newSeed < 0x7fff)
		{
			_item.Seed = newSeed;
			_item.IsModified = true;
			Applied = true;
			Close();
			return;
		}

		_error.Text = TQRes.SeedRange;
	}

	/// <summary>
	/// Show the dialog and report whether the seed was applied. Driven from Closed rather than by
	/// awaiting ShowDialog — that continuation does not resume in this app.
	/// </summary>
	public static Task<bool> Edit(Window owner, Item item)
	{
		var tcs = new TaskCompletionSource<bool>();
		var dialog = new ItemSeedDialog(item);
		dialog.Closed += (_, _) => tcs.TrySetResult(dialog.Applied);
		dialog.Show(owner);
		return tcs.Task;
	}

	private static SkinButton Button(string caption, double width)
		=> new(UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
			caption, fontSize: 16, font: UiAssets.AlbertusMTLight)
		// Designer: ButtonRandom/ButtonOk/ButtonCancel are 171x38 (ItemSeedDialog.Designer.cs:101,
		// 125, 150). Ours were 30 tall.
		{ Width = width, Height = 38 };
}
