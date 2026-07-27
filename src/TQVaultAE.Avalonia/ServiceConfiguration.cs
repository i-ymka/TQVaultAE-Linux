using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Net.Http;
using System.Text.Json;
using TQVaultAE.Application;
using TQVaultAE.Application.Contracts.Providers;
using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Config;
using TQVaultAE.Data;
using TQVaultAE.Logs;
using TQVaultAE.Presentation;
using TQVaultAE.Services;
using TQVaultAE.Services.Linux;

namespace TQVaultAE.Avalonia;

/// <summary>
/// Builds the TQVaultAE service container for the Linux/Avalonia app.
/// Mirrors the registration in the original WinForms Program.cs, but:
///   - Win32 services are swapped for their Linux implementations
///     (GamePathServiceLinux, SoundServiceLinux, AddFontToOSLinux),
///   - Windows-only bits are dropped (WinForms Forms, IGameFileService git-backup),
///   - rendering (fonts/icons) is handled by the Avalonia layer, not System.Drawing.
/// </summary>
public static class ServiceConfiguration
{
	public static IServiceProvider BuildContainer()
	{
		// No providers for v1 (silent). File logging (log4net) can be wired later.
		var loggerFactory = new LoggerFactory();

		var scol = new ServiceCollection()
			// Logs
			.AddSingleton<ILoggerFactory>(loggerFactory)
			.AddSingleton(typeof(ILogger<>), typeof(Logger<>))
			// Config
			.AddSingleton<UserSettings>(sp => UserSettings.Read())
			.AddSingleton(new JsonSerializerOptions { IncludeFields = true, PropertyNameCaseInsensitive = true, WriteIndented = true })
			// States
			.AddSingleton<SessionContext>()
			// Abstractions
			.AddTransient<IFileIO, FileIO>()
			.AddTransient<IPathIO, PathIO>()
			.AddTransient<IDirectoryIO, DirectoryIO>()
			// Providers
			.AddTransient<IRecordInfoProvider, RecordInfoProvider>()
			.AddTransient<IArcFileProvider, ArcFileProvider>()
			.AddTransient<IArzFileProvider, ArzFileProvider>()
			.AddSingleton<IDatabase, Database>()
			.AddSingleton<IItemProvider, ItemProvider>()
			.AddSingleton<ILootTableCollectionProvider, LootTableCollectionProvider>()
			.AddTransient<IStashProvider, StashProvider>()
			.AddTransient<IPlayerCollectionProvider, PlayerCollectionProvider>()
			.AddTransient<ISackCollectionProvider, SackCollectionProvider>()
			.AddSingleton<IItemAttributeProvider, ItemAttributeProvider>()
			.AddTransient<IDBRecordCollectionProvider, DBRecordCollectionProvider>()
			// Services (Linux swaps in place of Win32)
			.AddTransient<IAddFontToOS, AddFontToOSLinux>()
			.AddSingleton<IGamePathService, GamePathServiceLinux>()
			.AddTransient<IPlayerService, PlayerService>()
			.AddTransient<IStashService, StashService>()
			.AddTransient<IVaultService, VaultService>()
			.AddTransient<IFontService, FontService>()
			.AddTransient<ITranslationService, TranslationService>()
			.AddSingleton<IUIService, UIServiceLinux>()   // ours: the WinForms one throws on Linux the moment it is built
			// Linux replacement: the Windows IconService validates every entry by decoding a
			// System.Drawing.Bitmap, which cannot work here, so its catalogue would come back empty.
			.AddSingleton<IIconService, TQVaultAE.Services.Linux.IconServiceLinux>()
			.AddSingleton<ITQDataService, TQDataService>()
			.AddTransient<IBitmapService, BitmapService>()
			.AddSingleton<ISoundService, SoundServiceLinux>()
			.AddTransient<IGameFileService, GameFileServiceLinux>()
			.AddSingleton<ITagService, TagService>()
			.AddTransient<IDecompressionService, DeflateDecompressionService>()
			// Application Layer - Core Services
			.AddSingleton<IItemMovementService, ItemMovementService>()
			.AddSingleton<IHighlightService, HighlightService>()
			.AddSingleton<IItemDatabaseService, ItemDatabaseService>()
			.AddSingleton<IItemExchangeService, ItemExchangeService>()
			.AddSingleton<IPasteBinService, PasteBinService>()
			.AddSingleton<HttpClient>()
			// Performance: Memory-Mapped File Services
			.AddSingleton<IFileDataService, MemoryMappedFileService>();

		return scol.BuildServiceProvider();
	}
}
