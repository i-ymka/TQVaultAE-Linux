using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Application.Results;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Domain.Entities;
using TQVaultAE.Presentation;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// The search results window — port of the original's ResultsDialog. Client 1046x621 from its
/// Designer, the five columns it defines (Item / Container / ContainerType / Quality / Level) with
/// their own header strings, and picking a row raises <see cref="ResultChosen"/> so the caller can
/// navigate to the item, exactly as its ResultChanged event does.
///
/// This closes a real gap rather than adding a column of text. Search reaches every loaded vault
/// and character — more so now that pre-loading works — but highlighting only shows a hit if the
/// container happens to be on screen. Without a list, a hit in a vault the user is not looking at
/// was indistinguishable from no hit at all.
///
/// Rows are built from the reused <see cref="SearchResult"/>, so the name, its rarity colour, the
/// quality and the level requirement are the values the original shows, not recomputed here.
/// </summary>
public sealed class ResultsDialog : DialogWindow
{
	private const double W = 1046, H = 621;

	/// <summary>Raised when a row is chosen — the caller navigates to it.</summary>
	public event Action<SearchResult> ResultChosen;

	public ResultsDialog(string searchString, IReadOnlyList<SearchResult> results)
		: base(string.Format(TQRes.ResultsText, results.Count, searchString ?? string.Empty), W, H)
	{
		// Column ORDER is the Designer's: Item, Quality, Container, ContainerType, Level
		// (ResultsDialog.Designer.cs:79-84).
		//
		// The CONTENT of the last column is deliberately not the original's. PopulateDataGridView
		// passes SIX values into those five columns (ResultsDialog.cs:194-201) — it inserts
		// SackNumber before RequiredLevel — and DataGridViewRow.SetValues silently drops the extra,
		// so the column headed "Level" actually displays the bag number and the real level
		// requirement never appears at all. This dialog shows the level the header promises.
		var header = Row(
			TQRes.ResultsItem, TQRes.ResultsQuality, TQRes.ResultsContainer,
			TQRes.ResultsContainerType, TQRes.ResultsLevel, Brushes.White, bold: true);
		// Designer: the grid occupies (10,35) 1026x564 and carries its own header row
		// (ResultsDialog.Designer.cs:86,96). Ours draws the header separately, so it takes the grid's
		// top and the rows start below it.
		Canvas.SetLeft(header, 10); Canvas.SetTop(header, 35);
		Body.Children.Add(header);

		var list = new StackPanel { Spacing = 0 };
		foreach (var result in results)
		{
			var r = result;
			var line = Row(
				r.ItemName,
				r.ItemStyle.ToString(),
				r.ContainerName,
				ContainerType(r),
				r.RequiredLevel > 0 ? r.RequiredLevel.ToString() : string.Empty,
				new SolidColorBrush(r.TQColor.Color().ToAvalonia()));

			line.Background = Brushes.Transparent;
			line.Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand);
			line.PointerEntered += (_, _) => line.Background = new SolidColorBrush(Color.FromRgb(0x4A, 0x43, 0x35));
			line.PointerExited += (_, _) => line.Background = Brushes.Transparent;
			// A single click navigates and the window STAYS OPEN — that is the original's split
			// (CellClick raises ResultChanged, CellDoubleClick closes), and it is what lets you walk
			// down a list of hits one at a time instead of reopening the search for each.
			line.PointerPressed += (_, e) =>
			{
				ResultChosen?.Invoke(r);
				if (e.ClickCount >= 2) Close();
			};
			list.Children.Add(line);
		}

		var scroll = new ScrollViewer
		{
			Width = 1026,
			// The grid ends at 35 + 564 = 599; the rows start under our separate header row.
			Height = 564 - 24,
			Content = list,
			Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0A, 0x0A)),
			HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
		};
		Canvas.SetLeft(scroll, 10); Canvas.SetTop(scroll, 35 + 24);
		Body.Children.Add(scroll);

		// No OK button: the original's Results form has none — the grid fills the window and it is
		// closed from the title bar, which our dialog chrome provides. Adding one cost 53px of list.
	}

	/// <summary>
	/// Where the item lives, in the words the original's ContainerType column uses: the sack type,
	/// or the stash's own kind when it is one of the shared stashes.
	/// </summary>
	private static string ContainerType(SearchResult r)
		=> r.StashType.HasValue ? r.StashType.Value.ToString() : r.SackType.ToString();

	private static Grid Row(string item, string container, string type, string quality, string level,
		IBrush itemBrush, bool bold = false)
	{
		var grid = new Grid { Width = W - 44 };
		foreach (var w in new[] { 420d, 200d, 150d, 140d, 70d })
			grid.ColumnDefinitions.Add(new ColumnDefinition(w, GridUnitType.Pixel));

		void Cell(int col, string text, IBrush brush)
		{
			var tb = new TextBlock
			{
				Text = text ?? string.Empty,
				Foreground = brush,
				// 9pt = 12px; the original italicises only the item column.
				FontSize = 12,
				FontFamily = UiAssets.AlbertusMTLight,
				FontStyle = col == 0 && !bold ? FontStyle.Italic : FontStyle.Normal,
				FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
				Margin = new global::Avalonia.Thickness(4, 3),
				TextTrimming = TextTrimming.CharacterEllipsis,
			};
			Grid.SetColumn(tb, col);
			grid.Children.Add(tb);
		}

		Cell(0, item, itemBrush);
		Cell(1, container, Brushes.White);
		Cell(2, type, Brushes.White);
		Cell(3, quality, Brushes.White);
		Cell(4, level, Brushes.White);
		return grid;
	}
}
