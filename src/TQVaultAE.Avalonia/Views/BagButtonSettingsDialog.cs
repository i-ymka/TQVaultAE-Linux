using System;
using System.Collections.Generic;
using System.Linq;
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
/// Bag tab appearance — port of BagButtonSettings. A vault tab can keep the default look, or take
/// a custom icon from the game's own artwork, and can carry a label and/or its number.
///
/// The model is the reused <see cref="BagButtonIconInfo"/>, which lives on the sack and is
/// serialised into the vault file, so a customised tab travels with the vault exactly as it does in
/// the original. <see cref="BagButtonDisplayMode"/> is its flags enum and is composed here the same
/// way GetDisplayMode composes it: Default alone, or CustomIcon / Label / Number OR-ed together.
///
/// Its validation is kept too: a custom icon with no picture chosen, or Label ticked with an empty
/// label, is refused rather than saved as something that would render blank.
/// </summary>
public sealed class BagButtonSettingsDialog : DialogWindow
{
	private const double W = 900, H = 640;

	private readonly Func<RecordId, global::Avalonia.Media.Imaging.Bitmap> _decode;
	private readonly WinFormsRadioButton _defaultIcon, _customIcon;
	private readonly WinFormsCheckBox _showLabel, _showNumber;
	private readonly WinFormsTextBox _label;
	private readonly TextBlock _error;
	private readonly Border _preview;

	private RecordId _pickedOn = RecordId.Empty, _pickedOff = RecordId.Empty, _pickedOver = RecordId.Empty;

	/// <summary>The chosen configuration, or null when cancelled.</summary>
	public BagButtonIconInfo Result { get; private set; }

