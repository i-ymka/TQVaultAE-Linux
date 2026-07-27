using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TQVaultAE.Application.DTOs;
using TQVaultAE.Application.Results;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQVaultAE.Avalonia.SaveGame;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// The full advanced search — port of SearchDialogAdvanced. Every filter category the original
/// builds is offered here (character, type, rarity, style, quality, vault, socketed relic, socketed
/// charm, origin, set, item attribute, base attribute, prefix name, prefix attribute, suffix name,
/// suffix attribute), each value showing how many items carry it, with the same And/Or operator
/// over the ticked ones, the same five quick filters and the same requirement ranges.
///
/// This dialog searches the item database, so it reaches everything loaded and can answer "which
/// vault is it in" or "which of my characters has one", reporting results in the results window
/// with their location.
///
/// The view chrome is here too — collapse/expand all, the per-category "visible elements" cap, the
/// category filter box and "reduce during selection" — as are saved queries (save / load / delete),
/// which persist in the original's own SearchQueries.json.
/// </summary>
public sealed class AdvancedSearchDialog : DialogWindow
{
	// ClientSize from the original's Designer (SearchDialogAdvanced.Designer.cs:2264).
	private const double W = 1415, H = 870;

	private readonly AdvancedSearchLogic _logic;
	private readonly TextBlock _progress;
	private readonly WinFormsComboBox _operator;

	private readonly WinFormsCheckBox _hasPrefix, _hasSuffix, _hasRelic, _hasCharm, _isSet;
	private readonly WinFormsTextBox _searchTerm, _filterCategories;
	private readonly WinFormsCheckBox _reduceDuringSelection;
	private readonly NumericBox _maxPerCategory;
	private readonly List<CategoryBlock> _blocks = new();
	private readonly SearchQueryStore _queries;
	private WinFormsComboBox _queryCombo;
	private StackPanel _navStrip;

	/// <summary>One category on screen, kept so it can be filtered, capped and collapsed.</summary>
	private sealed record CategoryBlock(
		AdvancedSearchLogic.FilterCategory Category,
		StackPanel Root,
		TextBlock Header,
		StackPanel Rows,
		List<(AdvancedSearchLogic.FilterValue Value, CheckBox Box)> Items)
	{
		public bool Collapsed { get; set; }
	}
	private readonly NumericBox _minLevel, _maxLevel, _minStr, _maxStr, _minDex, _maxDex, _minInt, _maxInt;

	/// <summary>The results, or null when the dialog was cancelled.</summary>
	public IReadOnlyList<SearchResult> Results { get; private set; }

