using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using TQVaultAE.Application.Contracts.Services;

namespace TQVaultAE.Avalonia.SaveGame;

/// <summary>
/// Saved searches — port of the original's SearchQueries: a named set of filters kept in
/// <c>SearchQueries.json</c> in the vault config folder, the same file and the same place, so the
/// two tools read each other's saved searches.
///
/// What a query stores differs in ONE way, deliberately. The original serialises its BoxItem
/// objects, which carry live result lists; those are meaningless across runs, since the items they
/// point at are re-read every launch. Here a query stores the CHOICE — category title plus the
/// value's display text — and is re-matched against the freshly built categories on load. A value
/// that no longer exists (a vault deleted, a DLC gone) is simply not re-ticked instead of throwing.
/// </summary>
public sealed class SearchQueryStore
{
	private readonly string _path;
	private readonly JsonSerializerOptions _json;

	public SearchQueryStore(IGamePathService paths, JsonSerializerOptions json)
	{
		_json = json;
		string folder;
		try { folder = paths.TQVaultConfigFolder; }
		catch { folder = AppContext.BaseDirectory; }
		_path = Path.Combine(folder ?? AppContext.BaseDirectory, "SearchQueries.json");
	}

	/// <summary>One ticked filter: which category it came from and which value.</summary>
	public sealed class SavedFilter
	{
		public string Category { get; set; }
		public string Value { get; set; }
	}

	/// <summary>A named search, holding everything the dialog needs to restore itself.</summary>
	public sealed class SavedQuery
	{
		public string Name { get; set; } = string.Empty;
		public string SearchTerm { get; set; }
		public string CategoryFilter { get; set; }
		public int MaxPerCategory { get; set; }
		public bool ReduceDuringSelection { get; set; }
		public int Operator { get; set; }          // 0 = And, 1 = Or
		public List<SavedFilter> Filters { get; set; } = new();

		public bool HasPrefix { get; set; }
		public bool HasSuffix { get; set; }
		public bool HasRelic { get; set; }
		public bool HasCharm { get; set; }
		public bool IsSetItem { get; set; }

		public int MinLevel { get; set; }
		public int MaxLevel { get; set; }
		public int MinStrength { get; set; }
		public int MaxStrength { get; set; }
		public int MinDexterity { get; set; }
		public int MaxDexterity { get; set; }
		public int MinIntelligence { get; set; }
		public int MaxIntelligence { get; set; }

		public override string ToString() => Name;
	}

	public List<SavedQuery> Load()
	{
		try
		{
			if (!File.Exists(_path)) return new List<SavedQuery>();
			var content = File.ReadAllText(_path);
			return JsonSerializer.Deserialize<List<SavedQuery>>(content, _json) ?? new List<SavedQuery>();
		}
		catch { return new List<SavedQuery>(); }
	}

	/// <summary>Store a query under its name, replacing one of the same name — as Save does there.</summary>
	public bool Save(SavedQuery query)
	{
		if (query is null || string.IsNullOrWhiteSpace(query.Name)) return false;
		try
		{
			var all = Load();
			all.RemoveAll(q => string.Equals(q.Name, query.Name, StringComparison.OrdinalIgnoreCase));
			all.Add(query);
			Write(all);
			return true;
		}
		catch { return false; }
	}

	public bool Delete(string name)
	{
		if (string.IsNullOrWhiteSpace(name)) return false;
		try
		{
			var all = Load();
			int removed = all.RemoveAll(q => string.Equals(q.Name, name, StringComparison.CurrentCultureIgnoreCase));
			if (removed == 0) return false;
			Write(all);
			return true;
		}
		catch { return false; }
	}

	private void Write(List<SavedQuery> all)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
		File.WriteAllText(_path, JsonSerializer.Serialize(all, _json));
	}
}
