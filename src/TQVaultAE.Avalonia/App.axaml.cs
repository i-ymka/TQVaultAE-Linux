using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace TQVaultAE.Avalonia;

// global:: qualifier: our namespace TQVaultAE.Avalonia sits next to the reused
// TQVaultAE.Application namespace, so a bare "Application" resolves to that
// namespace instead of Avalonia's Application base class (CS0118).
public partial class App : global::Avalonia.Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (Program.Save is not null)
            {
                // UserSettings.SkipTitle decides whether the splash appears at all — the original's
                // own condition (MainForm.Loading.cs:372). It goes up FIRST, then the database load
                // runs behind it, then the main window is built. That order is the point: the load
                // is what the splash exists to cover.
                var settings = Program.Save.Settings;

                if (settings.SkipTitle)
                {
                    // No splash: load and show, as before.
                    Program.PendingInitialize?.Invoke();
                    Program.PendingInitialize = null;
                    desktop.MainWindow = new MainWindow(Program.Save);
                }
                else
                {
                    // The splash goes up first and the database load runs OFF the UI thread behind
                    // it. Running the load on the UI thread instead leaves the splash a black
                    // rectangle for its whole life — it is created and mapped, but never gets the
                    // thread back to paint.
                    var splash = new SplashScreenWindow(settings.FadeOutInterval);
                    splash.SetMaximum(1);
                    desktop.MainWindow = splash;   // something must be the main window meanwhile
                    splash.Show();

                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try { Program.PendingInitialize?.Invoke(); }
                        finally { Program.PendingInitialize = null; }
                    })
                    .ContinueWith(_ => global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        splash.Report(null, 1);
                        var main = new MainWindow(Program.Save);
                        main.Splash = splash;
                        desktop.MainWindow = main;
                        main.Show();
                    }));
                }
            }
            else
                desktop.MainWindow = new MainWindow(null);
        }

        base.OnFrameworkInitializationCompleted();
    }
}