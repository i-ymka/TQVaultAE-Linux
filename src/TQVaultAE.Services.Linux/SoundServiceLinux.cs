using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Domain.Entities;

namespace TQVaultAE.Services.Linux;

/// <summary>
/// Linux no-op implementation of <see cref="ISoundService"/>.
/// Sound effects are a QoL feature; the Windows build plays them via NAudio/WinMM.
/// For the initial Linux release these are silent no-ops (a real Linux audio
/// backend can be plugged in later without touching callers).
/// </summary>
public class SoundServiceLinux : ISoundService
{
	public bool SetSoundResource(RecordId resourceId, byte[] resourceData) => false;

	public void InitAllPlayers() { }

	public void PlaySound(RecordId resourceId) { }

	public byte[] GetSoundResource(RecordId resourceId) => null;

	public void PlayRandomItemDrop() { }

	public void PlayRandomRelicDrop() { }

	public void PlayRandomVoice() { }

	public void PlayRandomCancel() { }

	public void PlayRandomMetalHit() { }

	public void PlayLevelUp() { }

	public void ConvertMp3ToWav(Stream inMp3, Stream outWav) { }
}
