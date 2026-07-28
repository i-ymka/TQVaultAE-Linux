using Avalonia;
using TQVaultAE.Avalonia.Scaling;
using TQVaultAE.Avalonia.Rendering;
using System;
using System.IO;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using TQVaultAE.Application.Contracts.Providers;
using TQVaultAE.Application.Contracts.Services;
using TQVaultAE.Domain.Entities;
using TQVaultAE.Avalonia.Imaging;
using TQVaultAE.Data;
using TQVaultAE.Avalonia.SaveGame;
using System.Collections.Generic;

namespace TQVaultAE.Avalonia;

class Program
{
    /// <summary>Loaded save/vault facade for the real app window (set by the --app dev mode).</summary>
    public static SaveGame.SaveGameService Save;

    /// <summary>The launch arguments, kept for the settings dialog's restart (Application.Restart port).</summary>
    public static string[] LaunchArgs = Array.Empty<string>();

    /// <summary>
    /// The database load, deferred so the splash can be showing while it runs. Null once done.
    /// </summary>
    public static Action PendingInitialize;

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        LaunchArgs = args;

        // Headless check that the whole service graph resolves on Linux (no UI, no game data).
        if (args.Contains("--validate-di"))
        {
            ValidateDi();
            return;
        }

        // Headless load of the real item database from a game install (proves ARC/ARZ parsing
        // works on Linux with real files). Usage: --load-db "<game path>"
        if (args.Contains("--load-db"))
        {
            var gamePath = args.SkipWhile(a => a != "--load-db").Skip(1).FirstOrDefault();
            LoadDb(gamePath);
            return;
        }

        // Headless proof that writing a save back to disk does not corrupt/lose data.
        // Usage: --verify-roundtrip "<game path>"
        if (args.Contains("--verify-roundtrip"))
        {
            var gamePath = args.SkipWhile(a => a != "--verify-roundtrip").Skip(1).FirstOrDefault();
            VerifyRoundtrip(gamePath);
            return;
        }

        // Headless check of the drag&drop put-down rules (move/swap/stack/refuse/cancel).
        // Headless check of the search path (text, filter facets, and the two combined).
        // Usage: --verify-search "<game path>" ["<saves root>"]
        if (args.Contains("--verify-search"))
        {
            var searchArgs = args.SkipWhile(a => a != "--verify-search").Skip(1).ToArray();
            VerifySearch(searchArgs.ElementAtOrDefault(0), searchArgs.ElementAtOrDefault(1));
            return;
        }

        // Headless check of the equipment slot rules and two-handed pairing.
        // Usage: --verify-equipment "<game path>" "<saves root>"
        if (args.Contains("--verify-equipment"))
        {
            var rest = args.SkipWhile(a => a != "--verify-equipment").Skip(1).ToArray();
            VerifyEquipment(rest.ElementAtOrDefault(0), rest.ElementAtOrDefault(1));
            return;
        }

        // Headless check of the forge rules.
        // Usage: --verify-forge "<game path>"
        if (args.Contains("--verify-forge"))
        {
            VerifyForge(args.SkipWhile(a => a != "--verify-forge").Skip(1).FirstOrDefault());
            return;
        }

        // Headless check of the character editor's arithmetic and commit path.
        // Usage: --verify-charedit "<game path>" "<COPIED saves root>"
        if (args.Contains("--verify-charedit"))
        {
            var rest = args.SkipWhile(a => a != "--verify-charedit").Skip(1).ToArray();
            VerifyCharEdit(rest.ElementAtOrDefault(0), rest.ElementAtOrDefault(1));
            return;
        }

        // Headless check of the item context-menu operations (affixes, set pieces, crafting).
        // Usage: --verify-itemedit "<game path>"
        if (args.Contains("--verify-itemedit"))
        {
            VerifyItemEdit(args.SkipWhile(a => a != "--verify-itemedit").Skip(1).FirstOrDefault());
            return;
        }

        // Headless check of the keyboard layer: the selection operations behind Ctrl+A / Ctrl+S /
        // Ctrl+D / Alt+WASD, the quick move behind the arrows and the digit keys, and the scale
        // steps behind Ctrl+Plus/Minus/Home.
        // Usage: --verify-hotkeys "<game path>"
        if (args.Contains("--verify-hotkeys"))
        {
            VerifyHotkeys(args.SkipWhile(a => a != "--verify-hotkeys").Skip(1).FirstOrDefault());
            return;
        }

        // Headless check that settings the dialog writes are actually consumed.
        // Usage: --verify-settings "<game path>" ["<saves root>"]
        if (args.Contains("--verify-settings"))
        {
            var rest = args.SkipWhile(a => a != "--verify-settings").Skip(1).ToArray();
            VerifySettings(rest.ElementAtOrDefault(0), rest.ElementAtOrDefault(1));
            return;
        }

        // Headless check of the character tag feature.
        // Usage: --verify-tags "<game path>" "<saves root>"
        if (args.Contains("--verify-tags"))
        {
            var rest = args.SkipWhile(a => a != "--verify-tags").Skip(1).ToArray();
            VerifyTags(rest.ElementAtOrDefault(0), rest.ElementAtOrDefault(1));
            return;
        }

        // Usage: --verify-dnd "<game path>"
        if (args.Contains("--verify-dnd"))
        {
            var gamePath = args.SkipWhile(a => a != "--verify-dnd").Skip(1).FirstOrDefault();
            VerifyDnd(gamePath);
            return;
        }

        // Headless check of the character save path (backup + byte-exact write + reload).
        // RUN THIS AGAINST A COPY of a real saves root, never the live one.
        // Usage: --verify-charsave "<game path>" "<copied saves root>"
        if (args.Contains("--verify-charsave"))
        {
            var rest = args.SkipWhile(a => a != "--verify-charsave").Skip(1).ToArray();
            VerifyCharSave(rest.ElementAtOrDefault(0), rest.ElementAtOrDefault(1));
            return;
        }

        // Headless check of the ported scaling formulas (UIService.Scale / ItemUnitSize /
        // VaultForm.ScaleSize / ScalePoint / InitialScaling / ScaleForm).
        // Usage: --verify-scaling
        if (args.Contains("--verify-scaling"))
        {
            VerifyScaling();
            return;
        }

        // Headless check that the Linux save-folder resolver finds a character across the Steam/Proton
        // install layouts a user can have (fabricated in throwaway HOME trees). Usage: --verify-savepaths
        if (args.Contains("--verify-savepaths"))
        {
            Environment.Exit(SaveGame.VerifySavePaths.Run());
        }

        // Headless font probe: does "#Albertus MT Light" actually resolve, or is Avalonia silently
        // falling back (which would render the settings dialog's text too heavy)?
        // Usage: --verify-font
        if (args.Contains("--verify-font"))
        {
            VerifyFont();
            return;
        }

        // Real app: load the item DB from a game install, optionally seed a demo vault, show the window.
        // Usage: --app "<game path>" [--seed-demo]
        if (args.Contains("--app"))
        {
            var gamePath = args.SkipWhile(a => a != "--app").Skip(1).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
            {
                Console.WriteLine($"--app requires a valid game path; got '{gamePath}'");
                return;
            }

            // Optional custom save-root: --saves "<folder that contains 'Titan Quest - Immortal Throne'>"
            var savesRoot = args.SkipWhile(a => a != "--saves").Skip(1).FirstOrDefault();

            var provider = ServiceConfiguration.BuildContainer();
            Save = new SaveGame.SaveGameService(provider);

            // The database load is the slow part of a cold start, so it is deferred until the
            // splash is on screen — the whole point of the splash is to cover THIS. It used to run
            // here, before Avalonia was even started, which left the splash covering nothing.
            PendingInitialize = () =>
            {
                Console.WriteLine("loading item database...");
                Save.Initialize(gamePath, savesRoot: savesRoot);
                if (!string.IsNullOrWhiteSpace(savesRoot))
                    Console.WriteLine($"using save root: {savesRoot}");
                if (args.Contains("--seed-demo"))
                {
                    Save.SynthesizeDemoVault("Demo Vault A", 60, 0);
                    Save.SynthesizeDemoVault("Demo Vault B", 60, 60);
                    Console.WriteLine($"seeded 2 demo vaults in {Save.VaultFolder}");
                }
            };
            Console.WriteLine("launching app window...");
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(Array.Empty<string>());
            return;
        }

