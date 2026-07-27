using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// The loading splash — port of SplashScreenForm. Its artwork (NewSplashScreen), its client size
/// 716x463 from the Designer, its strings, the game-skinned progress bar across the bottom, and the
/// fade-out on the way to the main window driven by <c>UserSettings.FadeOutInterval</c>.
///
/// <c>UserSettings.SkipTitle</c> decides whether it appears at all — both settings were unreadable
/// while there was no splash to read them.
///
/// It is borderless and does not take focus away from anything: it exists to say why the first few
/// seconds are spent, which on a cold start is reading the item database.
/// </summary>
public sealed class SplashScreenWindow : Window
{
	private const double W = 716, H = 463;

	private readonly VaultProgressBar _bar;
	private readonly TextBlock _status;
	private readonly double _fadeOutInterval;

	public SplashScreenWindow(double fadeOutInterval)
	{
		_fadeOutInterval = fadeOutInterval > 0 ? fadeOutInterval : 0.2;

		Title = TQRes.Form1Text;
		Width = W;
		Height = H;
		CanResize = false;
		ShowInTaskbar = false;
		WindowStartupLocation = WindowStartupLocation.CenterScreen;
		WindowDecorations = WindowDecorations.None;   // Avalonia 12 renamed SystemDecorations
		Background = Brushes.Black;

		var canvas = new Canvas { Width = W, Height = H };

		var art = UiAssets.Img("NewSplashScreen.png");
		if (art is not null)
			canvas.Children.Add(new Image
			{
				Source = art,
				Width = W,
				Height = H,
				Stretch = Stretch.Fill,
			});

		var tagline = new TextBlock
		{
			Text = TQRes.Form1Label3,
			Foreground = new SolidColorBrush(Color.FromRgb(0xDF, 0xBC, 0x61)),
			FontFamily = UiAssets.AlbertusMTLight,
			FontSize = 15,
			Width = W - 80,
			TextWrapping = TextWrapping.Wrap,
			TextAlignment = TextAlignment.Center,
		};
		Canvas.SetLeft(tagline, 40); Canvas.SetTop(tagline, H - 130);
		canvas.Children.Add(tagline);

		_status = new TextBlock
		{
			Text = TQRes.Form1LblPleaseWait,
			Foreground = Brushes.White,
			FontFamily = UiAssets.AlbertusMTLight,
			FontSize = 14,
			Width = W - 80,
			TextAlignment = TextAlignment.Center,
		};
		Canvas.SetLeft(_status, 40); Canvas.SetTop(_status, H - 62);
		canvas.Children.Add(_status);

		_bar = new VaultProgressBar { Width = W - 120, Height = 18 };
		Canvas.SetLeft(_bar, 60); Canvas.SetTop(_bar, H - 38);
		canvas.Children.Add(_bar);

		Content = canvas;
	}

	/// <summary>Where the bar tops out — the original sets it from the file count to be read.</summary>
	public void SetMaximum(int maximum) => _bar.Maximum = Math.Max(1, maximum);

	public void Report(string what, int value)
	{
		if (!string.IsNullOrWhiteSpace(what)) _status.Text = what;
		_bar.Value = value;
	}

	/// <summary>
	/// Fade out and close — the original steps Opacity down by FadeOutInterval on a timer rather
	/// than vanishing, so the main window does not appear to jump out of nowhere.
	/// </summary>
	public void FadeOutAndClose()
	{
		var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
		timer.Tick += (_, _) =>
		{
			Opacity -= _fadeOutInterval;
			if (Opacity <= 0)
			{
				timer.Stop();
				Close();
			}
		};
		timer.Start();
	}
}
