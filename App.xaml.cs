using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace ScrcpyWinUI;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    private Window? _window;
    private static TextOverlayWindow? _textOverlay;

    /// <summary>
    /// Initializes the singleton application object.  This is the first line of authored code
    /// executed, and as such is the logical equivalent of main() or WinMain().
    /// </summary>
    public App()
    {
        InitializeComponent();
    }

    /// <summary>Show the always-on-top text injection window, creating it once.</summary>
    public static void ShowTextOverlay(ScrcpyWinUI.Services.AdbService adb, string serial)
    {
        _textOverlay ??= new TextOverlayWindow();
        _textOverlay.Configure(adb, serial);
        _textOverlay.ShowAndFocus();
    }

    /// <summary>Hide the text overlay (called when leaving fullscreen).</summary>
    public static void HideTextOverlay() => _textOverlay?.HideWindow();

    /// <summary>Let the overlay ask the main window to leave fullscreen on F11.</summary>
    public static Action? ExitFullscreenRequested;

    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
