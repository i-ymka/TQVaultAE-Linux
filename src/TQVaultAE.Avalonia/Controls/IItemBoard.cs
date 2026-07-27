using System.Collections.Generic;

namespace TQVaultAE.Avalonia.Controls;

/// <summary>
/// A board that contains one or more item grids (a vault's single sack, or the character's main +
/// bag sacks). Lets MainWindow drive drag &amp; drop / tooltips / highlight uniformly across panel
/// types by enumerating the grids they own.
/// </summary>
public interface IItemBoard
{
	IReadOnlyList<SackPanelControl> Sacks { get; }
	void RefreshCounts();
}
