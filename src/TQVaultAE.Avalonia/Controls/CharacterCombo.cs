using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using TQVaultAE.Application;
using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Avalonia.Rendering;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// Port of the original ComboBoxCharacter (UserControl 504x32, three columns 25|fill|25):
/// - left: 25x32 picture box with the game texture HUDCHARACTERBUTTONUP01 (zoomed), tooltip
///   "Character:", click opens the dropdown;
/// - middle: WHITE FixedSingle-bordered content with the black selection text — PlayerSave.ToString():
///   "Name, Class - Level : N" (13pt = 17.33px);
/// - right: 25x32 tools button on the HUDMENUSKILLBUTTON{UP,DOWN,OVER}01 skins;
/// - dropdown (ComboBoxCharacterDropDown): white scrollable panel, 500 wide, rows 60px
///   (ComboBoxCharacterItem.BASE_HEIGHT), max 5 visible; each row shows name (13pt), class, level,
///   header version (9.25pt) and the masteries subtitle; hover = SystemColors.MenuHighlight.
/// The dropdown is hosted on an in-window popup layer (same reasoning as the tooltips: reliable
/// across Linux WMs / Wayland compositors).
/// </summary>
public sealed class CharacterCombo : Grid
{
	// Measured on the running original: control 642x32, char picture box 29 wide,
	// tools button 25 wide (the Designer's 504 grows at runtime).
	private const double IconW = 29, ToolsW = 25, BoxH = 32;
	private const double RowHeight = 60;           // ComboBoxCharacterItem.BASE_HEIGHT
	private const int MaxVisibleItems = 5;
	private const double DropDownWidth = 500;

	private static readonly IBrush HoverBrush = new SolidColorBrush(Color.FromRgb(51, 153, 255)); // SystemColors.MenuHighlight
	// The white field's FixedSingle border renders #646464 (measured on the running original).
	private static readonly IBrush Border3d = new SolidColorBrush(Color.FromRgb(100, 100, 100));

	private readonly TextBlock _nameLabel;
	private readonly Border _dropdown;
	private readonly StackPanel _rows;
	private readonly ScrollViewer _scroll;

	private readonly Func<string, PlayerInfo> _info;

	/// <summary>
	/// Tags assigned to a character, with their colours — supplied by the host rather than resolved
	/// here so this control keeps taking no service dependency. The original draws exactly this in
	/// its dropdown row (ComboBoxCharacterItem: a "Tags :" label and one label per tag, each with
	/// BackColor = the tag's colour), which is the only place a tag colour is ever seen.
	/// </summary>
	public Func<string, IReadOnlyList<(string Name, global::System.Drawing.Color Color)>> TagsOf { get; set; }
	private readonly ITranslationService _tr;

	private Canvas _popupHost;
	private IReadOnlyList<string> _items = Array.Empty<string>();
	private int _selectedIndex = -1;
	// PlayerSave.Info is null until the dropdown rows load it (lazy .chr parse) — before that the
	// closed field shows the bare name, exactly like PlayerSave.ToString() with Info == null.
	private bool _infoLoaded;

	/// <summary>Raised with the character name when the user picks a row (SelectedIndexChanged).</summary>
	public event Action<string> SelectionChanged;
	/// <summary>Raised when the tools button is clicked (original opens the character context menu).</summary>
	public event Action ToolsRequested;

	public CharacterCombo(Func<string, Bitmap> loadTexture, Func<string, PlayerInfo> info, ITranslationService translations)
	{
		_info = info;
		_tr = translations;

		Width = 642;
		Height = BoxH;
		ColumnDefinitions.Add(new ColumnDefinition(IconW, GridUnitType.Pixel));
		ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		ColumnDefinitions.Add(new ColumnDefinition(ToolsW, GridUnitType.Pixel));

		// Left: character picture box (HUDCHARACTERBUTTONUP01, Zoom).
		var iconTex = loadTexture?.Invoke(@"INGAMEUI\HUDCHARACTERBUTTONUP01.TEX");
		Control icon = iconTex is not null
			? new Image { Source = iconTex, Stretch = Stretch.Uniform, Width = IconW, Height = BoxH }
			: new Border { Background = Brushes.Transparent, Width = IconW, Height = BoxH };
		ToolTip.SetTip(icon, "Character:");
		icon.PointerPressed += (_, e) => { ToggleDropDown(); e.Handled = true; };
		icon.Cursor = new Cursor(StandardCursorType.Hand);
		SetColumn(icon, 0);
		Children.Add(icon);

		// Middle: white content with the black selection text (original 13pt = 17.33px).
		_nameLabel = new TextBlock
		{
			Foreground = Brushes.Black,
			FontFamily = UiAssets.AlbertusMTLight,
			FontSize = 13 * 4.0 / 3,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(3, 0, 3, 0),
		};
		var content = new Border
		{
			Background = Brushes.White,
			BorderBrush = Border3d,
			BorderThickness = new Thickness(1),
			Child = _nameLabel,
			Cursor = new Cursor(StandardCursorType.Hand),
		};
		content.PointerPressed += (_, e) => { ToggleDropDown(); e.Handled = true; };
		SetColumn(content, 1);
		Children.Add(content);

		// Right: tools button (HUDMENUSKILLBUTTON skins).
		var toolsUp = loadTexture?.Invoke(@"INGAMEUI\HUDMENUSKILLBUTTONUP01.TEX");
		var toolsOver = loadTexture?.Invoke(@"INGAMEUI\HUDMENUSKILLBUTTONOVER01.TEX");
		var toolsDown = loadTexture?.Invoke(@"INGAMEUI\HUDMENUSKILLBUTTONDOWN01.TEX");
		var tools = new SkinButton(toolsUp, toolsOver, toolsDown) { Width = ToolsW, Height = BoxH, WinFormsContentInset = true };
		tools.Click += (_, _) => ToolsRequested?.Invoke();
		SetColumn(tools, 2);
		Children.Add(tools);

		// Dropdown (hidden until opened; added to the popup layer via AttachPopupHost).
		_rows = new StackPanel { Spacing = 0 };
		_scroll = new ScrollViewer
		{
			Content = _rows,
			HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
		};
		_dropdown = new Border
		{
			Background = Brushes.White,
			BorderBrush = Border3d,
			BorderThickness = new Thickness(1),
			Width = DropDownWidth,
			Child = _scroll,
			IsVisible = false,
		};
	}