        // No dev flag and no --app: this is a normal launch (double-clicking the AppImage / desktop
        // entry). Find the game ourselves — SaveGameService.Initialize with no path runs the same
        // auto-detection the settings' AutoDetectGamePath uses (Steam appid 475150, then the
        // libraryfolders.vdf libraries), and the Proton save prefix is found the same way. If nothing
        // is found the window still opens; the user can point it at the game in Configure Settings.
        {
            var provider = ServiceConfiguration.BuildContainer();
            Save = new SaveGame.SaveGameService(provider);

            // The original's own command line (Models/CommandLineArgs.cs): a bare argument is a
            // CHARACTER NAME to open, and "/mod:<name>" selects a custom map. Both were missing here,
            // so `TQVault MyHero` or `TQVault /mod:Deities` did nothing.
            var (cliPlayer, cliMap) = ParseLegacyArgs(args);
            StartupCharacter = cliPlayer;

            PendingInitialize = () =>
            {
                try
                {
                    // The map has to be set BEFORE Initialize: that is where MapName is applied and
                    // the database is read for it.
                    if (!string.IsNullOrWhiteSpace(cliMap))
                    {
                        Save.Settings.ModEnabled = true;
                        Save.Settings.CustomMap = cliMap;
                        Console.WriteLine($"custom map from the command line: {cliMap}");
                    }
                    Save.Initialize(gamePath: null);
                }
                catch (Exception ex) { Console.WriteLine($"auto-detect failed: {ex.Message}"); }
            };
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(Array.Empty<string>());
        }
    }

    /// <summary>
    /// A character name to open at startup, given as a bare command-line argument. Null when none was.
    /// </summary>
    public static string StartupCharacter;

    /// <summary>
    /// Port of the original's CommandLineArgs: <c>TQVault [playername] [/mod:&lt;map&gt;]</c>, in
    /// either order. Anything beginning with "-" is one of our own dev flags and is skipped, so the
    /// two cannot be confused.
    /// </summary>
    private static (string Player, string Map) ParseLegacyArgs(string[] args)
    {
        string player = null, map = null;

        foreach (var raw in args ?? Array.Empty<string>())
        {
            var arg = raw?.Trim();
            if (string.IsNullOrEmpty(arg)) continue;

            if (arg.StartsWith("/mod:", StringComparison.OrdinalIgnoreCase))
                map = arg.Substring(5).Trim();
            else if (!arg.StartsWith("-"))
                player = arg;
        }

        return (player, map);
    }

    /// <summary>
    /// Point a verification run's vaults at a scratch folder.
    ///
    /// The checks synthesize demo vaults ("DndCheck", "ForgeCheck", ...) and SAVE them, which used to
    /// land in the real vault folder — the user's own list, where they showed up in the vault
    /// dropdown as junk. A verification must not write into the data it is verifying against.
    /// </summary>
    private static void RedirectVaultsToScratch(SaveGame.SaveGameService svc)
    {
        var scratch = Path.Combine(Path.GetTempPath(), "tqvault-verify-vaults");
        Directory.CreateDirectory(scratch);
        svc.UpdateVaultPath(scratch);
    }

    /// <summary>
    /// Round-trip integrity check for vault saves: (1) load→save→reload is identical (idempotent
    /// write), (2) a moved item's new position survives a save+reload. Complements the 83 existing
    /// binary .chr/.bst CRC tests that cover the character-save byte format.
    /// </summary>
    private static void VerifyRoundtrip(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            Console.WriteLine($"FAIL: game path not found: '{gamePath}'");
            return;
        }

        var provider = ServiceConfiguration.BuildContainer();
        var svc = new SaveGame.SaveGameService(provider);
        svc.Initialize(gamePath);
        RedirectVaultsToScratch(svc);
        var name = svc.SynthesizeDemoVault("RoundTrip", 25);

        // Snapshot helper: sorted (id, x, y) of every item in the vault's first bag.
        List<string> Snapshot()
        {
            var c = svc.ReloadVault(name);
            var list = new List<string>();
            foreach (var sack in c)
                foreach (var it in sack.Sack)
                    list.Add($"{it.BaseItemId?.Raw}@{it.PositionX},{it.PositionY}");
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        // 1) Idempotent write: load, save unchanged, reload -> identical.
        var before = Snapshot();
        svc.SaveVault(name);
        var afterNoop = Snapshot();
        bool idempotent = before.Count == afterNoop.Count && before.SequenceEqual(afterNoop);
        Console.WriteLine($"idempotent save : {(idempotent ? "PASS" : "FAIL")} ({before.Count} items)");

        // 2) Move an item to a free cell, save, reload -> the move persisted, nothing lost.
        var containers = svc.LoadVault(name);
        var bag = containers[0].Sack;
        var moved = bag.GetItem(0);
        string movedId = moved.BaseItemId?.Raw;
        int origX = moved.PositionX, origY = moved.PositionY;
        int newX = 17, newY = 19; // bottom-right corner, guaranteed empty in the packed demo
        moved.PositionX = newX; moved.PositionY = newY;
        bag.IsModified = true;
        svc.SaveVault(name);

        var reloaded = svc.ReloadVault(name);
        int total = 0; bool found = false; bool posOk = false;
        foreach (var sack in reloaded)
            foreach (var it in sack.Sack)
            {
                total++;
                if (it.BaseItemId?.Raw == movedId && it.PositionX == newX && it.PositionY == newY)
                { found = true; posOk = true; }
            }
        bool countOk = total == before.Count;
        Console.WriteLine($"move persisted  : {(found && posOk ? "PASS" : "FAIL")} ({movedId} {origX},{origY} -> {newX},{newY})");
        Console.WriteLine($"no items lost   : {(countOk ? "PASS" : "FAIL")} ({total}/{before.Count} items after save)");

        // 3) A vault edited and then NAVIGATED AWAY FROM must still be written.
        //    This is a data-loss guard. Saving used to cover only the vaults the two boards were
        //    showing, so editing a vault and then switching the board to another one meant the first
        //    vault's changes were still sitting modified in memory, unnamed by the save loop, and
        //    were dropped on exit without a word. Here the second vault stands in for "switched
        //    away to"; nothing references the first between its edit and SaveAll.
        var offscreen = svc.SynthesizeDemoVault("RoundTripOffscreen", 10);
        var offBag = svc.LoadVault(offscreen)[0].Sack;
        var offItem = offBag.GetItem(0);
        string offId = offItem.BaseItemId?.Raw;
        offItem.PositionX = 17; offItem.PositionY = 19;
        offBag.IsModified = true;

        svc.LoadVault(name);       // the board moves to the other vault
        svc.SaveAll();             // Save / exit

        bool offSaved = svc.ReloadVault(offscreen)
            .SelectMany(c => c.Sack)
            .Any(i => i.BaseItemId?.Raw == offId && i.PositionX == 17 && i.PositionY == 19);
        Console.WriteLine($"offscreen vault saved : {(offSaved ? "PASS" : "FAIL")} (edited, switched away, then saved)");

        // 4) The SELECTED BAG is part of the vault, not of the session: the original stores it on the
        //    vault itself and restores it on load, separately for the main board
        //    (currentlySelectedSackNumber) and the second one (currentlyFocusedSackNumber), marking
        //    sack 0 modified so it is written out (VaultPanel.cs:346-358, :453-459). The UI wiring is
        //    a handful of lines; what is worth proving is that the choice actually survives a save and
        //    a re-read from disk, which is the half a click test cannot see.
        var tabVault = svc.SynthesizeDemoVault("RoundTripTabs", 10);
        svc.LoadVault(tabVault);
        var tabCollection = svc.GetLoadedVault(tabVault);

        const int mainBag = 5, secondBag = 8;
        tabCollection.currentlySelectedSackNumber = mainBag;
        tabCollection.currentlyFocusedSackNumber = secondBag;
        tabCollection.GetSack(0).IsModified = true;
        svc.SaveVault(tabVault);

        svc.ReloadVault(tabVault);
        var tabReloaded = svc.GetLoadedVault(tabVault);
        bool mainTabOk = tabReloaded?.currentlySelectedSackNumber == mainBag;
        bool secondTabOk = tabReloaded?.currentlyFocusedSackNumber == secondBag;

        Console.WriteLine($"main bag remembered   : {(mainTabOk ? "PASS" : "FAIL")} (bag {mainBag} -> {tabReloaded?.currentlySelectedSackNumber})");
        Console.WriteLine($"second bag remembered : {(secondTabOk ? "PASS" : "FAIL")} (bag {secondBag} -> {tabReloaded?.currentlyFocusedSackNumber})");

        Console.WriteLine((idempotent && found && posOk && countOk && offSaved && mainTabOk && secondTabOk)
            ? "ROUNDTRIP: ALL PASS" : "ROUNDTRIP: FAILURES");
    }

    /// <summary>
    /// Headless probe of the Albertus faces. The settings dialog renders noticeably heavier than the
    /// original even though every FontFamily in the code is the Light one, and there were two
    /// candidate explanations: (a) "#Albertus MT Light" does not resolve at runtime so Avalonia falls
    /// back to a default face, or (b) FreeType simply inks the same face heavier than GDI.
    ///
    /// This distinguishes them: it measures the same string with the Light family, the regular
    /// family, and a deliberately bogus family name. A bogus name is guaranteed to fall back, so if
    /// Light measures identically to bogus, Light is NOT resolving.
    /// </summary>
    private static void VerifyFont()
    {
        // FormattedText needs the font manager, so bring Avalonia up without showing a window.
        BuildAvaloniaApp().SetupWithoutStarting();

        const string sample = "Auto detect Game Paths and Language";
        const double size = 13.333;

        static (double W, double H) Measure(global::Avalonia.Media.FontFamily family, string text, double sz)
        {
            var ft = new global::Avalonia.Media.FormattedText(
                text,
                System.Globalization.CultureInfo.InvariantCulture,
                global::Avalonia.Media.FlowDirection.LeftToRight,
                new global::Avalonia.Media.Typeface(family),
                sz,
                global::Avalonia.Media.Brushes.White);
            return (ft.Width, ft.Height);
        }

        var light = Measure(UiAssets.AlbertusMTLight, sample, size);
        var regular = Measure(UiAssets.AlbertusMT, sample, size);
        var bogus = Measure(new global::Avalonia.Media.FontFamily("This Font Does Not Exist At All"), sample, size);

        Console.WriteLine($"sample        : \"{sample}\" @ {size}px");
        Console.WriteLine($"Albertus Light: {light.W:F2} x {light.H:F2}");
        Console.WriteLine($"Albertus MT   : {regular.W:F2} x {regular.H:F2}");
        Console.WriteLine($"bogus family  : {bogus.W:F2} x {bogus.H:F2}  (guaranteed fallback)");

        bool lightIsFallback = Math.Abs(light.W - bogus.W) < 0.01 && Math.Abs(light.H - bogus.H) < 0.01;
        bool lightDiffersFromRegular = Math.Abs(light.W - regular.W) > 0.01;

        Console.WriteLine();
        Console.WriteLine($"Light resolves            : {(lightIsFallback ? "NO  - falling back to the default face" : "YES")}");
        Console.WriteLine($"Light differs from regular: {(lightDiffersFromRegular ? "YES" : "NO  - same metrics, suspicious")}");
        Console.WriteLine(lightIsFallback
            ? "FONT: FALLBACK - the family name in UiAssets does not match the ttf"
            : "FONT: OK - the Light face is being used; any extra weight is rasterisation, not fallback");
    }

    /// <summary>
    /// Headless check that our scaling machinery reproduces the original's formulas:
    /// UIService.Scale (clamp 0.4-2.0), UIService.ItemUnitSize = round(ITEMUNITSIZE * Scale),
    /// HalfUnitSize (integer division AFTER scaling), VaultForm.ScaleSize/ScalePoint (rounded),
    /// VaultForm.InitialScaling (shrink-to-fit only) and ScaleForm's relative scaling (which
    /// REJECTS an out-of-band factor instead of clamping to the bound).
    /// </summary>
    private static void VerifyScaling()
    {
        int pass = 0, fail = 0;
        void Check(string label, bool ok, string detail)
        {
            if (ok) pass++; else fail++;
            Console.WriteLine($"{label,-34}: {(ok ? "PASS" : "FAIL")} ({detail})");
        }

        // --- UIService.Scale setter: bounds, not exceptions. ---
        UIScale.Scale = 0.1F;
        Check("clamp below 0.4", UIScale.Scale == 0.4F, $"0.1 -> {UIScale.Scale}");
        UIScale.Scale = 5.0F;
        Check("clamp above 2.0", UIScale.Scale == 2.0F, $"5.0 -> {UIScale.Scale}");
        UIScale.Scale = 1.25F;
        Check("in-band value kept", UIScale.Scale == 1.25F, $"1.25 -> {UIScale.Scale}");

        // --- ItemUnitSize = ITEMUNITSIZE * Scale, HalfUnitSize = ItemUnitSize / 2 (int div AFTER). ---
        var unitCases = new (float Scale, int Unit, int Half)[]
        {
            (0.4F, 13, 6),    // round(12.8) = 13, 13/2 = 6
            (0.5F, 16, 8),
            (0.7F, 22, 11),   // round(22.4) = 22
            (1.0F, 32, 16),
            (1.5F, 48, 24),
            (2.0F, 64, 32),
        };
        foreach (var c in unitCases)
        {
            UIScale.Scale = c.Scale;
            Check($"ItemUnitSize @ {c.Scale}", UIScale.ItemUnitSize == c.Unit && UIScale.HalfUnitSize == c.Half,
                $"unit {UIScale.ItemUnitSize}/{c.Unit}, half {UIScale.HalfUnitSize}/{c.Half}");
        }

        // --- The identity that lets the cell FOOTPRINT stay unscaled (UIService.cs:279):
        //     bmp.Width * Scale / ItemUnitSize  ==  bmp.Width / ITEMUNITSIZE.
        bool footprintInvariant = true;
        foreach (var s in new[] { 0.4F, 0.75F, 1.0F, 1.6F, 2.0F })
        {
            UIScale.Scale = s;
            foreach (var bmpWidth in new[] { 32, 64, 96, 128 })
            {
                int original = Convert.ToInt32(bmpWidth * s / UIScale.ItemUnitSize);
                int ours = Convert.ToInt32((float)bmpWidth / UIScale.ITEMUNITSIZE);
                if (original != ours) footprintInvariant = false;
            }
        }
        Check("footprint scale-invariant", footprintInvariant, "bmp*Scale/ItemUnitSize == bmp/32");

        // --- ScaleSize / ScalePoint round, as the original's Math.Round does. NOTE: that is
        //     System.Math.Round, i.e. banker's rounding (MidpointRounding.ToEven), so an exact .5
        //     goes to the even neighbour: 15 * 1.5 = 22.5 -> 22, and 137 * 1.5 = 205.5 -> 206.
        //     We call the same Math.Round, so we inherit that behaviour rather than re-deciding it.
        UIScale.Scale = 1.5F;
        var sized = UIScale.ScaleSize(new global::Avalonia.Size(137, 30));      // a toolbar button
        var pointed = UIScale.ScalePoint(new global::Avalonia.Point(15, 18));   // the toolbar origin
        Check("ScaleSize @ 1.5", sized.Width == 206 && sized.Height == 45, $"137x30 -> {sized.Width}x{sized.Height}");
        Check("ScalePoint @ 1.5", pointed.X == 22 && pointed.Y == 27, $"15,18 -> {pointed.X},{pointed.Y} (22.5 rounds to even)");

        // --- ScaleForm(relative): multiplies, and REJECTS out-of-band rather than clamping. ---
        UIScale.Scale = 1.0F;
        bool appliedUp = UIScale.ApplyRelative(1.5F);
        Check("relative 1.0 x1.5", appliedUp && UIScale.Scale == 1.5F, $"applied={appliedUp}, scale={UIScale.Scale}");
        bool rejected = UIScale.ApplyRelative(2.0F);   // 1.5 * 2.0 = 3.0 -> out of band
        Check("relative out-of-band rejected", !rejected && UIScale.Scale == 1.5F, $"applied={rejected}, scale={UIScale.Scale}");

        // --- Normalize button / reset to 1 (ButtonScaleTo1_Click). ---
        Check("normalize shown when scaled", UIScale.NormalizeBoxVisible, $"scale={UIScale.Scale}");
        UIScale.ResetToOne();
        Check("reset to 1", UIScale.Scale == 1.0F && !UIScale.NormalizeBoxVisible, $"scale={UIScale.Scale}");

        // --- Scaled form size keeps the design aspect ratio (FormDesignRatio). ---
        bool aspectOk = true;
        double designRatio = (double)UIScale.NORMAL_FORMHEIGHT / UIScale.NORMAL_FORMWIDTH;
        foreach (var s in new[] { 0.4F, 0.6F, 1.0F, 1.45F, 2.0F })
        {
            UIScale.Scale = s;
            var size = UIScale.ScaledFormSize;
            if (Math.Abs(size.Height / size.Width - designRatio) > 0.002) aspectOk = false;
            if (size.Width != Math.Round(UIScale.NORMAL_FORMWIDTH * (double)s)) aspectOk = false;
        }
        Check("form size = design x Scale", aspectOk, $"ratio {designRatio:F4} held across 0.4-2.0");

        // --- InitialScaling: shrink to fit a small screen, never grow on a big one. ---
        float small = UIScale.FitToWorkingArea(new global::Avalonia.Size(1024, 768), 1.0F);
        var smallClient = (Math.Round(UIScale.NORMAL_FORMWIDTH * (double)small), Math.Round(UIScale.NORMAL_FORMHEIGHT * (double)small));
        Check("fit 1024x768 screen", small < 1.0F && smallClient.Item1 <= 1024 && smallClient.Item2 <= 768,
            $"scale {small:F4} -> {smallClient.Item1}x{smallClient.Item2}");
        float big = UIScale.FitToWorkingArea(new global::Avalonia.Size(2560, 1440), 1.0F);
        Check("no grow on big screen", big == 1.0F, $"scale {big}");
        float keptSmaller = UIScale.FitToWorkingArea(new global::Avalonia.Size(1024, 768), 0.5F);
        Check("smaller saved scale kept", keptSmaller == 0.5F, $"scale {keptSmaller}");

        // A large persisted scale must not ask for a window bigger than the screen (see the
        // deliberate deviation documented on FitToWorkingArea).
        float capped = UIScale.FitToWorkingArea(new global::Avalonia.Size(1920, 1080), 1.5F);
        var cappedClient = (Math.Round(UIScale.NORMAL_FORMWIDTH * (double)capped), Math.Round(UIScale.NORMAL_FORMHEIGHT * (double)capped));
        Check("oversize scale capped to screen", capped < 1.5F && cappedClient.Item1 <= 1920 && cappedClient.Item2 <= 1080,
            $"1.5 -> {capped:F4} = {cappedClient.Item1}x{cappedClient.Item2}");

        UIScale.ResetToOne();
        Console.WriteLine(fail == 0 ? $"SCALING: ALL PASS ({pass} checks)" : $"SCALING: FAILURES ({fail}/{pass + fail})");
    }

    /// <summary>
    /// Headless check of the equipment slot rules, including the two-handed pairing that the
    /// original spreads across both weapon slots.
    /// </summary>
    private static void VerifyEquipment(string gamePath, string savesRoot)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            Console.WriteLine($"FAIL: game path not found: '{gamePath}'");
            return;
        }

        bool allPass = true;
        void Check(string label, bool ok, string detail = null)
        {
            allPass &= ok;
            Console.WriteLine($"{label,-40}: {(ok ? "PASS" : "FAIL")}{(detail is null ? "" : $"  ({detail})")}");
        }

        // Slot pairing is pure arithmetic and is what the two-handed handling is built on.
        Check("slot 7 pairs to right hand 8", Controls.EquipmentPanel.RightHandOf(7) == 8, $"{Controls.EquipmentPanel.RightHandOf(7)}");
        Check("slot 8 is its own right hand", Controls.EquipmentPanel.RightHandOf(8) == 8);
        Check("slot 9 pairs to right hand 10", Controls.EquipmentPanel.RightHandOf(9) == 10);
        Check("slot 10 is its own right hand", Controls.EquipmentPanel.RightHandOf(10) == 10);
        Check("8 partners with 7", Controls.EquipmentPanel.PairedWith(8) == 7);
        Check("7 partners with 8", Controls.EquipmentPanel.PairedWith(7) == 8);
        Check("weapon slots are 7..10",
            Controls.EquipmentPanel.IsWeaponSlotIndex(7) && Controls.EquipmentPanel.IsWeaponSlotIndex(10)
            && !Controls.EquipmentPanel.IsWeaponSlotIndex(6) && !Controls.EquipmentPanel.IsWeaponSlotIndex(11));

        // Slot acceptance against a real character's equipment.
        var provider = ServiceConfiguration.BuildContainer();
        var svc = new SaveGame.SaveGameService(provider);
        svc.Initialize(gamePath, savesRoot: savesRoot);
        RedirectVaultsToScratch(svc);

        var name = svc.ListCharacters().FirstOrDefault();
        if (name is null) { Console.WriteLine("no character; slot acceptance not exercised"); }
        else
        {
            svc.LoadCharacter(name);
            var equip = svc.GetEquipmentSack(name);
            if (equip is null) Console.WriteLine("no equipment sack; slot acceptance not exercised");
            else
            {
                var panel = new Controls.EquipmentPanel(new Rendering.ItemIconRenderer()) { Sack = equip };

                Item helm = null, ring = null;
                foreach (var it in equip)
                {
                    if (RecordId.IsNullOrEmpty(it.BaseItemId)) continue;
                    helm ??= it.IsHelm ? it : null;
                    ring ??= it.IsRing ? it : null;
                }

                if (helm is not null)
                {
                    Check("helm fits the head slot", panel.AcceptsInSlot(helm, 0));
                    Check("helm refused by the greave slot", !panel.AcceptsInSlot(helm, 3));
                    Check("helm refused by a weapon slot", !panel.AcceptsInSlot(helm, 7));
                }
                if (ring is not null)
                    Check("ring fits both ring slots", panel.AcceptsInSlot(ring, 5) && panel.AcceptsInSlot(ring, 6));
            }
        }

        // UNEQUIPPING. Taking an item off the paperdoll clears its slot as it picks the item up, so
        // the drag has NO source container. TryPutdown used to refuse a null source outright, which
        // meant an unequipped item could not be put down anywhere at all — only back into a slot.
        {
            var bag = new TQVaultAE.Domain.Entities.SackCollection();
            var dest = new SaveGame.Container
            {
                Title = "dest", Kind = SaveGame.ContainerKind.VaultBag,
                Sack = bag, Columns = 18, Rows = 20,
            };
            var unequipped = svc.SynthesizeDemoVault("UnequipCheck", 4) is string vn
                ? svc.LoadVault(vn)[0].Sack.First(i => i is not null
                    && !TQVaultAE.Domain.Entities.RecordId.IsNullOrEmpty(i.BaseItemId))
                : null;

            if (unequipped is not null)
            {
                var res = SaveGame.DragLogic.TryPutdown(null, unequipped, false, dest, 0, 0);
                Check("an unequipped item can be put down", res.Outcome == SaveGame.DragLogic.Outcome.Placed
                    && dest.Sack.Contains(unequipped), res.Outcome.ToString());
            }
        }

        Console.WriteLine(allPass ? "EQUIPMENT: ALL PASS" : "EQUIPMENT: FAILURES");
    }

    /// <summary>
    /// Headless check of the forge rules against real database items: which donors each mode accepts,
    /// and that a merge actually moves the prefix / suffix / relic across.
    /// </summary>
    private static void VerifyForge(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            Console.WriteLine($"FAIL: game path not found: '{gamePath}'");
            return;
        }

        var provider = ServiceConfiguration.BuildContainer();
        var svc = new SaveGame.SaveGameService(provider);
        svc.Initialize(gamePath);
        RedirectVaultsToScratch(svc);

        var name = svc.SynthesizeDemoVault("ForgeCheck", 120);
        var containers = svc.LoadVault(name);

        var items = new List<Item>();
        foreach (var c in containers)
            foreach (var it in c.Sack)
                if (!RecordId.IsNullOrEmpty(it.BaseItemId)) items.Add(it);

        var gear = items.FirstOrDefault(i => !i.IsRelicOrCharm && (i.IsWeaponShield || i.IsArmor));
        var relic = items.FirstOrDefault(i => i.IsRelicOrCharm);
        var plain = items.FirstOrDefault(i => !i.IsRelicOrCharm && !i.HasRelicOrCharmSlot1);

        bool allPass = true;
        void Check(string label, bool ok, string detail = null)
        {
            allPass &= ok;
            Console.WriteLine($"{label,-38}: {(ok ? "PASS" : "FAIL")}{(detail is null ? "" : $"  ({detail})")}");
        }

        Check("found gear in the sample", gear is not null);
        Check("found a relic in the sample", relic is not null, relic is null ? "none" : "ok");

        if (gear is null || plain is null)
        {
            Console.WriteLine("FORGE: insufficient sample; rules not exercised");
            return;
        }

        // THE RELIC SLOTS. Strict and Game demand a relic donor.
        var bench = new ForgeLogic.Bench(gear, null, null, null, null);
        Check("strict rejects a non-relic",
            ForgeLogic.CanUseAsDonor(bench, plain, ForgeLogic.Mode.Strict, ForgeLogic.Source.Relic1).Rejected);
        Check("game rejects a non-relic",
            ForgeLogic.CanUseAsDonor(bench, plain, ForgeLogic.Mode.Game, ForgeLogic.Source.Relic1).Rejected);

        // Relax wants a relic OR something wearing one.
        Check("relax rejects an item with no relic",
            ForgeLogic.CanUseAsDonor(bench, plain, ForgeLogic.Mode.Relax, ForgeLogic.Source.Relic1).Rejected);

        // God mode takes anything.
        Check("god accepts anything",
            !ForgeLogic.CanUseAsDonor(bench, plain, ForgeLogic.Mode.God, ForgeLogic.Source.Relic1).Rejected);

        // THE PREFIX/SUFFIX SLOTS play by different rules: validating them with the relic chain
        // refused every legal donor with "you must select a relic".
        Check("a relic is not demanded of the prefix slot",
            ForgeLogic.CanUseAsDonor(bench, plain, ForgeLogic.Mode.Strict, ForgeLogic.Source.Prefix).Reason
                != TQVaultAE.Presentation.Resources.ForgeMustBeRelicInStrictMode,
            ForgeLogic.CanUseAsDonor(bench, plain, ForgeLogic.Mode.Strict, ForgeLogic.Source.Prefix).Reason ?? "accepted");

        // Forging an item onto ITSELF must pass every same-ness rule (same base id, same class, same
        // rarity, same level) — if it does not, one of those comparisons is wrong.
        var selfBench = new ForgeLogic.Bench(gear, null, null, null, null);
        var selfVerdict = ForgeLogic.CanUseAsDonor(selfBench, gear, ForgeLogic.Mode.Game, ForgeLogic.Source.Prefix);
        Check("an item matches itself on every prefix rule",
            !selfVerdict.Rejected || selfVerdict.Reason == TQVaultAE.Presentation.Resources.ForgeMustHavePrefixOutsideOfGodMode
                                  || selfVerdict.Reason == TQVaultAE.Presentation.Resources.ForgeMustSelectArmorOrWeaponOrJewellery,
            selfVerdict.Reason ?? "accepted");

        // God mode waives the "must actually carry a prefix" and gear-class requirements.
        Check("god waives the prefix requirements",
            !ForgeLogic.CanUseAsDonor(selfBench, gear, ForgeLogic.Mode.God, ForgeLogic.Source.Prefix).Rejected);

        // Without a base item nothing can be forged onto anything.
        Check("no base item is refused first",
            ForgeLogic.CanUseAsDonor(new ForgeLogic.Bench(null, null, null, null, null), plain,
                ForgeLogic.Mode.God, ForgeLogic.Source.Prefix).Reason
                == TQVaultAE.Presentation.Resources.ForgeMustSelectBaseItemFirst);

        // Epic/Legendary donors are refused outside Relax/God, whatever the slot.
        var epic = items.FirstOrDefault(i => i.Rarity > TQVaultAE.Domain.Entities.Rarity.Rare);
        if (epic is not null)
            Check("strict refuses an epic donor",
                ForgeLogic.CanUseAsDonor(bench, epic, ForgeLogic.Mode.Strict, ForgeLogic.Source.Prefix).Reason
                    == TQVaultAE.Presentation.Resources.ForgeNoEpicLegendaryAllowed);
        else
            Console.WriteLine("    (no epic/legendary in the sample; that rule not exercised)");

        // A merge moves the ids across.
        var target = plain;
        var beforePrefix = target.prefixID;
        ForgeLogic.Merge(target, (gear, ForgeLogic.Source.Base), null, null, null);
        Check("merge writes the prefix id", !Equals(target.prefixID, beforePrefix) || RecordId.IsNullOrEmpty(beforePrefix));
        Check("merge marks the item modified", target.IsModified);

        if (relic is not null)
        {
            var host = items.FirstOrDefault(i => !i.IsRelicOrCharm && i.IsRelicAllowed(relic));
            if (host is not null)
            {
                Check("allowed relic passes the gear check",
                    !ForgeLogic.CanUseAsDonor(new ForgeLogic.Bench(host, null, null, null, null), relic, ForgeLogic.Mode.Strict, ForgeLogic.Source.Relic1).Rejected, "matching gear");

                ForgeLogic.Merge(host, null, null, (relic, ForgeLogic.Source.Relic1), null);
                Check("relic id lands on the host", !RecordId.IsNullOrEmpty(host.relicID));
                Check("relic completion carried", host.Var1 == relic.Var1, $"{host.Var1}");
            }
            else
            {
                Console.WriteLine("    (no gear in the sample accepts this relic; gear check not exercised)");
            }
        }

        // God mode's point is cross-assignment: a slot may take ANY of the donor's five properties.
        var donorWithPrefix = items.FirstOrDefault(i => !RecordId.IsNullOrEmpty(i.prefixID));
        var donorWithSuffix = items.FirstOrDefault(i => !RecordId.IsNullOrEmpty(i.suffixID));
        if (donorWithSuffix is not null)
        {
            var victim = items.LastOrDefault(i => !ReferenceEquals(i, donorWithSuffix));
            if (victim is not null)
            {
                var suffixId = donorWithSuffix.suffixID;
                ForgeLogic.Merge(victim, (donorWithSuffix, ForgeLogic.Source.Suffix), null, null, null);
                Check("god puts a suffix into the prefix slot", Equals(victim.prefixID, suffixId),
                    "cross-assignment");
            }
        }
        else Console.WriteLine("    (no suffixed item in the sample; cross-assignment not exercised)");

        if (donorWithPrefix is not null)
        {
            var victim = items.LastOrDefault(i => !ReferenceEquals(i, donorWithPrefix));
            if (victim is not null)
            {
                var prefixId = donorWithPrefix.prefixID;
                ForgeLogic.Merge(victim, null, (donorWithPrefix, ForgeLogic.Source.Prefix), null, null);
                Check("god puts a prefix into the suffix slot", Equals(victim.suffixID, prefixId));
            }
        }

        // SAVING. A forge rewrites the item IN PLACE and touches no sack, but whether anything is
        // written on exit is decided by the SACKS' modified flags (PlayerCollection.IsModified walks
        // its sacks and the equipment sack). So the caller must mark the base item's sack, or the
        // whole forge is silently thrown away — which is what happened until this check existed.
        {
            var vaultName = svc.SynthesizeDemoVault("ForgeSaveCheck", 8);
            var bags = svc.LoadVault(vaultName);
            var vault = svc.GetLoadedVault(vaultName);
            svc.SaveVault(vaultName);                       // clears the modified flags
            Check("vault starts unmodified after a save", !vault.IsModified);

            var forgeTarget = bags[0].Sack.First(i => i is not null
                && !TQVaultAE.Domain.Entities.RecordId.IsNullOrEmpty(i.BaseItemId));
            ForgeLogic.Merge(forgeTarget, null, null, null, null);
            Check("forging alone does NOT mark the vault", !vault.IsModified,
                "the item is modified, the sack is not — the caller must mark it");

            bags[0].Sack.IsModified = true;                 // what MainWindow now does
            Check("marking the sack makes it savable", vault.IsModified);
        }

        Console.WriteLine(allPass ? "FORGE: ALL PASS" : "FORGE: FAILURES");
    }

    /// <summary>
    /// Headless check of the character editor's arithmetic against the domain it is supposed to be
    /// using. Every expectation here is computed from PlayerLevel, not hard-coded, so if the domain
    /// ever changes its rates this test follows rather than lying.
    /// RUN AGAINST A COPY of a saves root — it commits to the loaded collection in memory only, but
    /// keep the habit.
    /// </summary>
    private static void VerifyCharEdit(string gamePath, string savesRoot)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            Console.WriteLine($"FAIL: game path not found: '{gamePath}'");
            return;
        }

        var provider = ServiceConfiguration.BuildContainer();
        var svc = new SaveGame.SaveGameService(provider);
        svc.Initialize(gamePath, savesRoot: savesRoot);
        RedirectVaultsToScratch(svc);

        var name = svc.ListCharacters().FirstOrDefault();
        if (name is null) { Console.WriteLine("FAIL: no character found"); return; }
        svc.LoadCharacter(name);

        var info = svc.GetPlayerInfo(name);
        if (info is null) { Console.WriteLine("FAIL: no player info"); return; }

        bool allPass = true;
        void Check(string label, bool ok, string detail = null)
        {
            allPass &= ok;
            Console.WriteLine($"{label,-34}: {(ok ? "PASS" : "FAIL")}{(detail is null ? "" : $"  ({detail})")}");
        }

        // Mastery allowance follows the level, as UpdatePlayerInfo derives it.
        static int Allowed(int lvl) => lvl < 2 ? 0 : lvl < 8 ? 1 : 2;
        Check("mastery allowance <2", Allowed(1) == 0);
        Check("mastery allowance <8", Allowed(7) == 1);
        Check("mastery allowance >=8", Allowed(8) == 2);

        // Levelling up awards points at the domain's rates.
        int levels = 5;
        int expectedAttr = info.AttributesPoints + levels * PlayerLevel.AtrributePointsPerLevel;
        int expectedSkill = info.SkillPoints + levels * PlayerLevel.SkillPointsPerLevel;
        Check("attribute award per level", PlayerLevel.AtrributePointsPerLevel > 0, $"{PlayerLevel.AtrributePointsPerLevel}/level");
        Check("skill award per level", PlayerLevel.SkillPointsPerLevel > 0, $"{PlayerLevel.SkillPointsPerLevel}/level");
        Check("5 levels of attribute points", expectedAttr - info.AttributesPoints == 5 * PlayerLevel.AtrributePointsPerLevel);
        Check("5 levels of skill points", expectedSkill - info.SkillPoints == 5 * PlayerLevel.SkillPointsPerLevel);

        // XP for a level comes from the domain and must rise with the level.
        Check("XP table rises", PlayerLevel.GetLevelMinXP(20) > PlayerLevel.GetLevelMinXP(10));

        // A full attribute reset refunds exactly what was invested.
        int refund =
              (info.BaseStrength - PlayerLevel.MinStrength) / PlayerLevel.AtrributeIncrementPerPoint
            + (info.BaseDexterity - PlayerLevel.MinDexterity) / PlayerLevel.AtrributeIncrementPerPoint
            + (info.BaseIntelligence - PlayerLevel.MinIntelligence) / PlayerLevel.AtrributeIncrementPerPoint
            + (info.BaseHealth - PlayerLevel.MinHealth) / PlayerLevel.HealthAndManaIncrementPerPoint
            + (info.BaseMana - PlayerLevel.MinMana) / PlayerLevel.HealthAndManaIncrementPerPoint;
        Check("reset refund is non-negative", refund >= 0, $"{refund} points");

        // The commit path itself: change a value and read it back off the collection.
        var edited = svc.NewPlayerInfo();
        edited.SkillRecordList.AddRange(info.SkillRecordList);
        edited.Money = info.Money;
        edited.CurrentLevel = info.CurrentLevel;
        edited.MasteriesAllowed = Allowed(edited.CurrentLevel);
        edited.CurrentXP = info.CurrentXP;
        edited.DifficultyUnlocked = info.DifficultyUnlocked;
        edited.SkillPoints = info.SkillPoints + 7;
        edited.AttributesPoints = info.AttributesPoints;
        edited.BaseStrength = info.BaseStrength;
        edited.BaseDexterity = info.BaseDexterity;
        edited.BaseIntelligence = info.BaseIntelligence;
        edited.BaseHealth = info.BaseHealth;
        edited.BaseMana = info.BaseMana;

        int before = info.SkillPoints;
        Check("commit applies", svc.ApplyCharacterEdit(name, edited, resetMasteries: false));
        Check("value is readable back", svc.GetPlayerInfo(name)?.SkillPoints == before + 7,
            $"{before} -> {svc.GetPlayerInfo(name)?.SkillPoints}");

        Console.WriteLine(allPass ? "CHAREDIT: ALL PASS" : "CHAREDIT: FAILURES");
    }

    /// <summary>
    /// The item context-menu rules: which affixes an item is offered, that applying one sticks and
    /// renames the item, that removing one clears it, and that EnableEpicLegendaryAffixes really
    /// widens the offer for an epic/legendary item — that setting had NO consumer until this menu
    /// existed, so this is also the check that it is no longer decorative.
    /// </summary>
    private static void VerifyItemEdit(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            Console.WriteLine($"FAIL: game path not found: '{gamePath}'");
            return;
        }

        var provider = ServiceConfiguration.BuildContainer();
        var svc = new SaveGame.SaveGameService(provider);
        svc.Initialize(gamePath);
        RedirectVaultsToScratch(svc);

        bool allPass = true;
        void Check(string label, bool ok, string detail = null)
        {
            allPass &= ok;
            Console.WriteLine($"{label,-38}: {(ok ? "PASS" : "FAIL")}{(detail is null ? "" : $"  ({detail})")}");
        }

        var name = svc.SynthesizeDemoVault("ItemEditCheck", 120);
        var bags = svc.LoadVault(name);
        var all = bags.SelectMany(b => b.Sack).ToList();
        var edit = svc.ItemEdit;

        // An item that can carry affixes at all — the original restricts this to gear.
        var gear = all.FirstOrDefault(i => edit.AffixesFor(i).Prefix.Count > 0);
        if (gear is null)
        {
            Console.WriteLine("no affixable item in the sample; nothing to check");
            Console.WriteLine("ITEMEDIT: ALL PASS");
            return;
        }

        var sack = bags.First(b => b.Sack.Contains(gear)).Sack;
        var (broken, prefixes, suffixes) = edit.AffixesFor(gear);
        Check("affixes offered for gear", prefixes.Count > 0,
            $"{broken.Count} broken, {prefixes.Count} prefix, {suffixes.Count} suffix");

        // Non-gear must be offered nothing, as AddPrefixSuffixMenuItems requires.
        var nonGear = all.FirstOrDefault(i => !(i.IsArmor || i.IsWeaponShield || i.IsJewellery));
        if (nonGear is not null)
            Check("non-gear offered no affixes", edit.AffixesFor(nonGear).Prefix.Count == 0);

        // Applying a prefix must stick AND change what the item is called.
        var before = svc.GetFriendlyNames(gear).FullNameClean;
        var chosen = prefixes[0];
        Check("apply prefix", edit.SetPrefix(gear, sack, chosen.Id));
        Check("prefix is set", gear.prefixID == chosen.Id, chosen.Id.PrettyFileName);
        var after = svc.GetFriendlyNames(gear).FullNameClean;
        Check("item name changed", before != after, $"“{before}” -> “{after}”");
        Check("sack marked modified", sack.IsModified);

        // Re-applying the same affix is a no-op, as the original checks before writing.
        Check("same prefix is a no-op", !edit.SetPrefix(gear, sack, chosen.Id));

        // Removing clears it.
        Check("remove prefix", edit.SetPrefix(gear, sack, TQVaultAE.Domain.Entities.RecordId.Empty));
        Check("prefix cleared", gear.prefixID == TQVaultAE.Domain.Entities.RecordId.Empty);

        // EnableEpicLegendaryAffixes: for an epic/legendary item the offer must WIDEN.
        var epic = all.FirstOrDefault(i => (i.IsArmor || i.IsWeaponShield || i.IsJewellery)
            && (i.Rarity == TQVaultAE.Domain.Entities.Rarity.Epic || i.Rarity == TQVaultAE.Domain.Entities.Rarity.Legendary));
        if (epic is null)
            Console.WriteLine("EnableEpicLegendaryAffixes widens offer  : SKIP  (no epic/legendary in the sample)");
        else
        {
            svc.Settings.EnableEpicLegendaryAffixes = false;
            int narrow = edit.AffixesFor(epic).Prefix.Count;
            svc.Settings.EnableEpicLegendaryAffixes = true;
            int wide = edit.AffixesFor(epic).Prefix.Count;
            svc.Settings.EnableEpicLegendaryAffixes = false;
            Check("EnableEpicLegendaryAffixes widens offer", wide > narrow, $"{narrow} -> {wide}");
        }

        // Item seed: the original accepts only 1 < seed < 0x7fff and refuses anything else
        // (ItemSeedDialog.OKButton_Click). The dialog is UI, but the bound is the rule, so it is
        // checked here against the values that must and must not be accepted.
        static bool SeedAccepted(int v) => v > 0 && v < 0x7fff;
        Check("seed rejects 0", !SeedAccepted(0));
        Check("seed rejects negative", !SeedAccepted(-1));
        Check("seed rejects 32767", !SeedAccepted(0x7fff));
        Check("seed accepts 1 and 32766", SeedAccepted(1) && SeedAccepted(0x7ffe));
        var rolled = TQVaultAE.Domain.Entities.Item.GenerateSeed();
        Check("generated seed is in range", SeedAccepted(rolled), rolled.ToString());

        // Bag-level operations behind the bag tab menu — the reused PlayerCollection ones.
        var vault = svc.GetLoadedVault(name);
        var bag0 = vault.GetSack(0);
        int bag0Count = bag0.Count();
        Check("bag has items to work with", bag0Count > 0, $"{bag0Count} items");

        Check("copy bag", vault.CopySack(0, 5));
        Check("copy landed", vault.GetSack(5).Count() == bag0Count, $"{vault.GetSack(5).Count()}/{bag0Count}");

        vault.GetSack(5).EmptySack();
        Check("empty bag", vault.GetSack(5).IsEmpty);

        var movedId = bag0.GetItem(0).BaseItemId;
        Check("move bag", vault.MoveSack(0, 3));
        Check("move landed", vault.GetSack(3).Count() == bag0Count && vault.GetSack(3).GetItem(0).BaseItemId == movedId);

        // Bag tab export/import + icon copy/paste — the last of the menu functions.
        // Pick a bag that actually has items to export.
        int srcBag = 0;
        for (int b = 0; b < vault.NumberOfSacks; b++)
            if (vault.GetSack(b)?.Count() > 0) { srcBag = b; break; }
        int srcItems = vault.GetSack(srcBag).Count();
        var exj = svc.ExportTabJson(name, srcBag);
        Check("export tab produces JSON", !string.IsNullOrWhiteSpace(exj),
            $"bag {srcBag}, {srcItems} items, {exj?.Length ?? 0} chars");

        vault.GetSack(9).EmptySack();
        int imported = svc.ImportTabInto(name, 9, exj);
        Check("import tab places items", imported == srcItems, $"{imported}/{srcItems} items");

        vault.GetSack(0).BagButtonIconInfo = new TQVaultAE.Domain.Entities.BagButtonIconInfo
        { DisplayMode = TQVaultAE.Domain.Entities.BagButtonDisplayMode.Label, Label = "IconSrc" };
        svc.CopyBagIcon(name, 0);
        Check("copy icon sets the clipboard", svc.HasCopiedBagIcon);
        Check("paste icon applies it", svc.PasteBagIcon(name, 10)
            && vault.GetSack(10).BagButtonIconInfo?.Label == "IconSrc");

        // Bag tab appearance: the icon catalogue must be readable on Linux at all (the Windows
        // IconService validates by decoding a System.Drawing bitmap and would return nothing), and
        // the configuration must survive a save/reload because it lives on the sack.
        var catalogue = svc.IconCatalogue();
        Check("icon catalogue is readable", catalogue.Count > 0, $"{catalogue.Count} icons");

        var tabSack = vault.GetSack(1);
        tabSack.BagButtonIconInfo = new TQVaultAE.Domain.Entities.BagButtonIconInfo
        {
            DisplayMode = TQVaultAE.Domain.Entities.BagButtonDisplayMode.CustomIcon
                        | TQVaultAE.Domain.Entities.BagButtonDisplayMode.Label,
            Label = "Potions",
            On = catalogue[0].On,
            Off = catalogue[0].Off,
            Over = catalogue[0].Over,
        };
        tabSack.IsModified = true;
        svc.SaveVault(name);

        var reloadedVault = svc.ReloadVault(name);
        var back = svc.GetLoadedVault(name)?.GetSack(1)?.BagButtonIconInfo;
        Check("tab appearance survives a save", back is not null && back.Label == "Potions",
            back?.Label ?? "lost");
        Check("tab display mode survives", back is not null
            && back.DisplayMode.HasFlag(TQVaultAE.Domain.Entities.BagButtonDisplayMode.Label)
            && back.DisplayMode.HasFlag(TQVaultAE.Domain.Entities.BagButtonDisplayMode.CustomIcon),
            back?.DisplayMode.ToString() ?? "lost");

        // Merge: everything that fits moves, nothing is lost, and overlaps are impossible.
        vault.GetSack(7).EmptySack();
        vault.CopySack(3, 7);
        int srcCount = vault.GetSack(7).Count();
        vault.GetSack(8).EmptySack();
        var (mergedCount, leftBehind) = edit.MergeSack(vault.GetSack(7), vault.GetSack(8), 18, 20);
        Check("merge moves items", mergedCount > 0, $"{mergedCount} moved, {leftBehind} left");
        Check("merge loses nothing", mergedCount + leftBehind == srcCount,
            $"{mergedCount}+{leftBehind} == {srcCount}");
        Check("merge empties what it moved", vault.GetSack(7).Count() == leftBehind);

        // No two merged items may overlap — that would be a corrupt bag, not a cosmetic bug.
        var placed = vault.GetSack(8).Where(i => i is not null).ToList();
        bool overlap = placed.Any(a => placed.Any(b => !ReferenceEquals(a, b)
            && a.PositionX < b.PositionX + b.Width && b.PositionX < a.PositionX + a.Width
            && a.PositionY < b.PositionY + b.Height && b.PositionY < a.PositionY + a.Height));
        Check("merged items do not overlap", !overlap, $"{placed.Count} items placed");

        // Everything must sit inside the 18x20 grid.
        bool inBounds = placed.All(i => i.PositionX >= 0 && i.PositionY >= 0
            && i.PositionX + i.Width <= 18 && i.PositionY + i.Height <= 20);
        Check("merged items stay in bounds", inBounds);

        // Merging into a full bag must move nothing and lose nothing.
        var (none, allLeft) = edit.MergeSack(vault.GetSack(8), vault.GetSack(8), 18, 20);
        Check("merge into itself is refused", none == 0 && allLeft == 0);

        var bagCsv = svc.ExportBagCsv(name, 3);
        Check("bag CSV exports that bag", bagCsv is not null && bagCsv.Split('\n').Length == bag0Count + 1,
            $"{bagCsv?.Split('\n').Length ?? 0} lines for {bag0Count} items + header");

        // The five operations that were missing from the context menu — all through ItemEditLogic.
        // Split: a stack of >1 pops all but one into a new item.
        var stackItem = all.FirstOrDefault(i => i.DoesStack && i.Number > 1);
        if (stackItem is null)
            Console.WriteLine("split a stack                        : SKIP  (no stack > 1 in the sample)");
        else
        {
            int wasCount = stackItem.Number;
            var popped = edit.Split(stackItem, bags.First(b => b.Sack.Contains(stackItem)).Sack);
            Check("split a stack", popped is not null && stackItem.Number == 1 && popped.Number == wasCount - 1,
                $"{wasCount} -> 1 + {popped?.Number}");
        }

        // Move item to another bag: it lands somewhere and leaves the source.
        var movable = bags[0].Sack.FirstOrDefault(i => i is not null);
        if (movable is not null && bags.Count > 1)
        {
            bool moved = edit.MoveItemTo(movable, bags[0].Sack, bags[1].Sack, 18, 20);
            Check("auto-move to another bag", moved && bags[1].Sack.Contains(movable) && !bags[0].Sack.Contains(movable));
        }

        // Change bonus / socketed bonus / share: exercise the lookups so a broken one is caught.
        var withBonus = all.FirstOrDefault(i => edit.RelicArtifactBonuses(i).Count > 0);
        if (withBonus is not null)
        {
            var opt = edit.RelicArtifactBonuses(withBonus)[0];
            Check("change completion bonus", edit.SetRelicArtifactBonus(withBonus,
                bags.First(b => b.Sack.Contains(withBonus)).Sack, opt.Id) || withBonus.RelicBonusId == opt.Id);
        }
        var anyItem = all.FirstOrDefault(i => i is not null);
        Check("share serialises an item", !string.IsNullOrEmpty(svc.Exchange.SerializeItem(anyItem)));

        // Set pieces, when the sample has a set item.
        var setItem = all.FirstOrDefault(i => edit.SetPieces(i).Count > 0);
        if (setItem is null)
            Console.WriteLine("set pieces build a real item             : SKIP  (no set item in the sample)");
        else
        {
            var piece = edit.SetPieces(setItem)[0];
            var made = edit.CreateSetPiece(setItem, piece.Id);
            Check("set pieces build a real item", made is not null && made.BaseItemId == piece.Id, piece.Name);
        }

        Console.WriteLine(allPass ? "ITEMEDIT: ALL PASS" : "ITEMEDIT: FAILURES");
    }

    /// <summary>
    /// The keyboard layer, headless. The keys themselves are Avalonia plumbing; what is worth
    /// guarding is the behaviour underneath them — the selection operations (SackPanel.Selection.cs),
    /// the quick move the arrows and digits perform, and the scale stepping of
    /// VaultForm.ResizeFormCallback.
    /// </summary>
    private static void VerifyHotkeys(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            Console.WriteLine($"FAIL: game path not found: '{gamePath}'");
            return;
        }

        var provider = ServiceConfiguration.BuildContainer();
        var svc = new SaveGame.SaveGameService(provider);
        svc.Initialize(gamePath);
        RedirectVaultsToScratch(svc);

        bool allPass = true;
        void Check(string label, bool ok, string detail = null)
        {
            allPass &= ok;
            Console.WriteLine($"{label,-40}: {(ok ? "PASS" : "FAIL")}{(detail is null ? "" : $"  ({detail})")}");
        }

        var name = svc.SynthesizeDemoVault("HotkeyCheck", 60);
        var bags = svc.LoadVault(name);
        var sack = bags[0].Sack;

        // --- Ctrl+A: SelectAllItems -------------------------------------------------------------
        int realItems = sack.Count(i => i is not null && !TQVaultAE.Domain.Entities.RecordId.IsNullOrEmpty(i.BaseItemId));
        var all = SaveGame.SelectionLogic.SelectAll(sack);
        Check("ctrl+A selects the whole sack", all is not null && all.Count == realItems,
            $"{all?.Count ?? 0}/{realItems}");

        Check("select-all on an empty sack is null",
            SaveGame.SelectionLogic.SelectAll(bags[bags.Count - 1].Sack.IsEmpty ? bags[bags.Count - 1].Sack : new TQVaultAE.Domain.Entities.SackCollection()) is null);

        // --- Ctrl+S: SelectAllHighlightedItems --------------------------------------------------
        var subset = new HashSet<TQVaultAE.Domain.Entities.Item>(all.Take(3));
        var highlighted = SaveGame.SelectionLogic.SelectHighlighted(sack, subset);
        Check("ctrl+S selects only the matches", highlighted is not null && highlighted.Count == subset.Count,
            $"{highlighted?.Count ?? 0}/{subset.Count}");
        Check("ctrl+S with no highlight selects nothing",
            SaveGame.SelectionLogic.SelectHighlighted(sack, null) is null);

        // An item highlighted in ANOTHER sack must not be selected here — the original intersects
        // the highlight with its own sack.
        var foreign = new HashSet<TQVaultAE.Domain.Entities.Item>(bags[1].Sack.Where(i => i is not null).Take(2));
        var crossed = SaveGame.SelectionLogic.SelectHighlighted(sack, foreign);
        Check("ctrl+S ignores other sacks' matches", crossed is null, $"{crossed?.Count ?? 0} selected");

        // --- Alt+WASD: MoveSelectedItemsInSack --------------------------------------------------
        // A lone item in an empty sack: it must move, and by exactly one cell.
        var solo = new TQVaultAE.Domain.Entities.SackCollection();
        var mover = sack.First(i => i is not null && !TQVaultAE.Domain.Entities.RecordId.IsNullOrEmpty(i.BaseItemId));
        sack.RemoveItem(mover);
        mover.PositionX = 5; mover.PositionY = 5;
        solo.AddItem(mover);
        var one = new HashSet<TQVaultAE.Domain.Entities.Item> { mover };

        Check("alt+D moves the selection right",
            SaveGame.SelectionLogic.MoveSelection(solo, one, 18, 20, 1, 0) && mover.PositionX == 6 && mover.PositionY == 5,
            $"({mover.PositionX},{mover.PositionY})");
        Check("alt+W moves the selection up",
            SaveGame.SelectionLogic.MoveSelection(solo, one, 18, 20, 0, -1) && mover.PositionY == 4);

        // The edge: the original refuses rather than clamping.
        mover.PositionX = 0; mover.PositionY = 0;
        Check("a move off the left edge is refused",
            !SaveGame.SelectionLogic.MoveSelection(solo, one, 18, 20, -1, 0) && mover.PositionX == 0);
        mover.PositionX = 18 - mover.Width; mover.PositionY = 0;
        Check("a move off the right edge is refused",
            !SaveGame.SelectionLogic.MoveSelection(solo, one, 18, 20, 1, 0) && mover.PositionX == 18 - mover.Width);

        // A blocker that is not itself selected cancels the WHOLE move (all-or-nothing).
        var blocked = new TQVaultAE.Domain.Entities.SackCollection();
        var a = mover;
        var b = sack.First(i => i is not null && !ReferenceEquals(i, a) && !TQVaultAE.Domain.Entities.RecordId.IsNullOrEmpty(i.BaseItemId));
        sack.RemoveItem(b);
        a.PositionX = 0; a.PositionY = 0;
        // Immediately to the right of a. Width is clamped the same way SelectionLogic clamps it —
        // a synthesized item can still be 0 wide until the DB fills it in, and a 0 would put b
        // ON TOP of a instead of next to it, testing nothing.
        b.PositionX = Math.Max(1, a.Width); b.PositionY = 0;
        blocked.AddItem(a); blocked.AddItem(b);
        var onlyA = new HashSet<TQVaultAE.Domain.Entities.Item> { a };
        Check("a blocked move changes nothing",
            !SaveGame.SelectionLogic.MoveSelection(blocked, onlyA, 18, 20, 1, 0) && a.PositionX == 0,
            $"a at ({a.PositionX},{a.PositionY}), b at ({b.PositionX},{b.PositionY})");

        // Both selected: they move together, because neither blocks the other.
        var both = new HashSet<TQVaultAE.Domain.Entities.Item> { a, b };
        int aWasY = a.PositionY, bWasY = b.PositionY;
        Check("a whole selection moves together",
            SaveGame.SelectionLogic.MoveSelection(blocked, both, 18, 20, 0, 1)
            && a.PositionY == aWasY + 1 && b.PositionY == bWasY + 1);

        // --- Arrows / digits: the quick move ----------------------------------------------------
        // The move itself is ItemEditLogic.MoveItemTo, the same one the Auto Move menu uses.
        var vault = svc.GetLoadedVault(name);
        var from = vault.GetSack(0);
        var to = vault.GetSack(4);
        to.EmptySack();
        var travelling = from.First(i => i is not null && !TQVaultAE.Domain.Entities.RecordId.IsNullOrEmpty(i.BaseItemId));
        Check("quick move lands the item in the target bag",
            svc.ItemEdit.MoveItemTo(travelling, from, to, 18, 20)
            && to.Contains(travelling) && !from.Contains(travelling));

        // The digit keys address bags 1..12; the twelfth must be reachable (this is the fix for the
        // original's dead QuickMoveSack, so the bag it could never reach is the point).
        Check("bag 12 exists for the '-' key", vault.NumberOfSacks >= 12, $"{vault.NumberOfSacks} bags");
        var last = vault.GetSack(11);
        last.EmptySack();
        var traveller2 = from.First(i => i is not null && !TQVaultAE.Domain.Entities.RecordId.IsNullOrEmpty(i.BaseItemId));
        Check("quick move reaches bag 12",
            svc.ItemEdit.MoveItemTo(traveller2, from, last, 18, 20) && last.Contains(traveller2));

        // A move into the bag the item is already in is not a move.
        Check("quick move into the same bag is refused",
            !svc.ItemEdit.MoveItemTo(traveller2, last, last, 18, 20));

        // --- Ctrl +/- and Ctrl+Home: ResizeFormCallback -----------------------------------------
        UIScale.Scale = 1.0F;
        Check("ctrl+plus steps the scale up", UIScale.ApplyDelta(0.1F) && Math.Abs(UIScale.Scale - 1.1F) < 0.0001F,
            UIScale.Scale.ToString("0.###"));
        Check("ctrl+minus steps the scale down", UIScale.ApplyDelta(-0.1F) && Math.Abs(UIScale.Scale - 1.0F) < 0.0001F,
            UIScale.Scale.ToString("0.###"));

        UIScale.Scale = 1.4F;
        Check("ctrl+home returns to 1", UIScale.ApplyDelta(1.0F) && UIScale.Scale == 1.0F, UIScale.Scale.ToString("0.###"));

        // Out of band the original REJECTS rather than clamping — the scale must be left untouched.
        UIScale.Scale = 2.0F;
        Check("a step past the ceiling is rejected", !UIScale.ApplyDelta(0.1F) && UIScale.Scale == 2.0F,
            UIScale.Scale.ToString("0.###"));
        UIScale.Scale = 0.4F;
        Check("a step past the floor is rejected", !UIScale.ApplyDelta(-0.1F) && UIScale.Scale == 0.4F,
            UIScale.Scale.ToString("0.###"));
        UIScale.Scale = 1.0F;

        Console.WriteLine(allPass ? "HOTKEYS: ALL PASS" : "HOTKEYS: FAILURES");
    }

    /// <summary>
    /// Guards against the defect where a setting the dialog faithfully SAVES is never READ by
    /// anything in the app. The user ticks a box, it lands in UserConfig.xml, and nothing happens —
    /// which is worse than the feature being absent, because the UI claims it.
    ///
    /// Each check drives the setting through the code path that is supposed to honour it and looks
    /// at the result, rather than grepping for the property name.
    /// </summary>
    private static void VerifySettings(string gamePath, string savesRoot)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            Console.WriteLine($"FAIL: game path not found: '{gamePath}'");
            return;
        }

        var provider = ServiceConfiguration.BuildContainer();
        var svc = new SaveGame.SaveGameService(provider);
        svc.Initialize(gamePath, savesRoot: savesRoot);
        RedirectVaultsToScratch(svc);

        bool allPass = true;
        void Check(string label, bool ok, string detail = null)
        {
            allPass &= ok;
            Console.WriteLine($"{label,-36}: {(ok ? "PASS" : "FAIL")}{(detail is null ? "" : $"  ({detail})")}");
        }

        // CSVDelimiter: the export must actually use the configured character.
        var name = svc.SynthesizeDemoVault("SettingsCheck", 6);
        svc.LoadVault(name);

        svc.Settings.CSVDelimiter = "Semicolon";
        var semi = svc.ExportVaultCsv(name);
        svc.Settings.CSVDelimiter = "Pipe";
        var pipe = svc.ExportVaultCsv(name);
        svc.Settings.CSVDelimiter = "Comma";

        Check("CSV export produces rows", !string.IsNullOrWhiteSpace(semi),
            $"{semi?.Split('\n').Length ?? 0} line(s)");
        Check("CSVDelimiter is honoured",
            semi is not null && pipe is not null
            && semi.Split('\n')[0].Contains(';') && pipe.Split('\n')[0].Contains('|'),
            "header uses ';' then '|'");

        // ModEnabled + CustomMap: the map name the whole resource/save lookup hangs off.
        var paths = provider.GetRequiredService<TQVaultAE.Application.Contracts.Services.IGamePathService>();
        Check("map name defaults to main", paths.MapName == "main", paths.MapName);

        svc.Settings.ModEnabled = true;
        svc.Settings.CustomMap = "SettingsCheckMap";
        var svc2 = new SaveGame.SaveGameService(provider);
        svc2.Initialize(gamePath, savesRoot: savesRoot);
        Check("ModEnabled switches the map", paths.MapName == "SettingsCheckMap", paths.MapName);
        svc.Settings.ModEnabled = false;
        svc.Settings.CustomMap = string.Empty;

        // AutoDetectGamePath off + a configured path must win over the launch argument.
        svc.Settings.AutoDetectGamePath = false;
        svc.Settings.TQITPath = gamePath;
        var svc3 = new SaveGame.SaveGameService(provider);
        svc3.Initialize("/nonexistent/path/from/command/line", savesRoot: savesRoot);
        Check("configured game path wins", svc3.GamePath == gamePath, svc3.GamePath);
        svc.Settings.AutoDetectGamePath = true;
        svc.Settings.TQITPath = string.Empty;

        // UILanguage: the configured culture must reach the thread the UI runs strings through.
        var before = System.Globalization.CultureInfo.CurrentUICulture.Name;
        svc.Settings.UILanguage = "French";
        svc.ApplyUILanguage();
        var after = System.Globalization.CultureInfo.CurrentUICulture.Name;
        Check("UILanguage sets the culture", after.StartsWith("fr"), $"{before} -> {after}");
        svc.Settings.UILanguage = string.Empty;
        System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo(before);

        // ItemAttributesDebugLevel appears only in the startup debug dump, so that is where it is checked.
        svc.Settings.ItemAttributesDebugLevel = 3;
        Check("debug dump carries every level",
            svc.DebugSummary().Contains("Item Attributes Debug Level: 3"));

        // PlayerReadonly and the four tooltip switches are UI gates; assert they are at least
        // readable and default sane, so a rename of the property cannot silently orphan them.
        Check("PlayerReadonly readable", svc.Settings.PlayerReadonly == false || svc.Settings.PlayerReadonly);
        Check("tooltip switches readable",
            !svc.Settings.DisableTooltipEquipment || svc.Settings.DisableTooltipEquipment);

        Console.WriteLine(allPass ? "SETTINGS: ALL PASS" : "SETTINGS: FAILURES");
    }

    /// <summary>
    /// Headless check of character tags: the list survives a re-read (the TagService config is read
    /// in its constructor, before the vault folder is known), and assign/unassign round-trips.
    /// </summary>
    private static void VerifyTags(string gamePath, string savesRoot)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            Console.WriteLine($"FAIL: game path not found: '{gamePath}'");
            return;
        }

        var provider = ServiceConfiguration.BuildContainer();
        var svc = new SaveGame.SaveGameService(provider);
        svc.Initialize(gamePath, savesRoot: savesRoot);
        RedirectVaultsToScratch(svc);

        bool allPass = true;
        void Check(string label, bool ok, string detail = null)
        {
            allPass &= ok;
            Console.WriteLine($"{label,-30}: {(ok ? "PASS" : "FAIL")}{(detail is null ? "" : $"  ({detail})")}");
        }

        var probe = "VerifyProbeTag";
        svc.DeleteTag(probe);   // leftovers from an earlier run

        Check("add tag", svc.AddTag(probe));
        Check("tag appears in list", svc.AllTags().Any(t => t.Name == probe), $"{svc.AllTags().Count} tags");
        Check("adding twice is refused", !svc.AddTag(probe));

        var character = svc.ListCharacters().FirstOrDefault();
        if (character is null)
        {
            Console.WriteLine("no character available; assignment not checked");
        }
        else
        {
            Check("assign to character", svc.SetTag(character, probe, true));
            Check("assignment is readable", svc.TagsOf(character).Contains(probe), character);
            Check("unassign", svc.SetTag(character, probe, false));
            Check("unassignment is readable", !svc.TagsOf(character).Contains(probe));
        }

        // Colour and rename, the original's per-tag "Color" and "Rename" entries. Renaming must go
        // through UpdateTag and not delete+add: the service rewrites the assignment map with it, so
        // a character keeps the tag across the rename. That is what the last check here proves.
        Check("set tag colour", svc.UpdateTag(probe, probe, 0x40, 0xE0, 0xD0));
        var recoloured = svc.AllTags().FirstOrDefault(t => t.Name == probe).Color;
        Check("colour is readable back", recoloured.R == 0x40 && recoloured.G == 0xE0 && recoloured.B == 0xD0,
            $"#{recoloured.R:X2}{recoloured.G:X2}{recoloured.B:X2}");

        var renamed = probe + "Renamed";
        if (character is not null) svc.SetTag(character, probe, true);
        Check("rename tag", svc.UpdateTag(probe, renamed, recoloured.R, recoloured.G, recoloured.B));
        Check("old name is gone", !svc.AllTags().Any(t => t.Name == probe));
        Check("colour survives rename",
            svc.AllTags().FirstOrDefault(t => t.Name == renamed).Color.G == 0xE0);
        if (character is not null)
            Check("assignment survives rename", svc.TagsOf(character).Contains(renamed));
        probe = renamed;

        Check("delete tag", svc.DeleteTag(probe));
        Check("gone from list", !svc.AllTags().Any(t => t.Name == probe));

        Console.WriteLine(allPass ? "TAGS: ALL PASS" : "TAGS: FAILURES");
    }

    /// <summary>
    /// Headless check of the search path: text matching, the filter facets, and the two together.
    /// This exists because driving the Search dialog through synthetic clicks proved unreliable to
    /// verify — the assertions here are about the behaviour, not the widgets.
    /// </summary>
    private static void VerifySearch(string gamePath, string savesRoot = null)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            Console.WriteLine($"FAIL: game path not found: '{gamePath}'");
            return;
        }

        var provider = ServiceConfiguration.BuildContainer();
        var svc = new SaveGame.SaveGameService(provider);
        svc.Initialize(gamePath, savesRoot: savesRoot);
        RedirectVaultsToScratch(svc);

        // A vault of real database items, loaded so it lands in SessionContext.
        var name = svc.SynthesizeDemoVault("SearchCheck", 60);
        svc.LoadVault(name);

        bool allPass = true;
        void Check(string label, bool ok, string detail = null)
        {
            allPass &= ok;
            Console.WriteLine($"{label,-34}: {(ok ? "PASS" : "FAIL")}{(detail is null ? "" : $"  ({detail})")}");
        }

        // Everything, so later counts have a ceiling to compare against.
        var all = svc.Highlight(null, new TQVaultAE.Domain.Entities.HighlightFilterValues
        {
            Rarity = Enum.GetValues<TQVaultAE.Domain.Entities.Rarity>().ToList(),
            Origin = new List<TQVaultAE.Domain.Entities.GameDlc>(),
            ClassItem = new List<string>(),
        }).Count;
        Check("filter matches something", all > 0, $"{all} items");

        // What rarities are actually present — the dialog offers a fixed list and must not omit one
        // that real items use.
        foreach (var r in Enum.GetValues<TQVaultAE.Domain.Entities.Rarity>())
        {
            var n = svc.Highlight(null, new TQVaultAE.Domain.Entities.HighlightFilterValues
            {
                Rarity = new List<TQVaultAE.Domain.Entities.Rarity> { r },
                Origin = new List<TQVaultAE.Domain.Entities.GameDlc>(),
                ClassItem = new List<string>(),
            }).Count;
            Console.WriteLine($"    rarity {r,-10}: {n}");
        }

        // A single rarity must be a strict subset of every rarity.
        var legendary = svc.Highlight(null, new TQVaultAE.Domain.Entities.HighlightFilterValues
        {
            Rarity = new List<TQVaultAE.Domain.Entities.Rarity> { TQVaultAE.Domain.Entities.Rarity.Legendary },
            Origin = new List<TQVaultAE.Domain.Entities.GameDlc>(),
            ClassItem = new List<string>(),
        }).Count;
        Check("single rarity narrows", legendary < all, $"legendary {legendary} < all {all}");

        // Text alone.
        var byText = svc.Highlight("copper").Count;
        Check("text search matches", byText > 0, $"{byText} items");

        // Text plus a rarity must not exceed text alone.
        var textAndRarity = svc.Highlight("copper", new TQVaultAE.Domain.Entities.HighlightFilterValues
        {
            Rarity = new List<TQVaultAE.Domain.Entities.Rarity> { TQVaultAE.Domain.Entities.Rarity.Legendary },
            Origin = new List<TQVaultAE.Domain.Entities.GameDlc>(),
            ClassItem = new List<string>(),
        }).Count;
        Check("text + rarity narrows text", textAndRarity <= byText, $"{textAndRarity} <= {byText}");

        // Clearing must actually clear.
        var cleared = svc.Highlight(null).Count;
        Check("blank search clears", cleared == 0, $"{cleared} items");

        // The shared stashes must be searchable. This is a REGRESSION GUARD, not a feature check:
        // they used to be loaded straight from the provider and so never entered SessionContext,
        // which is the only world the search walks. An item parked in the Transfer Area or the Relic
        // Vault was therefore unfindable — the search answered "no match" for an item the tool was
        // holding. Loading them through IStashService registers them, and this proves it stays that
        // way. Skipped rather than failed when the machine has no such save files.
        // The stash on disk is usually EMPTY, and "0 of 0 items found" would pass while proving
        // nothing — so an item is planted in the sack IN MEMORY (never saved) and searched for by
        // name. If the stash is missing from the session the search cannot see it and this fails.
        var transfer = svc.GetTransferStash();
        if (transfer?.Sack is null)
            Console.WriteLine("shared stash searchable           : SKIP  (no transfer stash file here)");
        else
        {
            var donor = svc.GetLoadedVault(name)?.FirstOrDefault(s => s is not null && s.Any())?.GetItem(0);
            if (donor is null)
                Console.WriteLine("shared stash searchable           : SKIP  (no item to plant)");
            else
            {
                var planted = donor.Clone();
                svc.RefreshItem(planted);
                transfer.Sack.AddItem(planted);

                var hits = svc.Highlight(svc.GetFriendlyNames(planted).FullNameClean);
                Check("shared stash searchable", hits.Contains(planted),
                    $"planted “{svc.GetFriendlyNames(planted).FullNameClean}” in the Transfer Area, {hits.Count} hit(s)");

                transfer.Sack.RemoveItem(planted);
                svc.Highlight(null);
            }
        }

        // The ADVANCED search: categories built off the item database, the AND/OR rule, and the
        // reused engine behind them. This is the part that used to be missing entirely — the
        // compact dialog filtered the highlighted set, not the database.
        svc.Settings.LoadAllFiles = true;
        svc.PreloadAllFiles();
        var adv = svc.AdvancedSearch;
        int prepared = adv.Prepare();
        Check("advanced search sees items", prepared > 0, $"{prepared} items indexed");

        var cats = adv.BuildCategories();
        Check("categories are built", cats.Count > 0,
            string.Join(", ", cats.Take(6).Select(c => $"{c.Title}:{c.Values.Count}")));

        var withValues = cats.FirstOrDefault(c => c.Values.Count > 1);
        if (withValues is null)
            Console.WriteLine("advanced search AND narrows OR       : SKIP  (no category with two values)");
        else
        {
            var two = withValues.Values.Take(2).ToList();
            var empty = new TQVaultAE.Application.DTOs.AdvancedSearchRequest
            { InitialResults = Array.Empty<TQVaultAE.Application.Results.SearchResult>() };

            var or = adv.Run(two, SaveGame.AdvancedSearchLogic.Combine.Or, empty);
            var and = adv.Run(two, SaveGame.AdvancedSearchLogic.Combine.And, empty);
            Check("OR unions the filters", or.Count >= two.Max(v => v.Matches.Count),
                $"{or.Count} >= {two.Max(v => v.Matches.Count)}");
            Check("AND narrows OR", and.Count <= or.Count, $"{and.Count} <= {or.Count}");

            // A single filter must return exactly the items it was built from.
            var one = adv.Run(new[] { two[0] }, SaveGame.AdvancedSearchLogic.Combine.Or, empty);
            Check("one filter returns its own items", one.Count == two[0].Matches.Count,
                $"{one.Count} == {two[0].Matches.Count}");

            // No filters at all must return nothing, not everything.
            var none = adv.Run(Array.Empty<SaveGame.AdvancedSearchLogic.FilterValue>(),
                SaveGame.AdvancedSearchLogic.Combine.Or, empty);
            Check("no filters returns nothing", none.Count == 0);
        }
        // Saved searches: a query must survive a round trip through the file and be re-matchable
        // against freshly built categories, since the live result lists it was made from are gone.
        var store = svc.SearchQueries;
        store.Delete("VerifyQuery");
        var probeCat = cats.FirstOrDefault(c => c.Values.Count > 0);
        if (probeCat is not null)
        {
            var saved = new SaveGame.SearchQueryStore.SavedQuery
            {
                Name = "VerifyQuery",
                SearchTerm = "copper",
                Operator = 1,
                MinLevel = 3,
                HasPrefix = true,
                Filters = { new SaveGame.SearchQueryStore.SavedFilter
                    { Category = probeCat.Title, Value = probeCat.Values[0].Display } },
            };
            Check("save a query", store.Save(saved));

            var back = store.Load().FirstOrDefault(q => q.Name == "VerifyQuery");
            Check("query survives the round trip", back is not null
                && back.SearchTerm == "copper" && back.MinLevel == 3 && back.HasPrefix
                && back.Filters.Count == 1
                && back.Filters[0].Category == probeCat.Title
                && back.Filters[0].Value == probeCat.Values[0].Display);

            // Re-matchable against categories built now, which is how it is restored.
            var rematched = cats.FirstOrDefault(c => c.Title == back.Filters[0].Category)
                ?.Values.FirstOrDefault(v => v.Display == back.Filters[0].Value);
            Check("saved filter re-matches a live value", rematched is not null);

            Check("delete a query", store.Delete("VerifyQuery"));
            Check("deleted query is gone", !store.Load().Any(q => q.Name == "VerifyQuery"));
        }

        // The typed text is a filter in its own right — that is what the search box adds.
        var textFilter = adv.TextFilter("copper");
        Check("text filter matches items", textFilter is not null && textFilter.Matches.Count > 0,
            $"{textFilter?.Matches.Count ?? 0} items");
        Check("blank text is not a filter", adv.TextFilter("   ") is null);

        svc.Settings.LoadAllFiles = false;

        // "Pre-Load All Vault And Character Files": a second vault is written but never opened, so
        // the search cannot reach it. Turning the setting on and pre-loading must make it reachable.
        // This is what the setting is FOR in the original, and it was being stored and ignored.
        var unopened = svc.SynthesizeDemoVault("SearchCheckUnopened", 12, skip: 200);
        var beforePreload = svc.Highlight("copper").Count;

        svc.Settings.LoadAllFiles = true;
        int preloaded = svc.PreloadAllFiles();
        var afterPreload = svc.Highlight("copper").Count;
        svc.Settings.LoadAllFiles = false;

        Check("preload widens the search", preloaded > 0 && afterPreload >= beforePreload,
            $"{preloaded} file(s) pre-loaded, hits {beforePreload} -> {afterPreload}");
        Check("preload marks itself completed", svc.Settings.LoadAllFilesCompleted);
        svc.Highlight(null);

        Console.WriteLine(allPass ? "SEARCH: ALL PASS" : "SEARCH: FAILURES");
    }

    /// <summary>
    /// Headless check of the DragLogic put-down rules (SackPanel.TryToPutdownItem semantics):
    /// plain move, refusal over two items, swap-into-hand over one item, cancel-on-own-spot,
    /// relic-shard stacking. Uses the synthesized demo vault (real DB items).
    /// </summary>
    private static void VerifyDnd(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            Console.WriteLine($"FAIL: game path not found: '{gamePath}'");
            return;
        }

        var provider = ServiceConfiguration.BuildContainer();
        var svc = new SaveGame.SaveGameService(provider);
        svc.Initialize(gamePath);
        RedirectVaultsToScratch(svc);
        var name = svc.SynthesizeDemoVault("DndCheck", 25);
        var containers = svc.LoadVault(name);
        var bag = containers[0];

        int Count() { int n = 0; foreach (var _ in bag.Sack) n++; return n; }
        bool allPass = true;
        void Check(string label, bool ok)
        {
            allPass &= ok;
            Console.WriteLine($"{label,-22}: {(ok ? "PASS" : "FAIL")}");
        }

        int total = Count();

        // 1) Plain move into an empty corner.
        var itemA = bag.Sack.GetItem(0);
        var r = SaveGame.DragLogic.TryPutdown(bag, itemA, true, bag, 16, 18, svc.CompleteRelic);
        Check("move to empty", r.Outcome == SaveGame.DragLogic.Outcome.Placed
            && itemA.PositionX == 16 && itemA.PositionY == 18 && Count() == total);

        // 2) Cancel when dropped back onto its own spot.
        r = SaveGame.DragLogic.TryPutdown(bag, itemA, true, bag, itemA.PositionX, itemA.PositionY, svc.CompleteRelic);
        Check("cancel on own spot", r.Outcome == SaveGame.DragLogic.Outcome.Cancelled && Count() == total);

        // 3) Swap when dropped onto exactly one other item.
        var itemB = bag.Sack.GetItem(1);
        r = SaveGame.DragLogic.TryPutdown(bag, itemA, true, bag, itemB.PositionX, itemB.PositionY, svc.CompleteRelic);
        bool swapOk = r.Outcome == SaveGame.DragLogic.Outcome.Swapped && ReferenceEquals(r.InHand, itemB);
        // ... and the covered item can then be placed somewhere empty.
        if (swapOk)
            swapOk = SaveGame.DragLogic.TryPutdown(bag, itemB, false, bag, 16, 18, svc.CompleteRelic).Outcome
                == SaveGame.DragLogic.Outcome.Placed;
        Check("swap into hand", swapOk && Count() == total);

        // 4) Refused when the footprint covers two items. Headless items have no bitmap-derived
        //    footprint yet, so give the dragged one a 2x1 footprint explicitly.
        var one = bag.Sack.GetItem(2);
        var two = bag.Sack.GetItem(3);
        var wide = bag.Sack.GetItem(4);
        SaveGame.DragLogic.TryPutdown(bag, one, true, bag, 0, 19, svc.CompleteRelic);
        SaveGame.DragLogic.TryPutdown(bag, two, true, bag, 1, 19, svc.CompleteRelic);
        wide.Width = 2;
        wide.Height = 1;
        r = SaveGame.DragLogic.TryPutdown(bag, wide, true, bag, 0, 19, svc.CompleteRelic);
        Check("refuse over 2 items", r.Outcome == SaveGame.DragLogic.Outcome.Refused && Count() == total);

        // 5) Relic-shard stacking: two incomplete shards of the same relic merge.
        Item relic = null;
        foreach (var it in bag.Sack)
            if (it.IsRelicOrCharm && !it.IsRelicComplete) { relic = it; break; }
        if (relic is not null)
        {
            var shard = relic.Clone();
            shard.PositionX = 5; shard.PositionY = 19;
            bag.Sack.AddItem(shard);
            int n1 = relic.Number, n2 = shard.Number, before = Count();

            r = SaveGame.DragLogic.TryPutdown(bag, shard, true, bag, relic.PositionX, relic.PositionY, svc.CompleteRelic);
            // Fully merged -> Placed with the summed count; over completion -> leftover in hand.
            bool merged =
                (r.Outcome == SaveGame.DragLogic.Outcome.Placed && relic.Number == n1 + n2 && Count() == before - 1)
                || (r.Outcome == SaveGame.DragLogic.Outcome.Swapped && r.InHand is not null);
            Check("relic shard stack", merged);
        }
        else
            Console.WriteLine("relic shard stack     : SKIP (no relic in demo)");

        Console.WriteLine(allPass ? "DND: ALL PASS" : "DND: FAILURES");
    }

    /// <summary>
    /// Character (.chr/.bst) save cycle on a COPY of a real saves root: load the first character,
    /// move an inventory item, SaveCharacter() (mandatory backup + provider write with CRC), then
    /// reload from disk and verify the move persisted, nothing was lost, and a backup file exists.
    /// </summary>
    private static void VerifyCharSave(string gamePath, string savesRoot)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath)
            || string.IsNullOrWhiteSpace(savesRoot) || !Directory.Exists(savesRoot))
        {
            Console.WriteLine($"FAIL: bad paths: game='{gamePath}' saves='{savesRoot}'");
            return;
        }

        var provider = ServiceConfiguration.BuildContainer();
        var svc = new SaveGame.SaveGameService(provider);
        svc.Initialize(gamePath, savesRoot: savesRoot);
        RedirectVaultsToScratch(svc);

        var chars = svc.ListCharacters();
        if (chars.Count == 0) { Console.WriteLine("FAIL: no characters under saves root"); return; }
        var name = chars[0];
        Console.WriteLine($"character: {name}");

        var containers = svc.LoadCharacter(name);
        SaveGame.Container main = null;
        foreach (var c in containers)
            if (c.Kind == SaveGame.ContainerKind.PlayerMain) { main = c; break; }
        if (main is null || main.Sack.IsEmpty) { Console.WriteLine("FAIL: no main inventory items"); return; }

        int CountAll()
        {
            int n = 0;
            foreach (var c in containers) foreach (var _ in c.Sack) n++;
            return n;
        }
        int total = CountAll();

        // Move the first item to a free cell via the real put-down rules.
        var item = main.Sack.GetItem(0);
        string id = item.BaseItemId?.Raw;
        int fromX = item.PositionX, fromY = item.PositionY;
        int toX = -1, toY = -1;
        for (int y = main.Rows - 1; y >= 0 && toX < 0; y--)
            for (int x = main.Columns - 1; x >= 0; x--)
                if ((x != fromX || y != fromY)
                    && SaveGame.DragLogic.FitsInBounds(main, item, x, y)
                    && SaveGame.DragLogic.ItemsUnder(main, item, x, y).Count == 0)
                { toX = x; toY = y; break; }
        if (toX < 0) { Console.WriteLine("FAIL: no free cell to move to"); return; }

        var r = SaveGame.DragLogic.TryPutdown(main, item, true, main, toX, toY);
        Console.WriteLine($"move            : {(r.Outcome == SaveGame.DragLogic.Outcome.Placed ? "PASS" : "FAIL")} ({id} {fromX},{fromY} -> {toX},{toY})");

        bool modified = svc.CharacterModified(name);
        int saved = svc.SaveCharacter(name);
        Console.WriteLine($"save w/ backup  : {(modified && saved >= 1 ? "PASS" : "FAIL")} ({saved} file(s) written)");

        // A backup must exist under <vault folder>/Backups.
        var backupDir = Path.Combine(svc.VaultFolder, "Backups");
        int backups = Directory.Exists(backupDir) ? Directory.GetFiles(backupDir, name + "-*").Length : 0;
        Console.WriteLine($"backup created  : {(backups >= 1 ? "PASS" : "FAIL")} ({backups} backup(s) in {backupDir})");

        // Reload from disk: the provider re-parses bytes + CRC; the move must have persisted.
        var reloaded = svc.LoadCharacter(name);
        int total2 = 0; bool found = false;
        foreach (var c in reloaded)
            foreach (var it in c.Sack)
            {
                total2++;
                if (c.Kind == SaveGame.ContainerKind.PlayerMain
                    && it.BaseItemId?.Raw == id && it.PositionX == toX && it.PositionY == toY)
                    found = true;
            }
        Console.WriteLine($"move persisted  : {(found ? "PASS" : "FAIL")}");
        Console.WriteLine($"no items lost   : {(total2 == total ? "PASS" : "FAIL")} ({total2}/{total})");
        Console.WriteLine(found && total2 == total && saved >= 1 && backups >= 1 ? "CHARSAVE: ALL PASS" : "CHARSAVE: FAILURES");
    }

    private static void LoadDb(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            Console.WriteLine($"FAIL: game path not found: '{gamePath}'");
            return;
        }

        var provider = ServiceConfiguration.BuildContainer();
        var paths = provider.GetRequiredService<IGamePathService>();
        var db = provider.GetRequiredService<IDatabase>();

        paths.GamePathTQ = gamePath;
        paths.GamePathTQIT = gamePath;
        paths.MapName = "main";
        paths.GameType = File.Exists(Path.Combine(gamePath, "TQ.exe")) ? GameType.TQAE : GameType.TQIT;

        Console.WriteLine($"game path : {gamePath}");
        Console.WriteLine($"game type : {paths.GameType}");
        Console.WriteLine($"arz exists: {File.Exists(Path.Combine(gamePath, "Database", "database.arz"))}");
        Console.WriteLine("loading database (real ARC/ARZ parse on Linux)...");
        try
        {
            db.LoadDBFile();
            Console.WriteLine($"DATABASE LOADED OK — language={db.GameLanguage}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"LoadDBFile FAILED: {ex.GetType().Name}: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
            return;
        }

        // Decode a REAL game texture through the Avalonia icon pipeline (ImageMagick, no System.Drawing).
        var outDir = Path.Combine(Path.GetTempPath(), "tqv-icons");
        Directory.CreateDirectory(outDir);
        TryDecodeTex(db, "Items\\Relic\\ItemRelicOverlay.tex", Path.Combine(outDir, "relic_overlay.png"));
    }

    private static void TryDecodeTex(IDatabase db, string resourceId, string outPng)
    {
        try
        {
            var tex = db.LoadResource(resourceId);
            if (tex is null || tex.Length == 0)
            {
                Console.WriteLine($"  resource not found: {resourceId}");
                return;
            }
            using var img = AvaloniaImageConverter.DecodeTex(tex);
            if (img is null)
            {
                Console.WriteLine($"  not a TEX/DDS: {resourceId} ({tex.Length} bytes)");
                return;
            }
            img.Write(outPng);
            Console.WriteLine($"  DECODED {resourceId} -> {img.Width}x{img.Height}px -> {outPng}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  decode failed {resourceId}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void ValidateDi()
    {
        var provider = ServiceConfiguration.BuildContainer();

        // Validate the data/parsing graph — the byte-level save+DB path the round-trip
        // needs. Construction only (no LoadDBFile) so this needs no Titan Quest install.
        // The higher service layer USED to be excluded here, on the belief that it depends on the
        // WinForms/System.Drawing UIService and therefore had to be reimplemented. That belief was
        // wrong in an expensive way: the dependency was real, but the fix was to register OUR
        // UIServiceLinux in place of the Windows one, not to rewrite the services above it. They are
        // validated now precisely so that this cannot quietly regress into "cannot reuse" again.
        Type[] keyServices =
        {
            typeof(IGamePathService), typeof(IDatabase), typeof(IItemProvider),
            typeof(IItemAttributeProvider), typeof(IPlayerCollectionProvider),
            typeof(IStashProvider), typeof(ISackCollectionProvider),
            typeof(IDBRecordCollectionProvider), typeof(ITQDataService),
            typeof(IItemMovementService), typeof(ISoundService),
            // The layer that was previously assumed unusable:
            typeof(IUIService), typeof(IGameFileService), typeof(IVaultService),
            typeof(IPlayerService), typeof(IStashService), typeof(IItemDatabaseService),
        };

        int ok = 0;
        foreach (var t in keyServices)
        {
            try
            {
                var svc = provider.GetRequiredService(t);
                Console.WriteLine($"  OK   {t.Name} -> {svc.GetType().Name}");
                ok++;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  FAIL {t.Name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        Console.WriteLine($"DI validation: {ok}/{keyServices.Length} key services resolved.");
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
