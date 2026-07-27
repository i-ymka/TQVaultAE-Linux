using TQVaultAE.Avalonia.Scaling;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TQVaultAE.Avalonia.Controls;
using TQVaultAE.Avalonia.Rendering;

namespace TQVaultAE.Avalonia;

/// <summary>
/// Base chrome for the original's dialogs (VaultForm with DrawCustomBorder): borderless fixed-size
/// window, #2E291F body, decorative Border* frame with the centered title text, close button at the
/// top-right, drag-to-move by the top strip. Subclasses put their content into <see cref="Body"/>.
/// </summary>
public class DialogWindow : Window
{
	protected readonly Canvas Body;

	public DialogWindow(string title, double width, double height)
	{
		Title = title;
		// Designer size times the current scale, like the main window — the original's dialogs are
		// AutoScaleMode.Dpi and go through the same ScaleControl path, so they must not stay fixed
		// while the main window scales.
		Width = UIScale.ScaleValue(width);
		Height = UIScale.ScaleValue(height);
		CanResize = false;
		WindowDecorations = global::Avalonia.Controls.WindowDecorations.None;
		WindowStartupLocation = WindowStartupLocation.CenterOwner;
		Background = new SolidColorBrush(Color.FromRgb(46, 41, 31));
		FontFamily = UiAssets.AlbertusMTLight;

		Body = new Canvas { Width = width, Height = height };

		// Close button: 26x26 at Right-(26+4), y=0 (VaultForm window buttons) — hosted on its own
		// Canvas layer so the attached position applies and it sits ABOVE the frame.
		var close = new SkinButton(UiAssets.Img("ButtonCloseUp.png"), UiAssets.Img("ButtonCloseOver.png"), UiAssets.Img("ButtonCloseDown.png"))
		{ Width = 26, Height = 26 };
		close.Click += (_, _) => Close();
		var chromeLayer = new Canvas { Width = width, Height = height };
		Canvas.SetLeft(close, width - 30);
		Canvas.SetTop(close, 0);
		chromeLayer.Children.Add(close);

		var frame = new WindowFrame { Width = width, Height = height, Title = title };

		var root = new Panel();
		root.Children.Add(Body);
		root.Children.Add(frame);
		root.Children.Add(chromeLayer);

		// Same single scaling seam as MainWindow: everything above is authored in the dialog's
		// Designer coordinates and scaled once here.
		Content = new LayoutTransformControl
		{
			LayoutTransform = new ScaleTransform(UIScale.Scale, UIScale.Scale),
			Child = root,
		};

		// Drag the window by its top strip (design coordinates — root is inside the transform).
		root.PointerPressed += (_, e) =>
		{
			if (e.GetPosition(root).Y < 20 && e.GetCurrentPoint(root).Properties.IsLeftButtonPressed)
				BeginMoveDrag(e);
		};
	}
}
