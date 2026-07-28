using System;
using System.IO;
using Microsoft.Extensions.DependencyInjection;
using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Services.Linux;

namespace TQVaultAE.Avalonia.SaveGame;

/// <summary>
/// Headless check that the Linux save-folder resolver finds a character across the real-world
/// Steam/Proton layouts a user can have. We cannot reproduce a Steam+Proton install on the dev box
/// (testing was done with a GOG copy and an explicit saves path), so this fabricates each layout as a
/// throwaway HOME tree with a dummy Player.chr and asserts the resolver lands on it. Run:
/// <c>--verify-savepaths</c>.
/// </summary>
internal static class VerifySavePaths
{
    private const string SaveDir = "Titan Quest - Immortal Throne";
    private const string Char = "_hero";

    public static int Run()
    {
        var provider = ServiceConfiguration.BuildContainer();
        var paths = (GamePathServiceLinux)provider.GetRequiredService<IGamePathService>();
        string originalHome = Environment.GetEnvironmentVariable("HOME");

        int pass = 0, fail = 0;
        void Check(string name, bool ok, string detail)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name,-34} {detail}");
            if (ok) pass++; else fail++;
        }

        // Build the character tree under a Proton prefix rooted at <steamapps>, using "Documents" or
        // "My Documents" (both Proton variants). Returns the created "Titan Quest - Immortal Throne"
        // folder so we can assert the resolver returns it.
        string BuildProton(string steamappsRoot, string documents = "Documents")
        {
            var itFolder = Path.Combine(steamappsRoot, "compatdata", "475150", "pfx", "drive_c",
                "users", "steamuser", documents, "My Games", SaveDir);
            var charFolder = Path.Combine(itFolder, "SaveData", "Main", Char);
            Directory.CreateDirectory(charFolder);
            File.WriteAllText(Path.Combine(charFolder, "Player.chr"), "dummy");
            return itFolder;
        }

        // A case: fresh sandbox HOME, build the layout, point the resolver at it, assert it finds the char.
        void Case(string name, Func<string, GamePathServiceLinux, string> build)
        {
            var home = Path.Combine(Path.GetTempPath(), "tqv-savepaths", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(home);
            try
            {
                Environment.SetEnvironmentVariable("HOME", home);
                paths.SaveRootOverride = null;
                var expected = build(home, paths);
                var resolved = paths.SaveFolderTQIT;
                var foundChar = Directory.Exists(Path.Combine(resolved, "SaveData", "Main", Char));
                Check(name, foundChar, foundChar ? "→ char found" : $"→ resolved '{Shorten(resolved, home)}' (expected under '{Shorten(expected, home)}')");
            }
            finally
            {
                Environment.SetEnvironmentVariable("HOME", originalHome);
                try { Directory.Delete(home, true); } catch { }
            }
        }

        Console.WriteLine("=== save-path resolution across Steam/Proton layouts ===");

        Case("default ~/.local/share/Steam", (home, p) =>
            BuildProton(Path.Combine(home, ".local", "share", "Steam", "steamapps")));

        Case("~/.steam/steam", (home, p) =>
            BuildProton(Path.Combine(home, ".steam", "steam", "steamapps")));

        Case("Proton 'My Documents' variant", (home, p) =>
            BuildProton(Path.Combine(home, ".local", "share", "Steam", "steamapps"), "My Documents"));

        Case("flatpak Steam", (home, p) =>
            BuildProton(Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam", "steamapps")));

        Case("snap Steam", (home, p) =>
            BuildProton(Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam", "steamapps")));

        Case("native ~/My Games (no Steam)", (home, p) =>
        {
            var itFolder = Path.Combine(home, "My Games", SaveDir);
            Directory.CreateDirectory(Path.Combine(itFolder, "SaveData", "Main", Char));
            File.WriteAllText(Path.Combine(itFolder, "SaveData", "Main", Char, "Player.chr"), "dummy");
            return itFolder;
        });

        // Manual override: the user should be able to point at ANY level of their save folder and
        // have it work — the folder itself, its parent, its SaveData, or SaveData/Main.
        void ManualCase(string name, Func<string, string> pickLevel)
        {
            Case(name, (home, p) =>
            {
                var itFolder = Path.Combine(home, "wherever", "custom", SaveDir);
                Directory.CreateDirectory(Path.Combine(itFolder, "SaveData", "Main", Char));
                File.WriteAllText(Path.Combine(itFolder, "SaveData", "Main", Char, "Player.chr"), "dummy");
                p.SaveRootOverride = pickLevel(itFolder);
                return itFolder;
            });
        }

        ManualCase("manual: pick the parent folder", it => Path.GetDirectoryName(it));
        ManualCase("manual: pick the save folder", it => it);
        ManualCase("manual: pick SaveData", it => Path.Combine(it, "SaveData"));
        ManualCase("manual: pick SaveData/Main", it => Path.Combine(it, "SaveData", "Main"));

        // The one that mirrors the client: the game (and its Proton prefix) live on a SECOND Steam
        // library declared in libraryfolders.vdf, not under the default root.
        Case("game on a SECOND Steam library", (home, p) =>
        {
            var defaultRoot = Path.Combine(home, ".local", "share", "Steam");
            Directory.CreateDirectory(Path.Combine(defaultRoot, "steamapps"));
            var lib2 = Path.Combine(home, "games2");           // e.g. a second drive
            Directory.CreateDirectory(Path.Combine(lib2, "steamapps"));
            File.WriteAllText(Path.Combine(defaultRoot, "steamapps", "libraryfolders.vdf"),
                "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"" + lib2.Replace("\\", "/") + "\"\n\t}\n}\n");
            return BuildProton(Path.Combine(lib2, "steamapps"));
        });

        Console.WriteLine($"SAVEPATHS: {(fail == 0 ? "ALL PASS" : fail + " FAILED")} ({pass}/{pass + fail})");
        return fail == 0 ? 0 : 1;
    }

    private static string Shorten(string full, string home)
        => full is null ? "(null)" : full.Replace(home, "~");
}
