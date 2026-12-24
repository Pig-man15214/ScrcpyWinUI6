using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using ScrcpyWinUI.Services;
using WinRT.Interop;

namespace ScrcpyWinUI;

/// <summary>
/// A small always-on-top window for injecting text (including Chinese) into the
/// phone, usable while scrcpy is fullscreen. Sending reuses TextInputService,
/// which temporarily switches to ADBKeyboard and restores the previous IME.
/// </summary>
public sealed partial class TextOverlayWindow : Window
{
    private AdbService? _adb;
    private string _serial = "";
    private readonly IntPtr _hwnd;

    public TextOverlayWindow()
    {
        InitializeComponent();
        _hwnd = WindowNative.GetWindowHandle(this);

        // Fixed compact size: this is a quick text tool, not a resizable window.
        // Disable resize/maximize so it can't be stretched over the projection.
        if (AppWindow.Presenter is OverlappedPresenter op)
        {
            op.IsResizable = false;
            op.IsMaximizable = false;
            op.IsMinimizable = false;
        }
        const int width = 420, height = 250;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(width, height));
        // park in the top-right corner of the screen, away from the phone view
        var (sw, sh) = NativeMethods.GetPrimaryScreenSizeDip(_hwnd);
        AppWindow.Move(new Windows.Graphics.PointInt32(sw - width - 12, 12));

        InputBox.KeyDown += InputBox_KeyDown;
    }

    public void HideWindow()
    {
        NativeMethods.SetTopMost(_hwnd, false);   // don't stay above other apps when hidden
        NativeMethods.HideWindow(_hwnd);
    }

    public void Configure(AdbService adb, string serial)
    {
        _adb = adb;
        _serial = serial;
        Hint.Text = $"目标设备 {serial}　·　发送后自动还原输入法";
    }

    /// <summary>
    /// Show the overlay WITHOUT stealing focus: keyboard focus must stay on
    /// scrcpy so F11 (and its native keys) keep working. The user clicks the
    /// input box when they want to type.
    /// </summary>
    public void ShowAndFocus()
    {
        // scrcpy fullscreen is HWND_TOPMOST, so re-assert topmost on every show
        // (a previously hidden overlay loses its z-order when scrcpy re-fullscreens).
        NativeMethods.ShowWindow(_hwnd, 5);   // SW_SHOW
        NativeMethods.SetTopMost(_hwnd, true);
    }

    private void InputBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter &&
            (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(
                Windows.System.VirtualKey.Control) &
             Windows.UI.Core.CoreVirtualKeyStates.Down) != 0)
        {
            e.Handled = true;
            _ = SendAsync();
        }
        else if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            HideWindow();
        }
        else if (e.Key == Windows.System.VirtualKey.F11)
        {
            // focus is on the overlay while fullscreen; let F11 leave fullscreen
            e.Handled = true;
            App.ExitFullscreenRequested?.Invoke();
            HideWindow();
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs e) => await SendAsync();

    private async Task SendAsync()
    {
        var text = InputBox.Text;
        if (string.IsNullOrWhiteSpace(text)) { Hint.Text = "文字为空"; return; }
        if (_adb is null || string.IsNullOrEmpty(_serial)) { Hint.Text = "未选择设备"; return; }

        SendButton.IsEnabled = false;
        try
        {
            var input = new TextInputService(_adb);
            var result = await input.SendAsync(_serial, text);
            Hint.Text = result;
            InputBox.Text = "";
        }
        catch (Exception ex)
        {
            Hint.Text = "发送失败：" + ex.Message;
        }
        finally
        {
            SendButton.IsEnabled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => HideWindow();
}
