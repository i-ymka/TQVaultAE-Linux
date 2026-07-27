using System.Collections.Concurrent;

namespace TQVaultAE.Data;

/// <summary>
/// Resolves a path to the casing it actually has on disk, for case-sensitive filesystems.
///
/// Why this is needed at all: record ids are normalised to UPPERCASE
/// (<c>StringHelper.NormalizeRecordPath</c>), and the archive to open is derived from the first
/// segment of that id — so "Items\Relic\ItemRelicOverlay.tex" asks for
/// <c>&lt;game&gt;/Resources/ITEMS.arc</c> while the game ships <c>Items.arc</c>. On Windows (and on
/// a Windows drive mounted under Linux) the filesystem is case-insensitive and the open succeeds,
/// which is why the original never had to care. On a real Linux filesystem it fails, and every item
/// icon silently disappears: the shading under an item is still drawn, but its bitmap is never found.
///
/// The same applies to the expansion folders: the fallbacks look for "XPack" while an install may
/// well have "xpack" on disk (ours does).
///
/// No-op on Windows and whenever the path already exists, so nothing changes there.
/// </summary>
public static class CaseInsensitivePath
{
	private static readonly ConcurrentDictionary<string, string> Cache = new();

	/// <summary>The real on-disk path, or <paramref name="path"/> unchanged if nothing matches.</summary>
	public static string Resolve(string path)
	{
		if (string.IsNullOrEmpty(path) || OperatingSystem.IsWindows())
			return path;

		if (File.Exists(path) || Directory.Exists(path))
			return path;

		return Cache.GetOrAdd(path, ResolveUncached);
	}

	private static string ResolveUncached(string path)
	{
		var segments = path.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
		if (segments.Length == 0)
			return path;

		// Absolute paths only; a relative path has no anchor to walk from.
		string current = Path.IsPathRooted(path) ? Path.DirectorySeparatorChar.ToString() : string.Empty;
		if (current.Length == 0)
			return path;

		foreach (var segment in segments)
		{
			string candidate = Path.Combine(current, segment);
			if (File.Exists(candidate) || Directory.Exists(candidate))
			{
				current = candidate;
				continue;
			}

			string match = null;
			try
			{
				foreach (var entry in Directory.EnumerateFileSystemEntries(current))
				{
					if (string.Equals(Path.GetFileName(entry), segment, StringComparison.OrdinalIgnoreCase))
					{
						match = entry;
						break;
					}
				}
			}
			catch (DirectoryNotFoundException) { return path; }
			catch (UnauthorizedAccessException) { return path; }

			if (match is null)
				return path;   // genuinely absent — let the caller report it as missing

			current = match;
		}

		return current;
	}
}
