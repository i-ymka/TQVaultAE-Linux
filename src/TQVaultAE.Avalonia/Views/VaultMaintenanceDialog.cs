using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// Port of VaultMaintenanceDialog: pick a function (new / delete / copy / rename), pick a source
/// vault and/or type a target name. The dialog only COLLECTS the choice — the caller performs it,
/// exactly as in the original, where MainForm.Vault reads Action/Source/Target after ShowDialog.
///
/// Layout is the Designer's, verbatim (client 464x419): the group box at (119,38) 225x126 with its
/// four radios at y = 20/44/68/92, instructions at (12,178) 440x74, the source row at y≈275 and the
/// target row at y≈316, OK/Cancel at y=377.
/// </summary>
public sealed class VaultMaintenanceDialog : DialogWindow
{
	private const double W = 464, H = 419;

	public enum Maintenance { None = 0, New, Copy, Delete, Rename }

	/// <summary>The function the user picked. <see cref="Maintenance.None"/> when cancelled.</summary>
	public Maintenance Action { get; private set; } = Maintenance.None;

	/// <summary>Vault chosen in the source list (null for <see cref="Maintenance.New"/>).</summary>
	public string Source { get; private set; }

	/// <summary>Name typed in the target box (null for <see cref="Maintenance.Delete"/>).</summary>
	public string Target { get; private set; }

	private readonly ComboBox _sourceCombo;
	private readonly TextBox _targetBox;
	private readonly WinFormsLabel _instructions;
	private readonly WinFormsLabel _targetLabel;
	private readonly WinFormsLabel _sourceLabel;

	/// <summary>The vault names already taken — the original's IsInList check reads the same list.</summary>
	private readonly List<string> _existing;

	/// <summary>
	/// Invalid filename characters, appended to the "new vault" instructions the way the original
	/// does (DisplayInvalidChars) so the user learns the constraint before typing, not after.
	/// </summary>
	private static readonly string InvalidChars =
		" " + string.Join(" ", System.IO.Path.GetInvalidFileNameChars()
			.Where(c => !char.IsControl(c)));

	public VaultMaintenanceDialog(IEnumerable<string> vaults) : base("Vault Maintenance", W, H)
	{
		_existing = vaults?.ToList() ?? new List<string>();

		var group = new SettingsGroupBox(TQRes.MaintenanceGroup, 225, 126);

		var newRadio = Radio(TQRes.MaintenanceNewVault is null ? "Create a New Vault" : TQRes.MaintenanceNewVault);
		var deleteRadio = Radio("Delete a Vault");
		var copyRadio = Radio("Copy a Vault");
		var renameRadio = Radio("Rename a Vault");

		// Designer stacks them at 20/44/68/92 inside the group; the group's own content panel already
		// starts below the caption, so the rows only need their 24px pitch.
		foreach (var r in new[] { newRadio, deleteRadio, copyRadio, renameRadio })
			group.Content.Children.Add(r);

		Canvas.SetLeft(group, 119); Canvas.SetTop(group, 38);
		Body.Children.Add(group);

		_instructions = new WinFormsLabel
		{
			Text = TQRes.MaintenanceInstructions,
			Foreground = Brushes.White,
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			Width = 440,
			Height = 74,
		};
		Canvas.SetLeft(_instructions, 12); Canvas.SetTop(_instructions, 178);
		Body.Children.Add(_instructions);

		_sourceLabel = SmallLabel(TQRes.MaintenanceSource);
		Canvas.SetLeft(_sourceLabel, 12); Canvas.SetTop(_sourceLabel, 278);
		Body.Children.Add(_sourceLabel);

		_sourceCombo = new WinFormsComboBox
		{
			Width = 329,
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
			ItemsSource = _existing,
		};
		if (_sourceCombo.ItemCount > 0) _sourceCombo.SelectedIndex = 0;
		Canvas.SetLeft(_sourceCombo, 90); Canvas.SetTop(_sourceCombo, 275);
		Body.Children.Add(_sourceCombo);

		_targetLabel = SmallLabel(TQRes.MaintenanceTarget);
		Canvas.SetLeft(_targetLabel, 12); Canvas.SetTop(_targetLabel, 319);
		Body.Children.Add(_targetLabel);

		_targetBox = new WinFormsTextBox
		{
			Width = 329,
			Height = 24,
			FontSize = 15,
			FontFamily = UiAssets.AlbertusMTLight,
		};
		Canvas.SetLeft(_targetBox, 90); Canvas.SetTop(_targetBox, 316);
		Body.Children.Add(_targetBox);

		var ok = MainButton(TQRes.GlobalOK);
		ok.Click += (_, _) => Accept();
		Canvas.SetLeft(ok, 70); Canvas.SetTop(ok, 377);
		Body.Children.Add(ok);

		var cancel = MainButton(TQRes.GlobalCancel);
		cancel.Click += (_, _) => { Action = Maintenance.None; Close(); };
		Canvas.SetLeft(cancel, 258); Canvas.SetTop(cancel, 377);
		Body.Children.Add(cancel);

		// Per-function visibility, straight from the original's *RadioButtonCheckedChanged handlers:
		// "new" has no source, "delete" has no target, copy and rename use both.
		newRadio.IsCheckedChanged += (_, _) =>
		{
			if (newRadio.IsChecked == true)
				Select(Maintenance.New, TQRes.MaintenanceNew + InvalidChars, source: false, target: true);
		};
		deleteRadio.IsCheckedChanged += (_, _) =>
		{
			if (deleteRadio.IsChecked == true)
				Select(Maintenance.Delete, TQRes.MaintenanceDelete, source: true, target: false);
		};
		copyRadio.IsCheckedChanged += (_, _) =>
		{
			if (copyRadio.IsChecked == true)
				Select(Maintenance.Copy, TQRes.MaintenanceCopy, source: true, target: true);
		};
		renameRadio.IsCheckedChanged += (_, _) =>
		{
			if (renameRadio.IsChecked == true)
				Select(Maintenance.Rename, TQRes.MaintenanceRename, source: true, target: true);
		};

		newRadio.IsChecked = true;

		// VaultMaintenanceDialogLoad (:213-217): the target box opens PRE-FILLED with the default
		// name, selected, with the caret in it — so Create works on Enter alone.
		_targetBox.Text = TQRes.MaintenanceNewVault;
		// Focus first, THEN select: a TextBox that does not hold focus paints no selection, so
		// selecting before focusing left the default name un-highlighted and the user would have had
		// to clear it by hand — the opposite of what the pre-fill is for. Posted to the dispatcher
		// because focus cannot be taken until the window is actually shown.
		// Activated, not Opened: focus cannot be taken before the window manager has actually made the
		// dialog active, and on X11 that happens after Opened.
		bool primed = false;
		Activated += (_, _) =>
		{
			if (primed) return;
			primed = true;
			global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
			{
				_targetBox.Focus();
				_targetBox.SelectAll();
			}, global::Avalonia.Threading.DispatcherPriority.Background);
		};