	/// <summary>The layer (hit-test-visible, above the window content) that hosts the dropdown.</summary>
	public void AttachPopupHost(Canvas host)
	{
		_popupHost = host;
		if (!host.Children.Contains(_dropdown))
			host.Children.Add(_dropdown);
	}

	public bool IsDropDownOpen => _dropdown.IsVisible;

	public void CloseDropDown() => _dropdown.IsVisible = false;

	/// <summary>True when the point (in popup-host coordinates) is inside the open dropdown.</summary>
	public bool DropDownContains(Point hostPoint)
	{
		if (!_dropdown.IsVisible) return false;
		double x = Canvas.GetLeft(_dropdown), y = Canvas.GetTop(_dropdown);
		return hostPoint.X >= x && hostPoint.X <= x + _dropdown.Bounds.Width
			&& hostPoint.Y >= y && hostPoint.Y <= y + _dropdown.Bounds.Height;
	}

	public void SetItems(IReadOnlyList<string> items)
	{
		_items = items ?? Array.Empty<string>();
		_selectedIndex = -1;
		// The original never leaves this box blank: with characters it prompts to pick one, and with
		// none it SAYS there are none (MainForm.Player.cs:74-77). A blank box reads as a broken tool
		// on a machine where the saves were not found — which is exactly the case that needs the words.
		_nameLabel.Text = _items.Count > 0
			? TQVaultAE.Presentation.Resources.MainFormSelectCharacter
			: TQVaultAE.Presentation.Resources.MainFormNoCharacters;
		_infoLoaded = false;   // rows (and their .chr header parses) are rebuilt on first open
	}

	/// <summary>Name of the selected character, or null when nothing is selected.</summary>
	public string SelectedName
		=> _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;

	public int SelectedIndex
	{
		get => _selectedIndex;
		set
		{
			if (value < 0 || value >= _items.Count || value == _selectedIndex) return;
			_selectedIndex = value;
			// PlayerSave.ToString(): the live original shows "Name, Class - Level : N" once the
			// save Info is in (it loads right after startup) — verified against the running 5.0.
			_nameLabel.Text = ClosedText(_items[value]);
			SelectionChanged?.Invoke(_items[value]);
		}
	}

	private void ToggleDropDown()
	{
		if (_dropdown.IsVisible) { CloseDropDown(); return; }
		if (_popupHost is null || _items.Count == 0) return;

		// Opening the dropdown is what loads each save's Info (lazy .chr header parse) — until then
		// the closed field shows only the character name, as the original does after auto-load.
		if (!_infoLoaded)
		{
			_infoLoaded = true;
			BuildRows();
			if (_selectedIndex >= 0)
				_nameLabel.Text = ClosedText(_items[_selectedIndex]);
		}

		// Original AdjustLocation: directly under the combo.
		var below = this.TranslatePoint(new Point(0, Height), _popupHost) ?? new Point(0, 0);
		Canvas.SetLeft(_dropdown, below.X);
		Canvas.SetTop(_dropdown, below.Y);
		_scroll.Height = Math.Min(_items.Count, MaxVisibleItems) * RowHeight;
		_dropdown.IsVisible = true;
	}

	private void BuildRows()
	{
		_rows.Children.Clear();
		for (int i = 0; i < _items.Count; i++)
		{
			int idx = i;
			var row = BuildRow(_items[i]);
			row.PointerPressed += (_, e) =>
			{
				CloseDropDown();
				SelectedIndex = idx;
				e.Handled = true;
			};
			_rows.Children.Add(row);
		}
	}

