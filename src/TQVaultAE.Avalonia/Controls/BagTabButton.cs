using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using TQVaultAE.Domain.Entities;
using TQVaultAE.Avalonia.Rendering;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// A bag tab skinned like the original BagButtonBase: <c>inventorybag{up,down,over}01.png</c> (43x38)
/// where up = selected, down = unselected, over = hover; the tab label (bag number) is White Albertus
/// MT Light 20px, bold on hover.
/// </summary>
public sealed class BagTabButton : Button
{
	private static readonly Bitmap Up = UiAssets.Img("inventorybagup01.png");     // selected
	private static readonly Bitmap Down = UiAssets.Img("inventorybagdown01.png"); // unselected
	private static readonly Bitmap Over = UiAssets.Img("inventorybagover01.png"); // hover

	private Image _img;
	private TextBlock _label;
	private bool _selected;

	public BagTabButton(string text)
	{
		_number = text;
		Background = Brushes.Transparent;
		BorderThickness = new Thickness(0);
		Padding = new Thickness(0);
		Cursor = new Cursor(StandardCursorType.Hand);
		if (Up is not null) { Width = Up.Size.Width; Height = Up.Size.Height; }

		Template = new FuncControlTemplate<BagTabButton>((b, ns) =>
		{
			var img = new Image { Stretch = Stretch.Fill, Source = Down };
			img.Name = "PART_Skin";
			ns.Register("PART_Skin", img);

			var label = new TextBlock
			{
				Text = text,
				Foreground = Brushes.White,
				FontFamily = UiAssets.AlbertusMTLight,
				FontSize = 20,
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

	public bool IsSelectedTab
	{
		get => _selected;
		set { _selected = value; UpdateSkin(); }
	}

	private Bitmap _customOn, _customOff, _customOver;
	private readonly string _number = null;

	/// <summary>
	/// Apply a tab's saved appearance — port of BagButtonBase.ApplyIconInfo. A custom icon replaces
	/// the three skins; the number is shown unless a custom mode is set WITHOUT the Number flag
	/// (BagButtonBase.cs:338-340); a label, when asked for, takes the text slot.
	///
	/// The original falls back to the default skin when a custom icon cannot be loaded — a vault
	/// shared from an install with DLC the reader lacks — rather than drawing an empty button.
	/// </summary>
	public void ApplyIconInfo(BagButtonIconInfo info, Func<RecordId, Bitmap> decode)
	{
		_customOn = _customOff = _customOver = null;
		string text = _number;

		if (info is not null && info.DisplayMode != BagButtonDisplayMode.Default)
		{
			if (info.DisplayMode.HasFlag(BagButtonDisplayMode.CustomIcon) && decode is not null)
			{
				_customOn = RecordId.IsNullOrEmpty(info.On) ? null : decode(info.On);
				_customOff = RecordId.IsNullOrEmpty(info.Off) ? null : decode(info.Off);
				_customOver = RecordId.IsNullOrEmpty(info.Over) ? null : decode(info.Over);

				// Not both? Fall back to the default skin, as the original does.
				if (_customOn is null || _customOff is null)
					_customOn = _customOff = _customOver = null;
			}

			text = info.DisplayMode.HasFlag(BagButtonDisplayMode.Number) ? _number : string.Empty;
			if (info.DisplayMode.HasFlag(BagButtonDisplayMode.Label) && !string.IsNullOrWhiteSpace(info.Label))
				text = info.Label;
		}

		if (_label is not null) _label.Text = text ?? string.Empty;
		UpdateSkin();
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
		// A custom icon replaces all three skins; without one the stock inventorybag art is used.
		_img.Source = _customOn is not null
			? (hover ? (_customOver ?? _customOn) : (_selected ? _customOn : _customOff))
			: (hover ? (Over ?? Up) : (_selected ? Up : Down));
		if (_label is not null) _label.FontWeight = hover ? FontWeight.Bold : FontWeight.Normal;
	}

	protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); UpdateSkin(); }
	protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); UpdateSkin(); }
}
