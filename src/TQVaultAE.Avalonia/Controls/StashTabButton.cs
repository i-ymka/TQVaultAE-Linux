using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using TQVaultAE.Avalonia.Rendering;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// A stash-area tab skinned like the original StashPanel tabs: <c>StashTab{Up,Down,Over}.png</c>
/// (158x33), up = selected, down = unselected, over = hover. Text label ("Equipment", "Transfer
/// Area", "Storage Area", "Relic Vault").
/// </summary>
public sealed class StashTabButton : Button
{
	private static readonly Bitmap Up = UiAssets.Img("StashTabUp.png");     // selected
	private static readonly Bitmap Down = UiAssets.Img("StashTabDown.png"); // unselected
	private static readonly Bitmap Over = UiAssets.Img("StashTabOver.png"); // hover

	private Image _img;
	private TextBlock _label;
	private bool _selected;

	public StashTabButton(string text, double buttonWidth = 135)
	{
		Background = Brushes.Transparent;
		BorderThickness = new Thickness(0);
		Padding = new Thickness(0);
		Cursor = new Cursor(StandardCursorType.Hand);
		if (Up is not null) { Width = Up.Size.Width; Height = Up.Size.Height; }

		Template = new FuncControlTemplate<StashTabButton>((b, ns) =>
		{
			var img = new Image { Stretch = Stretch.Fill, Source = Down };
			img.Name = "PART_Skin";
			ns.Register("PART_Skin", img);

			// Original BagButtonBase text: White, Albertus MT Light 20px, shrunk to fit the button
			// via a BOLD measurement so hovering (bold) never changes the size (GetScaledButtonTextFont).
			var label = new TextBlock
			{
				Text = text,
				Foreground = Brushes.White,
				FontFamily = UiAssets.AlbertusMTLight,
				FontSize = ScaledFontSize(text, buttonWidth),
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
			};
			label.Name = "PART_Label";
			ns.Register("PART_Label", label);

			var panel = new Panel();
			panel.Children.Add(img);
			panel.Children.Add(label);
			return panel;
		});
	}

	/// <summary>Port of BagButtonBase.GetScaledButtonTextFont: start at 20px and shrink while the
	/// bold-measured text is wider than the button (using the longer half at a space, GetTestString).</summary>
	private static double ScaledFontSize(string text, double buttonWidth)
	{
		double size = 20;
		if (string.IsNullOrEmpty(text)) return size;

		double MeasureBold(string s, double fs) => new FormattedText(
			s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
			new Typeface(UiAssets.AlbertusMTLight, FontStyle.Normal, FontWeight.Bold), fs, Brushes.White).Width;

		// The original shrinks by halves first but its vertical pass ends as soon as the WHOLE
		// string fits one line (33px-tall tabs cannot hold two 20px lines), so the effective
		// result is: largest size at which the whole bold text fits the button width.
		while (size > 6 && MeasureBold(text, size) >= buttonWidth)
			size--;
		return size;
	}

	public bool IsSelectedTab
	{
		get => _selected;
		set { _selected = value; UpdateSkin(); }
	}

	protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
	{
		base.OnApplyTemplate(e);
		_img = e.NameScope.Find<Image>("PART_Skin");
		_label = e.NameScope.Find<TextBlock>("PART_Label");
		UpdateSkin();
	}

	private void UpdateSkin()
	{
		if (_img is null) return;
		bool hover = IsPointerOver;
		_img.Source = hover ? (Over ?? Up) : (_selected ? Up : Down);
		// Original BagButtonBase: the tab text goes bold while the mouse is over the button.
		if (_label is not null) _label.FontWeight = hover ? FontWeight.Bold : FontWeight.Normal;
	}

	protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); UpdateSkin(); }
	protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); UpdateSkin(); }
}
