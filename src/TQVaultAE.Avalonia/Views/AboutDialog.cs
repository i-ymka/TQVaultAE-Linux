using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;
using TQRes = TQVaultAE.Presentation.Resources;

namespace TQVaultAE.Avalonia;

/// <summary>
/// Port of the original AboutBox (589x460, AboutBox.Designer.cs): logo picture on the left
/// (181x410), product name / version / copyright labels (White, 11.25pt = 15px) and the read-only
/// credits box (#2E291F, 9.75pt = 13px, scrollable) on the right, OK button (MainButton skins,
/// 137x30) at the bottom right. Strings come from the original Presentation resources.
/// </summary>
public sealed class AboutDialog : DialogWindow
{
	private const double W = 589, H = 460;

	public AboutDialog() : base(BuildTitle(), W, H)
	{
		// tableLayoutPanel @(9,32); coordinates below are the Designer positions inside it.
		double ox = 9, oy = 32;

		var logo = UiAssets.Img("AboutLogo.jpg");
		if (logo is not null)
		{
			var pic = new Image { Source = logo, Width = 181, Height = 410, Stretch = Stretch.Uniform };
			Canvas.SetLeft(pic, ox + 3);
			Canvas.SetTop(pic, oy + 3);
			Body.Children.Add(pic);
		}

		void Label(string text, double y, double size = 15)
		{
			var tb = new TextBlock
			{
				Text = text,
				Foreground = Brushes.White,
				FontFamily = UiAssets.AlbertusMTLight,
				FontSize = size,
				Width = 372,
			};
			Canvas.SetLeft(tb, ox + 193);
			Canvas.SetTop(tb, oy + y);
			Body.Children.Add(tb);
		}

		Label(AssemblyProduct, 0);
		Label(string.Format(CultureInfo.CurrentCulture, TQRes.AboutVersion, AssemblyVersion), 41);
		Label(AssemblyCopyright, 82);
		// The Linux/Avalonia port credit, in the gap the original leaves between the copyright and
		// the credits box. Small, gold, so it reads as an addition to this build — not a rewrite of
		// the product line above, which stays "TQVaultAE".
		var portCredit = new TextBlock
		{
			Text = "Linux / Avalonia port by ymka",
			Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0xC3, 0x70)),   // TQVault gold
			FontFamily = UiAssets.AlbertusMTLight,
			FontSize = 12,
			Width = 372,
		};
		Canvas.SetLeft(portCredit, ox + 193);
		Canvas.SetTop(portCredit, oy + 103);
		Body.Children.Add(portCredit);

		var description = new TextBox
		{
			Text = TQRes.AboutDescription,
			IsReadOnly = true,
			AcceptsReturn = true,
			TextWrapping = TextWrapping.Wrap,
			Background = new SolidColorBrush(Color.FromRgb(46, 41, 31)),
			Foreground = Brushes.White,
			FontFamily = UiAssets.AlbertusMTLight,
			FontSize = 13,
			BorderThickness = new Thickness(0),
			CornerRadius = new CornerRadius(0),
			Width = 372,
			Height = 248,
		};
		// ScrollBars = Both in the original's Designer — the credits are longer than the box, and
		// without a scrollbar the overflow is simply clipped and unreachable.
		ScrollViewer.SetVerticalScrollBarVisibility(description, global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
		Canvas.SetLeft(description, ox + 193);
		Canvas.SetTop(description, oy + 121);
		Body.Children.Add(description);

		var ok = new SkinButton(
			UiAssets.Img("MainButtonUp.jpg"), UiAssets.Img("MainButtonOver.jpg"), UiAssets.Img("MainButtonDown.jpg"),
			TQRes.GlobalOK, fontSize: 16, font: UiAssets.AlbertusMTLight)
		{ Width = 137, Height = 30 };
		ok.Click += (_, _) => Close();
		Canvas.SetLeft(ok, ox + 428);
		Canvas.SetTop(ok, oy + 383);
		Body.Children.Add(ok);
	}

	// The original titles this with its AssemblyTitle, which is "TQVaultAE". The dll name would be the
	// assembly name "TQVaultAE.Avalonia" — but About describes the same PRODUCT, so it shows the
	// product's name, matching the original rather than the dll name. Reading the
	// assembly name here would put ".Avalonia" in the title and a wrong product line.
	private static string BuildTitle()
		=> string.Format(CultureInfo.CurrentCulture, TQRes.AboutText, "TQVaultAE");

	// The product name the original's About shows — "TQVaultAE". Not read from the assembly, whose
	// name is "TQVaultAE.Avalonia"; this window is about the product, the same product.
	private static string AssemblyProduct => "TQVaultAE";

	private static string AssemblyVersion
		=> Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0";

	private static string AssemblyCopyright
	{
		get
		{
			var attributes = Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyCopyrightAttribute), false);
			return attributes.Length > 0 && ((AssemblyCopyrightAttribute)attributes[0]).Copyright.Length > 0
				? ((AssemblyCopyrightAttribute)attributes[0]).Copyright
				: "Copyright (c) Brandon Wallace and Jesse Calhoun. All rights reserved.";
		}
	}
}