		// VaultListComboBoxSelectedIndexChanged (:536-544): picking a source copies its name into the
		// target box (except when deleting, which has no target) — that is what makes Rename and Copy
		// usable without retyping the name.
		_sourceCombo.SelectionChanged += (_, _) =>
		{
			if (Action == Maintenance.Delete) return;
			if (_sourceCombo.SelectedItem is not string picked) return;
			_targetBox.Text = picked;
			_targetBox.SelectAll();
			_targetBox.Focus();
		};
	}

	private void Select(Maintenance action, string instructions, bool source, bool target)
	{
		Action = action;
		_instructions.Text = instructions;

		_sourceLabel.IsVisible = _sourceCombo.IsVisible = source;
		_sourceCombo.IsEnabled = source;
		_targetLabel.IsVisible = _targetBox.IsVisible = target;
		_targetBox.IsEnabled = target;
	}

	/// <summary>
	/// Port of VaultMaintenanceDialog.OkayButtonClick (:282-410). Each refusal SAYS WHY: an empty
	/// name, a name with a slash in it and a name that already exists each report their reason on
	/// screen rather than silently swallowing the click. The original names every one of those
	/// cases, including the duplicate check.
	/// </summary>
	private async void Accept()
	{
		Source = _sourceCombo.SelectedItem as string;
		Target = _targetBox.Text?.Trim();

		var needsTarget = Action is Maintenance.New or Maintenance.Copy or Maintenance.Rename;
		var needsSource = Action is Maintenance.Copy or Maintenance.Delete or Maintenance.Rename;

		if (needsTarget && string.IsNullOrWhiteSpace(Target))
		{
			// The original uses a different wording for the copy target than for a new vault.
			await MessageDialog.ShowOk(this, TQRes.MaintenanceInvalidName,
				Action == Maintenance.Copy ? TQRes.MaintenanceNoCopyTarget : TQRes.MaintenanceBadName);
			return;
		}

		if (needsSource && string.IsNullOrWhiteSpace(Source))
		{
			await MessageDialog.ShowOk(this, TQRes.MaintenanceInvalidSourceName, TQRes.MaintenanceSourceNoExist);
			return;
		}

		// A name that cannot become a filename is rejected here rather than failing later in the IO.
		if (needsTarget && Target.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
		{
			await MessageDialog.ShowOk(this, TQRes.MaintenanceInvalidName, TQRes.MaintenanceBadChars);
			return;
		}

		// IsInList: a target that already exists would otherwise silently clobber an existing vault.
		if (needsTarget && _existing.Any(v => string.Equals(v, Target, StringComparison.OrdinalIgnoreCase)))
		{
			await MessageDialog.ShowOk(this, TQRes.MaintenanceDuplicate,
				string.Format(System.Globalization.CultureInfo.CurrentCulture, TQRes.MaintenanceExists, Target));
			_targetBox.SelectAll();
			_targetBox.Focus();
			return;
		}

		Close();
	}

	private static WinFormsRadioButton Radio(string caption) => new()
	{
		Content = caption,
		Foreground = Brushes.White,
		FontSize = 15,
		FontFamily = UiAssets.AlbertusMTLight,
		Height = WinFormsRadioButton.RowHeight,
		MinHeight = 0,
		Margin = new Thickness(0, 0, 0, 3),   // 21 + 3 = the Designer's 24px pitch
		VerticalContentAlignment = VerticalAlignment.Center,
	};

	private static WinFormsLabel SmallLabel(string text) => new()
	{
		Text = text,
		Foreground = Brushes.White,
		FontSize = 15,
		FontFamily = UiAssets.AlbertusMTLight,
	};

	private static SkinButton MainButton(string caption)
		=> new(UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
			caption, fontSize: 16, font: UiAssets.AlbertusMTLight)
		{ Width = 137, Height = 30 };
}
