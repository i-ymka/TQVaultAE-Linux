using TQVaultAE.Domain.Entities;

namespace TQVaultAE.Avalonia.SaveGame;

/// <summary>What kind of storage a <see cref="Container"/> represents (drives grid size + label).</summary>
public enum ContainerKind
{
	VaultBag,
	PlayerMain,
	PlayerBag,
	Stash,
	TransferStash,
	RelicVault,
}

/// <summary>
/// A single grid of items to show as one tab: the underlying <see cref="SackCollection"/> plus its
/// grid dimensions (cols x rows). Dimensions are fixed per kind (vault 18x20, player main 12x5,
/// player bag 8x5) or read from the file (stash).
/// </summary>
public sealed class Container
{
	public required string Title { get; init; }
	public required ContainerKind Kind { get; init; }
	public required SackCollection Sack { get; init; }
	public required int Columns { get; init; }
	public required int Rows { get; init; }
}