	/// <summary>One 60px dropdown row (ComboBoxCharacterItem): name 13pt, class/level/header 9.25pt
	/// on the first line, masteries subtitle below; white bg, MenuHighlight on hover.</summary>
	private Border BuildRow(string name)
	{
		var pi = SafeInfo(name);

		var line1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
		line1.Children.Add(new TextBlock
		{
			Text = name,
			Foreground = Brushes.Black,
			FontFamily = UiAssets.AlbertusMT,
			FontSize = 13 * 4.0 / 3,
			VerticalAlignment = VerticalAlignment.Center,
		});
		if (pi is not null)
		{
			void Add(string text)
			{
				if (string.IsNullOrWhiteSpace(text)) return;
				line1.Children.Add(new TextBlock
				{
					Text = text,
					Foreground = Brushes.Black,
					FontFamily = UiAssets.AlbertusMT,
					FontSize = 9.25 * 4.0 / 3,
					VerticalAlignment = VerticalAlignment.Center,
				});
			}
			Add(ClassName(pi));
			Add(pi.CurrentLevel > 0 ? $"{LevelLabel()} : {pi.CurrentLevel}" : null);
			Add(pi.HeaderVersion.ToString());
		}

		var stack = new StackPanel { Spacing = 2, Margin = new Thickness(6, 4) };
		stack.Children.Add(line1);

		var tags = TagsOf?.Invoke(name);
		if (tags is { Count: > 0 })
		{
			var tagLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
			tagLine.Children.Add(new TextBlock
			{
				Text = $"{TQVaultAE.Presentation.Resources.GlobalTags} : ",
				Foreground = Brushes.Black,
				FontFamily = UiAssets.AlbertusMTLight,
				FontSize = 9.25 * 4.0 / 3,
				VerticalAlignment = VerticalAlignment.Center,
			});
			foreach (var (tagName, colour) in tags)
			{
				tagLine.Children.Add(new Border
				{
					Background = new SolidColorBrush(Color.FromRgb(colour.R, colour.G, colour.B)),
					Padding = new Thickness(4, 0),
					Child = new TextBlock
					{
						Text = tagName,
						Foreground = Brushes.Black,
						FontFamily = UiAssets.AlbertusMTLight,
						FontSize = 9.25 * 4.0 / 3,
					},
				});
			}
			stack.Children.Add(tagLine);
		}

		var masteries = pi is not null ? Masteries(pi) : null;
		if (!string.IsNullOrWhiteSpace(masteries))
		{
			stack.Children.Add(new TextBlock
			{
				Text = masteries,
				Foreground = Brushes.Black,
				FontFamily = UiAssets.AlbertusMTLight,
				FontSize = 9.25 * 4.0 / 3,
			});
		}

		var row = new Border
		{
			Background = Brushes.White,
			Height = RowHeight,
			Child = stack,
			Cursor = new Cursor(StandardCursorType.Hand),
		};
		row.PointerEntered += (_, _) => row.Background = HoverBrush;
		row.PointerExited += (_, _) => row.Background = Brushes.White;
		return row;
	}

	/// <summary>Closed-state text — PlayerSave.ToString(): "Name, Class - Level : N".</summary>
	private string ClosedText(string name)
	{
		var pi = SafeInfo(name);
		if (pi is null) return name;

		string cls = ClassName(pi);
		string text = name;
		if (!string.IsNullOrWhiteSpace(cls)) text += $", {cls}";
		if (pi.CurrentLevel > 0)
		{
			if (!string.IsNullOrWhiteSpace(cls)) text += " -";
			text += $" {LevelLabel()} : {pi.CurrentLevel}";
		}
		return text;
	}

	private PlayerInfo SafeInfo(string name)
	{
		try { return _info?.Invoke(name); }
		catch { return null; }
	}

	private string LevelLabel()
	{
		if (_tr is not null && _tr.TryTranslateXTag("tagMenuImport05", out var t, removeAllTQTags: true, doCleanup: true) && !string.IsNullOrWhiteSpace(t))
			return t;
		return "Level";
	}

	private string ClassName(PlayerInfo pi)
	{
		if (string.IsNullOrEmpty(pi.Class)) return null;
		if (_tr is not null && _tr.TryTranslateXTag(pi.Class, out var t, removeAllTQTags: true, doCleanup: true) && !string.IsNullOrWhiteSpace(t))
			return t;
		return pi.Class;
	}

	private string Masteries(PlayerInfo pi)
	{
		if (_tr is null || string.IsNullOrEmpty(pi.Class)) return null;
		try
		{
			var m = _tr.TranslateMastery(pi.Class);
			return string.IsNullOrWhiteSpace(m) ? null : m;
		}
		catch { return null; }
	}
}