	private AdvancedSearchDialog(AdvancedSearchLogic logic, SearchQueryStore queries)
		: base(TQRes.SearchDialogCaption, W, H)
	{
		_logic = logic;
		_queries = queries;

		// ---- Search term + Reset (the original's top row): text and facets narrow together ----
		double x = 16, y = 34;
		Label("Search:", x, y);
		_searchTerm = new WinFormsTextBox
		{
			Width = 420, Height = 24, FontSize = 14,
			FontFamily = UiAssets.AlbertusMTLight,
			VerticalContentAlignment = VerticalAlignment.Center,
		};
		Canvas.SetLeft(_searchTerm, x + 70); Canvas.SetTop(_searchTerm, y - 3);
		Body.Children.Add(_searchTerm);
		// Debounced, as the original debounces this box through its own TypeAssistant.
		var termAssist = new TypeAssistant(400);
		_searchTerm.TextChanged += (_, _) => termAssist.TextChanged();
		termAssist.Idled += (_, _) => UpdateProgress();

		var reset = SkinBtn("Reset", 100);
		reset.Click += (_, _) =>
		{
			_searchTerm.Text = string.Empty;
			foreach (var b in _blocks) foreach (var (_, box) in b.Items) box.IsChecked = false;
			UpdateProgress();
		};
		Canvas.SetLeft(reset, x + 500); Canvas.SetTop(reset, y - 6);
		Body.Children.Add(reset);

		// "Filter categories": narrows WHICH rows are listed. With 700+ attribute values in one
		// category the list is unusable without it, which is why the original has it.
		Label("Filter categories:", x + 600, y);
		_filterCategories = new WinFormsTextBox
		{
			Width = 150, Height = 24, FontSize = 14,
			FontFamily = UiAssets.AlbertusMTLight,
			VerticalContentAlignment = VerticalAlignment.Center,
		};
		Canvas.SetLeft(_filterCategories, x + 720); Canvas.SetTop(_filterCategories, y - 3);
		Body.Children.Add(_filterCategories);
		var catAssist = new TypeAssistant(300);
		_filterCategories.TextChanged += (_, _) => catAssist.TextChanged();
		catAssist.Idled += (_, _) => ApplyCategoryView();

		// ---- Saved queries (the original's Queries + Save + Delete) ----
		Label("Queries:", x + 900, 34);
		_queryCombo = new WinFormsComboBox { Width = 200, Height = 24, FontSize = 14 };
		Canvas.SetLeft(_queryCombo, x + 970); Canvas.SetTop(_queryCombo, 31);
		Body.Children.Add(_queryCombo);
		_queryCombo.SelectionChanged += (_, _) => LoadQuery(_queryCombo.SelectedItem as SearchQueryStore.SavedQuery);

		var saveQuery = SkinBtn(TQRes.GlobalSave, 80);
		saveQuery.Click += (_, _) => _ = SaveCurrentQuery();
		Canvas.SetLeft(saveQuery, x + 1180); Canvas.SetTop(saveQuery, 28);
		Body.Children.Add(saveQuery);

		var deleteQuery = SkinBtn("Delete", 80);
		deleteQuery.Click += (_, _) =>
		{
			if (_queryCombo.SelectedItem is not SearchQueryStore.SavedQuery q) return;
			if (_queries.Delete(q.Name)) RefreshQueryList();
		};
		Canvas.SetLeft(deleteQuery, x + 1270); Canvas.SetTop(deleteQuery, 28);
		Body.Children.Add(deleteQuery);

		// ---- Quick filters (the original's five checkboxes) ----
		y = 66;
		_hasPrefix = Check(TQRes.SearchHavingPrefix, x, y);
		_hasSuffix = Check(TQRes.SearchHavingSuffix, x + 200, y);
		_hasRelic = Check(TQRes.SearchHavingRelic, x + 400, y);
		_hasCharm = Check(TQRes.SearchHavingCharm, x + 600, y);
		_isSet = Check(TQRes.SearchSetItem, x + 800, y);
		foreach (var cb in new[] { _hasPrefix, _hasSuffix, _hasRelic, _hasCharm, _isSet })
			cb.IsCheckedChanged += (_, _) => UpdateProgress();

		// ---- Requirement ranges ----
		y = 98;
		Label(TQRes.GlobalRequirements + ":", x, y);
		(_minLevel, _maxLevel) = Range("Level", x + 120, y);
		(_minStr, _maxStr) = Range("Str", x + 360, y);
		(_minDex, _maxDex) = Range("Dex", x + 600, y);
		(_minInt, _maxInt) = Range("Int", x + 840, y);

		// ---- Operator, plus the view controls the original puts on this row ----
		y = 130;
		Label(TQRes.SearchOperator + ":", x, y);
		_operator = new WinFormsComboBox { Width = 110, Height = 24, FontSize = 14 };
		_operator.Items.Add(TQRes.SearchOperatorAnd);
		_operator.Items.Add(TQRes.SearchOperatorOr);
		// AND, which is what the original starts with: `scalingComboBoxOperator.SelectedIndex =
		// (int)SearchOperator.And` and And is the enum's first member, so index 0
		// (SearchDialogAdvanced.cs:188). With OR, ticking two facets returns the union where the
		// original returns the intersection.
		_operator.SelectedIndex = 0;
		_operator.SelectionChanged += (_, _) => UpdateProgress();
		Canvas.SetLeft(_operator, x + 120); Canvas.SetTop(_operator, y - 3);
		Body.Children.Add(_operator);

		var clear = SkinBtn("Clear filters", 137);
		clear.Click += (_, _) =>
		{
			foreach (var b in _blocks) foreach (var (_, box) in b.Items) box.IsChecked = false;
			UpdateProgress();
		};
		Canvas.SetLeft(clear, x + 260); Canvas.SetTop(clear, y - 6);
		Body.Children.Add(clear);

		// "Visible elements/category": cap the rows shown per category (0 = no cap).
		Label("Visible/category:", x + 420, y);
		_maxPerCategory = new NumericBox(0, 999) { Width = 70, Height = 22 };
		Canvas.SetLeft(_maxPerCategory, x + 560); Canvas.SetTop(_maxPerCategory, y - 2);
		Body.Children.Add(_maxPerCategory);
		_maxPerCategory.ValueChanged += (_, _) => ApplyCategoryView();

		// "Reduce categories during selection": once something is selected, list only the values
		// that still occur in the current result — the original's ReduceCheckBoxesToQueryResult.
		_reduceDuringSelection = new WinFormsCheckBox
		{
			Content = "Reduce during selection",
			Foreground = Brushes.White,
			FontSize = 14,
			FontFamily = UiAssets.AlbertusMTLight,
		};
		Canvas.SetLeft(_reduceDuringSelection, x + 650); Canvas.SetTop(_reduceDuringSelection, y);
		Body.Children.Add(_reduceDuringSelection);
		_reduceDuringSelection.IsCheckedChanged += (_, _) => ApplyCategoryView();

		var collapseAll = SkinBtn("Collapse All", 120);
		collapseAll.Click += (_, _) => SetAllCollapsed(true);
		Canvas.SetLeft(collapseAll, x + 900); Canvas.SetTop(collapseAll, y - 6);
		Body.Children.Add(collapseAll);

		var expandAll = SkinBtn("Expand All", 120);
		expandAll.Click += (_, _) => SetAllCollapsed(false);
		Canvas.SetLeft(expandAll, x + 1030); Canvas.SetTop(expandAll, y - 6);
		Body.Children.Add(expandAll);

		// ---- The categories ----
		var columns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
		var categories = _logic.BuildCategories();

		// Four columns, filled round-robin so no single column becomes enormous.
		var stacks = new[] { NewColumn(), NewColumn(), NewColumn(), NewColumn() };
		for (int i = 0; i < categories.Count; i++)
			stacks[i % stacks.Length].Children.Add(BuildCategory(categories[i]));
		foreach (var s in stacks) columns.Children.Add(s);

		// The original's left-hand strip: one button per category, jumping to it in the list.
		_navStrip = new StackPanel { Spacing = 2, Width = 118 };
		var navScroll = new ScrollViewer
		{
			Width = 124,
			Height = H - 244,
			Content = _navStrip,
			HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
			Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0A, 0x0A)),
		};
		Canvas.SetLeft(navScroll, 16); Canvas.SetTop(navScroll, 164);
		Body.Children.Add(navScroll);

		var scroll = new ScrollViewer
		{
			Width = W - 160,
			Height = H - 244,
			Content = columns,
			Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0A, 0x0A)),
			HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
		};
		Canvas.SetLeft(scroll, 146); Canvas.SetTop(scroll, 164);
		Body.Children.Add(scroll);

		BuildNavStrip();
		RefreshQueryList();

		// ---- Progress / count line, Apply, Cancel ----
		_progress = new TextBlock
		{
			Foreground = Brushes.White,
			FontSize = 14,
			FontFamily = UiAssets.AlbertusMTLight,
		};
		Canvas.SetLeft(_progress, 16); Canvas.SetTop(_progress, H - 60);
		Body.Children.Add(_progress);

		var apply = SkinBtn(TQRes.GlobalOK, 137);
		apply.Click += (_, _) => Apply();
		Canvas.SetLeft(apply, W - 320); Canvas.SetTop(apply, H - 64);
		Body.Children.Add(apply);

		var cancel = SkinBtn(TQRes.GlobalCancel, 137);
		cancel.Click += (_, _) => { Results = null; Close(); };
		Canvas.SetLeft(cancel, W - 170); Canvas.SetTop(cancel, H - 64);
		Body.Children.Add(cancel);

		UpdateProgress();
		InitialView();
	}

	private static StackPanel NewColumn() => new() { Spacing = 8, Width = 305 };

	/// <summary>
	/// One category: a clickable title that collapses it, then its values with match counts.
	/// The pieces are kept in <see cref="_blocks"/> so the category filter, the per-category cap
	/// and the reducer can act on them afterwards.
	/// </summary>
	private Control BuildCategory(AdvancedSearchLogic.FilterCategory category)
	{
		var rows = new StackPanel { Spacing = 1 };
		var items = new List<(AdvancedSearchLogic.FilterValue, CheckBox)>();

		var header = new TextBlock
		{
			Text = $"{category.Title}  ({category.Values.Count})",
			Foreground = new SolidColorBrush(Color.FromRgb(0xDF, 0xBC, 0x61)),   // TQ gold
			FontSize = 14,
			FontFamily = UiAssets.AlbertusMTLight,
			FontWeight = FontWeight.Bold,
			Margin = new global::Avalonia.Thickness(2, 6, 2, 2),
			Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
		};

		foreach (var value in category.Values)
		{
			var box = new WinFormsCheckBox
			{
				Content = value.ToString(),
				Foreground = Brushes.White,
				FontSize = 13,
				FontFamily = UiAssets.AlbertusMTLight,
				Margin = new global::Avalonia.Thickness(6, 0),
			};
			box.IsCheckedChanged += (_, _) => { UpdateProgress(); ApplyCategoryView(); };
			items.Add((value, box));
			rows.Children.Add(box);
		}

		var root = new StackPanel { Spacing = 0 };
		root.Children.Add(header);
		root.Children.Add(rows);

		var block = new CategoryBlock(category, root, header, rows, items);
		header.PointerPressed += (_, _) => { block.Collapsed = !block.Collapsed; ApplyCategoryView(); };
		_blocks.Add(block);

		return root;
	}

	/// <summary>
	/// Apply the three view controls to every category: the text filter (which rows are listed),
	/// the per-category cap, and the reducer that hides values no longer present in the current
	/// result. A category with nothing left to show hides entirely rather than leaving a bare title.
	/// </summary>
	private void ApplyCategoryView()
	{
		var needle = _filterCategories?.Text?.Trim();
		bool filtering = !string.IsNullOrWhiteSpace(needle);
		int cap = _maxPerCategory?.Value ?? 0;

		// The reducer needs the current result set to know what is still reachable.
		HashSet<SearchResult> reachable = null;
		if (_reduceDuringSelection?.IsChecked == true && _preview.Count > 0)
			reachable = new HashSet<SearchResult>(_preview);

		foreach (var block in _blocks)
		{
			bool titleMatches = filtering
				&& block.Category.Title.Contains(needle, StringComparison.CurrentCultureIgnoreCase);

			int shown = 0;
			foreach (var (value, box) in block.Items)
			{
				bool visible = true;

				// A ticked box always stays visible — hiding a filter that is in force would make
				// the result inexplicable.
				bool ticked = box.IsChecked == true;

				if (!ticked && filtering && !titleMatches)
					visible = value.Display.Contains(needle, StringComparison.CurrentCultureIgnoreCase);

				if (!ticked && visible && reachable is not null)
					visible = value.Matches.Any(reachable.Contains);

				if (!ticked && visible && cap > 0 && shown >= cap)
					visible = false;

				box.IsVisible = visible && !block.Collapsed;
				if (visible) shown++;
			}

			block.Header.Text = block.Collapsed
				? $"\u25B8 {block.Category.Title}  ({shown})"
				: $"{block.Category.Title}  ({shown})";
			block.Root.IsVisible = shown > 0 || block.Collapsed;
		}
	}

	/// <summary>One button per category; clicking it scrolls that category into view.</summary>
	private void BuildNavStrip()
	{
		_navStrip.Children.Clear();
		foreach (var block in _blocks)
		{
			var b = block;
			var btn = new global::Avalonia.Controls.Button
			{
				Content = b.Category.Title,
				FontSize = 12,
				FontFamily = UiAssets.AlbertusMTLight,
				Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x2C, 0x1C)),
				Background = new SolidColorBrush(Color.FromRgb(0xDF, 0xBC, 0x61)),
				Width = 114,
				Padding = new global::Avalonia.Thickness(2),
				HorizontalContentAlignment = HorizontalAlignment.Center,
			};
			btn.Click += (_, _) => b.Root.BringIntoView();
			_navStrip.Children.Add(btn);
		}
	}

	private void RefreshQueryList()
	{
		var saved = _queries.Load().OrderBy(q => q.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
		_queryCombo.Items.Clear();
		foreach (var q in saved) _queryCombo.Items.Add(q);
	}

	/// <summary>
	/// Store the whole dialog state under a name. The original asks for the name in the combo
	/// itself; here it is a prompt, which is the same question asked somewhere clearer.
	/// </summary>
	private async System.Threading.Tasks.Task SaveCurrentQuery()
	{
		var name = await TextPromptDialog.Ask(this, TQRes.GlobalSave, "Query name:");

		// The original's three checks before it will store a query (SearchDialogAdvanced.cs:1385-1431):
		// a name, at least one filter, and — the one that matters — CONSENT before overwriting a query
		// that already carries this name. Our store overwrites by name, so without this a saved query
		// could be replaced silently.
		if (string.IsNullOrWhiteSpace(name))
		{
			await MessageDialog.ShowOk(this, TQRes.GlobalInputWarning, TQRes.SearchQueryNameMustBeSet);
			return;
		}

		bool anyFilter = _blocks.Any(b => b.Items.Any(i => i.Box.IsChecked == true))
			|| !string.IsNullOrWhiteSpace(_searchTerm.Text)
			|| _hasPrefix.IsChecked == true || _hasSuffix.IsChecked == true
			|| _hasRelic.IsChecked == true || _hasCharm.IsChecked == true || _isSet.IsChecked == true;
		if (!anyFilter)
		{
			await MessageDialog.ShowOk(this, TQRes.GlobalInputWarning, TQRes.SearchTermRequired);
			return;
		}

		if (_queries.Load().Any(q => string.Equals(q.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
			&& !await MessageDialog.ShowYesNo(this, TQRes.GlobalInputWarning, TQRes.SearchQueryNameAlreadyExist))
			return;

		var q = new SearchQueryStore.SavedQuery
		{
			Name = name.Trim(),
			SearchTerm = _searchTerm.Text,
			CategoryFilter = _filterCategories.Text,
			MaxPerCategory = _maxPerCategory.Value,
			ReduceDuringSelection = _reduceDuringSelection.IsChecked == true,
			Operator = _operator.SelectedIndex,
			HasPrefix = _hasPrefix.IsChecked == true,
			HasSuffix = _hasSuffix.IsChecked == true,
			HasRelic = _hasRelic.IsChecked == true,
			HasCharm = _hasCharm.IsChecked == true,
			IsSetItem = _isSet.IsChecked == true,
			MinLevel = _minLevel.Value, MaxLevel = _maxLevel.Value,
			MinStrength = _minStr.Value, MaxStrength = _maxStr.Value,
			MinDexterity = _minDex.Value, MaxDexterity = _maxDex.Value,
			MinIntelligence = _minInt.Value, MaxIntelligence = _maxInt.Value,
			Filters = _blocks.SelectMany(b => b.Items
					.Where(i => i.Box.IsChecked == true)
					.Select(i => new SearchQueryStore.SavedFilter
					{
						Category = b.Category.Title,
						Value = i.Value.Display,
					}))
				.ToList(),
		};

		if (_queries.Save(q)) RefreshQueryList();
	}

	/// <summary>
	/// Restore a saved query. Filters are re-matched by category title and value text against the
	/// categories built this run, so one whose value has since disappeared is skipped rather than
	/// resurrected as something else.
	/// </summary>
	private void LoadQuery(SearchQueryStore.SavedQuery q)
	{
		if (q is null) return;

		foreach (var b in _blocks) foreach (var (_, box) in b.Items) box.IsChecked = false;

		foreach (var f in q.Filters ?? new List<SearchQueryStore.SavedFilter>())
		{
			var block = _blocks.FirstOrDefault(b =>
				string.Equals(b.Category.Title, f.Category, StringComparison.CurrentCultureIgnoreCase));
			var hit = block?.Items.FirstOrDefault(i =>
				string.Equals(i.Value.Display, f.Value, StringComparison.CurrentCultureIgnoreCase));
			if (hit?.Box is not null) hit.Value.Box.IsChecked = true;
		}

		_searchTerm.Text = q.SearchTerm ?? string.Empty;
		_filterCategories.Text = q.CategoryFilter ?? string.Empty;
		_maxPerCategory.TrySetValue(q.MaxPerCategory);
		_reduceDuringSelection.IsChecked = q.ReduceDuringSelection;
		_operator.SelectedIndex = q.Operator;
		_hasPrefix.IsChecked = q.HasPrefix;
		_hasSuffix.IsChecked = q.HasSuffix;
		_hasRelic.IsChecked = q.HasRelic;
		_hasCharm.IsChecked = q.HasCharm;
		_isSet.IsChecked = q.IsSetItem;
		_minLevel.TrySetValue(q.MinLevel); _maxLevel.TrySetValue(q.MaxLevel);
		_minStr.TrySetValue(q.MinStrength); _maxStr.TrySetValue(q.MaxStrength);
		_minDex.TrySetValue(q.MinDexterity); _maxDex.TrySetValue(q.MaxDexterity);
		_minInt.TrySetValue(q.MinIntelligence); _maxInt.TrySetValue(q.MaxIntelligence);

		UpdateProgress();
		ApplyCategoryView();
	}

	private void SetAllCollapsed(bool collapsed)
	{
		foreach (var b in _blocks) b.Collapsed = collapsed;
		ApplyCategoryView();
	}

	/// <summary>Ticked facets plus the typed text, which counts as one more filter.</summary>
	private List<AdvancedSearchLogic.FilterValue> SelectedFilters()
	{
		var selected = _blocks
			.SelectMany(b => b.Items)
			.Where(i => i.Box.IsChecked == true)
			.Select(i => i.Value)
			.ToList();

		var text = _logic.TextFilter(_searchTerm?.Text);
		if (text is not null) selected.Insert(0, text);
		return selected;
	}

	private void UpdateProgress()
	{
		var selected = SelectedFilters();
		if (selected.Count == 0)
		{
			_preview = Array.Empty<SearchResult>();
			_progress.Text = string.Format(TQRes.SearchItemCountIs, _logic.ItemCount);
			ToolTip.SetTip(_progress, null);
			return;
		}

		var op = _operator.SelectedIndex == 0
			? AdvancedSearchLogic.Combine.And
			: AdvancedSearchLogic.Combine.Or;

		_preview = _logic.Run(selected, op, CurrentQuickFilters());
		_progress.Text = $"{string.Format(TQRes.SearchFiltersSelected, selected.Count)} — "
			+ string.Format(TQRes.SearchItemCountIs, _preview.Count);

		ToolTip.SetTip(_progress, ItemTooltipBuilder.BuildResultsSummary(
			_preview.Select(r => r.FriendlyNames).Where(f => f is not null).ToList()));
	}

	/// <summary>Apply the initial view once everything is built.</summary>
	private void InitialView() => ApplyCategoryView();

	private IReadOnlyList<SearchResult> _preview = Array.Empty<SearchResult>();

	private AdvancedSearchRequest CurrentQuickFilters() => new()
	{
		InitialResults = Array.Empty<SearchResult>(),
		HasPrefix = _hasPrefix.IsChecked == true,
		HasSuffix = _hasSuffix.IsChecked == true,
		HasRelic = _hasRelic.IsChecked == true,
		HasCharm = _hasCharm.IsChecked == true,
		IsSetItem = _isSet.IsChecked == true,
		MinLevel = _minLevel.Value, MaxLevel = _maxLevel.Value,
		MinStrength = _minStr.Value, MaxStrength = _maxStr.Value,
		MinDexterity = _minDex.Value, MaxDexterity = _maxDex.Value,
		MinIntelligence = _minInt.Value, MaxIntelligence = _maxInt.Value,
	};

	/// <summary>
	/// Apply — the original refuses with SearchTermRequired when nothing is ticked rather than
	/// returning the entire database.
	/// </summary>
	private void Apply()
	{
		var selected = SelectedFilters();
		if (selected.Count == 0)
		{
			_progress.Text = $"{TQRes.SearchTermRequired} - {string.Format(TQRes.SearchItemCountIs, _logic.ItemCount)}";
			return;
		}

		var op = _operator.SelectedIndex == 0
			? AdvancedSearchLogic.Combine.And
			: AdvancedSearchLogic.Combine.Or;

		Results = _logic.Run(selected, op, CurrentQuickFilters());

		Close();
	}

	private WinFormsCheckBox Check(string text, double x, double y)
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

	private void Label(string text, double x, double y)
	{
		var tb = new TextBlock
		{
			Text = text,
			Foreground = Brushes.White,
			FontSize = 14,
			FontFamily = UiAssets.AlbertusMTLight,
		};
		Canvas.SetLeft(tb, x); Canvas.SetTop(tb, y);
		Body.Children.Add(tb);
	}

	/// <summary>A Min/Max pair; 0 means "not constrained", which is how the request treats it.</summary>
	private (NumericBox Min, NumericBox Max) Range(string caption, double x, double y)
	{
		Label(caption, x, y);
		var min = new NumericBox(0, 9999) { Width = 60, Height = 22 };
		Canvas.SetLeft(min, x + 46); Canvas.SetTop(min, y - 2);
		Body.Children.Add(min);

		var max = new NumericBox(0, 9999) { Width = 60, Height = 22 };
		Canvas.SetLeft(max, x + 112); Canvas.SetTop(max, y - 2);
		Body.Children.Add(max);
		return (min, max);
	}

	private static SkinButton SkinBtn(string caption, double width)
		=> new(UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
			caption, fontSize: 16, font: UiAssets.AlbertusMTLight)
		{ Width = width, Height = 30 };

	/// <summary>
	/// Show the dialog and return the results, or null on cancel. Driven from Closed rather than by
	/// awaiting ShowDialog — that continuation does not resume in this app.
	/// </summary>
	public static Task<IReadOnlyList<SearchResult>> Search(Window owner, AdvancedSearchLogic logic,
		SearchQueryStore queries)
	{
		var tcs = new TaskCompletionSource<IReadOnlyList<SearchResult>>();
		var dialog = new AdvancedSearchDialog(logic, queries);
		dialog.Closed += (_, _) => tcs.TrySetResult(dialog.Results);
		dialog.Show(owner);
		return tcs.Task;
	}
}
