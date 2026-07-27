using System.Collections.Generic;
using AvColor = Avalonia.Media.Color;
using SysColor = System.Drawing.Color;
using TQVaultAE.Domain.Entities;

namespace TQVaultAE.Avalonia.Rendering;

/// <summary>
/// Bridges the game's color model (TQ color tags + <see cref="System.Drawing.Color"/>, which are
/// cross-platform primitive structs) to Avalonia's <see cref="AvColor"/>. Also parses a single
/// stat line into colored runs, mirroring the original WinForms tooltip (BaseTooltip.MakeRow).
/// </summary>
public static class TQColorConverter
{
	/// <summary>A colored text run inside one tooltip line.</summary>
	public readonly record struct ColoredRun(string Text, AvColor Color);

	public static AvColor ToAvalonia(this SysColor c) => AvColor.FromArgb(c.A, c.R, c.G, c.B);

	/// <summary>
	/// Split a TQ-tagged line into colored runs. A line may contain several <c>{^X}</c> tags mid
	/// string; each switches the color for the text that follows. Text before any tag uses
	/// <paramref name="defaultColor"/>.
	/// </summary>
	public static IReadOnlyList<ColoredRun> ParseLine(string line, AvColor defaultColor)
	{
		var runs = new List<ColoredRun>();
		if (string.IsNullOrEmpty(line))
			return runs;

		var matches = TQColorHelper.RegExTQTagInstance().Matches(line);
		if (matches.Count == 0)
		{
			runs.Add(new ColoredRun(line, defaultColor));
			return runs;
		}

		var current = defaultColor;
		int cursor = 0;
		foreach (System.Text.RegularExpressions.Match m in matches)
		{
			if (m.Index > cursor)
			{
				var text = line.Substring(cursor, m.Index - cursor);
				if (text.Length > 0)
					runs.Add(new ColoredRun(text, current));
			}

			var id = m.Groups["ColorId"].Value;
			if (id.Length > 0)
				current = TQColorHelper.GetColorFromTagIdentifier(char.ToUpperInvariant(id[0])).Color().ToAvalonia();

			cursor = m.Index + m.Length;
		}

		if (cursor < line.Length)
		{
			var tail = line.Substring(cursor);
			if (tail.Length > 0)
				runs.Add(new ColoredRun(tail, current));
		}

		return runs;
	}
}
