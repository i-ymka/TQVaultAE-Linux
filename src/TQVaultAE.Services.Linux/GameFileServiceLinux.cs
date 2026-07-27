using Microsoft.Extensions.Logging;
using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Config;
using TQVaultAE.Services;

namespace TQVaultAE.Services.Linux;

/// <summary>
/// Linux implementation of <see cref="GameFileService"/>.
/// All the cross-platform file operations (BackupFile, DuplicateCharacterFiles,
/// Archive/Unarchive, …) are inherited from the base class unchanged. Only the
/// Windows-only junction operations behind the "Git Backup / cloud saving" feature
/// are stubbed out — that feature is off in the initial Linux release. On Linux the
/// equivalent would be symlinks (Directory.CreateSymbolicLink); wire that in if/when
/// the cloud-saving feature is requested.
/// </summary>
public class GameFileServiceLinux : GameFileService
{
	public GameFileServiceLinux(
		ILogger<GameFileServiceLinux> log
		, IGamePathService iGamePathService
		, IUIService iUIService
		, IFileIO fileIO
		, IPathIO pathIO
		, IDirectoryIO directoryIO
		, UserSettings userSettings
	) : base(log, iGamePathService, iUIService, fileIO, pathIO, directoryIO, userSettings)
	{
	}

	protected override void CopyVaultFilesFromRepoToVaultData(bool overrideFiles) { }

	protected override void CopySaveDataFromRepoToMyGames(string repoTQPath, string tQPathSaveData, bool overrideFiles) { }

	protected override bool RemoveRepoSaveData(bool repoTQPathExists, bool repoTQITPathExists) => false;

	protected override bool LinkRepoSaveData(string tQPathSaveData, bool tQPathSaveDataExists, string repoTQPath, string tQITPathSaveData, bool tQITPathSaveDataExists, string repoTQITPath) => false;

	protected override bool LinkRepoTQVaultData() => false;

	protected override bool RemoveRepoTQVaultData() => false;
}