	private BagButtonSettingsDialog(BagButtonIconInfo current, IReadOnlyList<IconInfo> icons,
		Func<RecordId, global::Avalonia.Media.Imaging.Bitmap> decode)
		: base("Bag tab settings", W, H)
	{
		_decode = decode;

		_defaultIcon = Radio("Default icon", 16, 34);
		_customIcon = Radio("Custom icon", 180, 34);
		_showLabel = CheckBox("Label", 360, 34);
		_showNumber = CheckBox("Number", 470, 34);

		_label = new WinFormsTextBox
		{
			Width = 240,
			Height = 24,
			FontSize = 14,
			FontFamily = UiAssets.AlbertusMTLight,
			VerticalContentAlignment = VerticalAlignment.Center,
		};
		Canvas.SetLeft(_label, 600); Canvas.SetTop(_label, 32);
		Body.Children.Add(_label);

		// Live preview of what the tab will look like.
		_preview = new Border
		{
			Width = 43, Height = 38,          // inventorybag skin size
			BorderBrush = new SolidColorBrush(Color.FromRgb(0xDF, 0xBC, 0x61)),
			BorderThickness = new global::Avalonia.Thickness(1),
			Background = new SolidColorBrush(Color.FromRgb(0x2E, 0x29, 0x1F)),
		};
		Canvas.SetLeft(_preview, 16); Canvas.SetTop(_preview, 66);
		Body.Children.Add(_preview);

		_error = new TextBlock
		{
			Foreground = Brushes.IndianRed,
			FontSize = 13,
			FontFamily = UiAssets.AlbertusMTLight,
		};
		Canvas.SetLeft(_error, 80); Canvas.SetTop(_error, 74);
		Body.Children.Add(_error);

		// ---- The icon catalogue, grouped by the categories the icon service reports ----
		var columns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
		foreach (var group in icons.GroupBy(i => i.Category).OrderBy(g => g.Key.ToString()))
		{
			var stack = new StackPanel { Spacing = 2, Width = 210 };
			stack.Children.Add(new TextBlock
			{
				Text = $"{group.Key} ({group.Count()})",
				Foreground = new SolidColorBrush(Color.FromRgb(0xDF, 0xBC, 0x61)),
				FontSize = 13,
				FontFamily = UiAssets.AlbertusMTLight,
				FontWeight = FontWeight.Bold,
			});

			var wrap = new WrapPanel { Width = 205 };
			foreach (var icon in group)
			{
				var bmp = _decode(icon.On) ?? _decode(icon.Off) ?? _decode(icon.Over);
				if (bmp is null) continue;   // nothing to show is nothing to offer

				var candidate = icon;
				var cell = new Border
				{
					Width = 40, Height = 40,
					Margin = new global::Avalonia.Thickness(2),
					BorderBrush = Brushes.Transparent,
					BorderThickness = new global::Avalonia.Thickness(2),
					Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
					Child = new Image { Source = bmp, Stretch = Stretch.Uniform },
				};
				cell.PointerPressed += (_, _) =>
				{
					_pickedOn = candidate.On;
					_pickedOff = candidate.Off;
					_pickedOver = candidate.Over;
					_customIcon.IsChecked = true;
					foreach (var other in wrap.Children.OfType<Border>())
						other.BorderBrush = Brushes.Transparent;
					cell.BorderBrush = new SolidColorBrush(Color.FromRgb(0xDF, 0xBC, 0x61));
					RefreshPreview();
				};
				wrap.Children.Add(cell);
			}

			if (wrap.Children.Count == 0) continue;
			stack.Children.Add(wrap);
			columns.Children.Add(stack);
		}

		var scroll = new ScrollViewer
		{
			Width = W - 32,
			Height = H - 190,
			Content = columns,
			Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0A, 0x0A)),
			HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
		};
		Canvas.SetLeft(scroll, 16); Canvas.SetTop(scroll, 112);
		Body.Children.Add(scroll);

		var ok = Button(TQRes.GlobalOK);
		ok.Click += (_, _) => Apply();
		Canvas.SetLeft(ok, W - 320); Canvas.SetTop(ok, H - 52);
		Body.Children.Add(ok);

		var cancel = Button(TQRes.GlobalCancel);
		cancel.Click += (_, _) => { Result = null; Close(); };
		Canvas.SetLeft(cancel, W - 170); Canvas.SetTop(cancel, H - 52);
		Body.Children.Add(cancel);

		// ---- Seed from what the tab already has ----
		var info = current ?? new BagButtonIconInfo { DisplayMode = BagButtonDisplayMode.Default };
		_defaultIcon.IsChecked = info.DisplayMode == BagButtonDisplayMode.Default;
		_customIcon.IsChecked = info.DisplayMode.HasFlag(BagButtonDisplayMode.CustomIcon);
		_showLabel.IsChecked = info.DisplayMode.HasFlag(BagButtonDisplayMode.Label);
		_showNumber.IsChecked = info.DisplayMode.HasFlag(BagButtonDisplayMode.Number);
		_label.Text = info.Label ?? string.Empty;
		_pickedOn = info.On; _pickedOff = info.Off; _pickedOver = info.Over;

		_defaultIcon.IsCheckedChanged += (_, _) => RefreshPreview();
		_customIcon.IsCheckedChanged += (_, _) => RefreshPreview();
		_showLabel.IsCheckedChanged += (_, _) => RefreshPreview();
		_showNumber.IsCheckedChanged += (_, _) => RefreshPreview();
		_label.TextChanged += (_, _) => RefreshPreview();
		RefreshPreview();
	}

	/// <summary>What the tab will look like: the icon if one is chosen, over it the label or number.</summary>
	private void RefreshPreview()
	{
		var panel = new Panel();

		if (_customIcon.IsChecked == true)
		{
			var bmp = _decode(_pickedOn) ?? _decode(_pickedOff);
			if (bmp is not null) panel.Children.Add(new Image { Source = bmp, Stretch = Stretch.Uniform });
		}

		string text = _showLabel.IsChecked == true ? _label.Text : null;
		if (string.IsNullOrWhiteSpace(text) && _showNumber.IsChecked == true) text = "1";

		if (!string.IsNullOrWhiteSpace(text))
			panel.Children.Add(new TextBlock
			{
				Text = text,
				Foreground = Brushes.White,
				FontFamily = UiAssets.AlbertusMTLight,
				FontSize = 20,           // BagButtonBase draws its text at 20px
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
			});

		_preview.Child = panel;
	}

	/// <summary>
	/// GetDisplayMode + applyButton_Click's validation, unchanged: Default alone, or the flags
	/// OR-ed; a custom icon needs a picture and a ticked Label needs text.
	/// </summary>
	private void Apply()
	{
		var mode = BagButtonDisplayMode.Default;
		if (_customIcon.IsChecked == true) mode |= BagButtonDisplayMode.CustomIcon;
		if (_showLabel.IsChecked == true) mode |= BagButtonDisplayMode.Label;
		if (_showNumber.IsChecked == true) mode |= BagButtonDisplayMode.Number;

		if (_defaultIcon.IsChecked == true) mode = BagButtonDisplayMode.Default;

		if (mode != BagButtonDisplayMode.Default)
		{
			if (mode.HasFlag(BagButtonDisplayMode.CustomIcon)
				&& (RecordId.IsNullOrEmpty(_pickedOn) || RecordId.IsNullOrEmpty(_pickedOff)))
			{
				_error.Text = TQRes.BagButtonSettingsValidationMessage;
				return;
			}
			if (mode.HasFlag(BagButtonDisplayMode.Label) && string.IsNullOrWhiteSpace(_label.Text))
			{
				_error.Text = TQRes.BagButtonSettingsValidationMessage;
				return;
			}
		}

		Result = new BagButtonIconInfo
		{
			DisplayMode = mode,
			Label = _showLabel.IsChecked == true ? _label.Text?.Trim() : null,
			On = _pickedOn,
			Off = _pickedOff,
			Over = _pickedOver,
		};
		Close();
	}

	private WinFormsRadioButton Radio(string text, double x, double y)
	{
		var rb = new WinFormsRadioButton
		{
			Content = text,
			Foreground = Brushes.White,
			FontSize = 14,
			FontFamily = UiAssets.AlbertusMTLight,
			GroupName = "icon",
		};
		Canvas.SetLeft(rb, x); Canvas.SetTop(rb, y);
		Body.Children.Add(rb);
		return rb;
	}

	private WinFormsCheckBox CheckBox(string text, double x, double y)
	{
		var cb = new WinFormsCheckBox
		{
			Content = text,
			Foreground = Brushes.White,
			FontSize = 14,
			FontFamily = UiAssets.AlbertusMTLight,
		};
		Canvas.SetLeft(cb, x); Canvas.SetTop(cb, y);
		Body.Children.Add(cb);
		return cb;
	}

	private static SkinButton Button(string caption)
		=> new(UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
			caption, fontSize: 16, font: UiAssets.AlbertusMTLight)
		{ Width = 137, Height = 30 };

	/// <summary>
	/// Show the dialog and return the configuration, or null on cancel. Driven from Closed rather
	/// than by awaiting ShowDialog — that continuation does not resume in this app.
	/// </summary>
	public static Task<BagButtonIconInfo> Edit(Window owner, BagButtonIconInfo current,
		IReadOnlyList<IconInfo> icons, Func<RecordId, global::Avalonia.Media.Imaging.Bitmap> decode)
	{
		var tcs = new TaskCompletionSource<BagButtonIconInfo>();
		var dialog = new BagButtonSettingsDialog(current, icons, decode);
		dialog.Closed += (_, _) => tcs.TrySetResult(dialog.Result);
		dialog.Show(owner);
		return tcs.Task;
	}
}
