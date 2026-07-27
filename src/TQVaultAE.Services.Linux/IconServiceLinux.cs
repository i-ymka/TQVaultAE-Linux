using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using TQVaultAE.Application.Contracts.Providers;
using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Domain.Entities;
using TQVaultAE.Domain.Helpers;
using TQVaultAE.Presentation;
using TQVaultAE.Presentation.Models;

namespace TQVaultAE.Services.Linux;

/// <summary>
/// The game's icon catalogue, for the bag-tab icon picker.
///
/// This mirrors <see cref="IconService"/> rather than reusing it, and only because of one line:
/// that one calls <c>IUIService.LoadBitmap</c>, which hands back a <c>System.Drawing.Bitmap</c>.
/// System.Drawing has no Linux implementation, so <c>UIServiceLinux</c> returns null there — and
/// the original then discards every entry as empty, leaving an empty catalogue.
///
/// Everything that decides WHICH icons exist is kept identical, because that is the actual
/// knowledge: the same <c>Resources.IconServiceList</c> configuration, the same regex and literal
/// matching over the ARC directory entries, the same On/Off/Over derivation and the same
/// de-duplication by that triple. Only the "is this entry usable" test differs — here it asks the
/// database whether the resource exists, instead of asking whether a Windows bitmap decoded.
///
/// Bitmaps are left null on purpose: the Avalonia UI decodes icons itself through
/// AvaloniaImageConverter, and a null here is a visible absence rather than a wrong picture.
/// </summary>
public class IconServiceLinux : IIconService
{
	private readonly ILogger Log;
	private readonly IDatabase Database;
	private readonly IGamePathService GamePathService;
	private readonly JsonSerializerOptions JsonOptions;
	private ReadOnlyCollection<IconInfo> _pictures;

	public IconServiceLinux(ILogger<IconServiceLinux> log, IDatabase database,
		IGamePathService gamePathService, JsonSerializerOptions jsonOptions)
	{
		this.Log = log;
		this.Database = database;
		this.GamePathService = gamePathService;
		this.JsonOptions = jsonOptions;
	}

	public ReadOnlyCollection<IconInfo> GetIconDatabase()
	{
		if (_pictures is not null) return _pictures;

		try
		{
			var config = JsonSerializer.Deserialize<ConfRoot>(Resources.IconServiceList, JsonOptions);

			// Every resource key inside each configured ARC file, as "<file>\<key>".
			var keys =
				(from file in config.list
				 let filenameId = file.fileName.ToRecordId()
				 let arcpath = GamePathService.ResolveArcFileName(filenameId)
				 let arcfile = Database.ReadARCFile(arcpath.ArcFileName)
				 where arcfile is not null && arcfile.DirectoryEntries.Any()
				 from key in arcfile.DirectoryEntries.Keys.Cast<RecordId>()
				 let normalized = key.Normalized
				 where normalized is not null
				 select file.fileName + '\\' + normalized)
				.ToList();

			var regexMatch =
				from file in config.list
				from img in file.imgMatch
				where img.IsRegex
				from key in keys
				let pattern = file.fileName.Replace(@"\", @"\\") + @"\\" + img.Pattern
				let match = Regex.Match(key, pattern)
				where match.Success
				let onID = string.IsNullOrEmpty(img.On) ? null : Replace(key, img.On.Split('|'))
				let offID = string.IsNullOrEmpty(img.Off) ? null : Replace(key, img.Off.Split('|'))
				let ovID = string.IsNullOrEmpty(img.Over) ? null : Replace(key, img.Over.Split('|'))
				// Exists-in-database stands in for "the bitmap decoded".
				where Exists(onID) || Exists(offID) || Exists(ovID)
				select new IconInfo(img.Category, onID, null, offID, null, ovID, null);

			var literalMatch =
				from file in config.list
				from img in file.imgMatch
				where img.Literal?.Any() ?? false
				from lit in img.Literal
				let resID = (file.fileName + '\\' + lit).ToRecordId()
				where Exists(resID)
				select new IconInfo(img.Category, resID, null, resID, null, resID, null);

			_pictures =
				(from ii in regexMatch.Concat(literalMatch)
				 group ii by new { ii.Off, ii.On, ii.Over } into grp
				 select grp.First())
				.ToList().AsReadOnly();

			Log.LogInformation("{IconInfoCount} IconInfo extracted (Linux)", _pictures.Count);
		}
		catch (Exception ex)
		{
			Log.LogError(ex, "Failed to build the icon database");
			_pictures = new List<IconInfo>().AsReadOnly();
		}

		return _pictures;
	}

	private bool Exists(RecordId id)
	{
		if (RecordId.IsNullOrEmpty(id)) return false;
		try { return Database.LoadResource(id) is { Length: > 0 }; }
		catch { return false; }
	}

	/// <summary>IconService.replace, unchanged: an "old|new" pair rewrites part of the key.</summary>
	private static string Replace(string input, string[] rep)
	{
		var oldval = rep.First();
		var newval = rep.Last();
		if (oldval == newval || oldval == string.Empty) return input;
		return input.Replace(oldval, newval);
	}
}
