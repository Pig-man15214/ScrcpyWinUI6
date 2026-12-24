using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using CommunityToolkit.WinUI.Notifications;
using ScrcpyWinUI.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace ScrcpyWinUI;

public sealed partial class MainWindow : Window
{
    private AdbService? _adb;
    private ScrcpyController? _scrcpy;
    private RecorderController? _recorder;
    private IconStore? _icons;
    private FileTransferService? _transfer;
    private NotificationService? _notify;
    private TextInputService? _textInput;
    private ReverseTetherService? _tether;
    private AndroidDevice? _selectedDevice;
    private List<AndroidDevice> _devices = new();
    private List<PhoneNotification> _notifications = new();
    private DispatcherTimer? _layoutTimer;
    private DispatcherTimer? _notifyTimer;
    private DispatcherTimer? _toastTimer;
    private DispatcherTimer? _notifPopupTimer;
    private IntPtr _windowHwnd;
    private string _adbPath = "";
    private string _scrcpyPath = "";
    private bool _micForward = false;
    private bool _isFullscreen = false;
    private bool _notifyBusy = false;
    private string _recordPath = "";

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon("Assets/AppIcon.ico");
        AppWindow.Closing += AppWindow_Closing;   // clean up child processes on close
        App.ExitFullscreenRequested = () => { if (_isFullscreen) ToggleFullscreen(); };
        ResizeToScreen();
        ResolveToolPaths();

        // Register AUMID + COM activator so toast notifications work in an
        // unpackaged (non-MSIX) WinUI 3 app.
        try
        {
            const string aumid = "ScrcpyWinUI.Toast";
            DesktopNotificationManagerCompat.RegisterAumidAndComServer<ToastActivator>(aumid);
            DesktopNotificationManagerCompat.RegisterActivator<ToastActivator>();
        }
        catch (Exception ex)
        {
            try { System.IO.File.WriteAllText(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ScrcpyWinUI", "toast_error.txt"), ex.ToString()); } catch { }
        }

        _windowHwnd = WindowNative.GetWindowHandle(this);
        _adb = new AdbService(_adbPath);
        _scrcpy = new ScrcpyController(_scrcpyPath);
        _scrcpy.SetHostWindow(_windowHwnd);
        _scrcpy.StatusChanged += OnScrcpyStatus;
        _scrcpy.PlaybackEnded += OnPlaybackEnded;
        _scrcpy.AudioFallbackTriggered += OnAudioFallback;

        _recorder = new RecorderController(_scrcpyPath);
        _recorder.StatusChanged += s => DispatcherQueue.TryEnqueue(() =>
        {
            RecordHint.Text = s;
            if (s.Contains("complete", StringComparison.OrdinalIgnoreCase) || s.Contains("结束", StringComparison.Ordinal))
                RecordButton.Content = "开始录制";
        });

        _icons = new IconStore();
        _transfer = new FileTransferService(_adbPath);
        _notify = new NotificationService(_adb);
        _notify.NotificationReceived += OnNotificationReceived;
        _textInput = new TextInputService(_adb);
        _tether = new ReverseTetherService(_adbPath);
        _tether.StatusChanged += s => DispatcherQueue.TryEnqueue(() => TetherHint.Text = s);
        TetherHint.Text = _tether.IsAvailable
            ? "就绪 · 首次使用会安装手机端客户端并请求 VPN 授权"
            : "缺少 gnirehtet.exe / gnirehtet.apk，请确认它们和程序在同一目录";

        _layoutTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _layoutTimer.Tick += LayoutTimer_Tick;
        _layoutTimer.Start();

        _notifyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _notifyTimer.Tick += NotifyTimer_Tick;

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _toastTimer.Tick += (_, _) => ToastBar.Visibility = Visibility.Collapsed;

        _notifPopupTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _notifPopupTimer.Tick += (_, _) => NotifPopup.Visibility = Visibility.Collapsed;

        RootGrid.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
        _ = RefreshDevicesAsync();
    }

    private void ResizeToScreen()
    {
        var area = Microsoft.UI.Windowing.DisplayArea.Primary;
        if (area is null) return;
        var size = area.WorkArea;
        int w = Math.Min(size.Width - 160, 1560);
        int h = Math.Min(size.Height - 140, 960);
        AppWindow.Resize(new SizeInt32(w, h));
        AppWindow.Move(new PointInt32((size.Width - w) / 2, (size.Height - h) / 2));
    }

    private void ResolveToolPaths()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dir = Path.Combine(local, "Programs", "scrcpy");
        _adbPath = Path.Combine(dir, "adb.exe");
        _scrcpyPath = Path.Combine(dir, "scrcpy.exe");
        if (!File.Exists(_adbPath) || !File.Exists(_scrcpyPath))
            DeviceHint.Text = "警告：未找到 adb.exe / scrcpy.exe，请确认已安装 scrcpy。";
    }

    // ---------- devices ----------
    private async Task RefreshDevicesAsync()
    {
        if (_adb is null || _icons is null) return;
        RefreshRing.IsActive = true;
        RefreshDevicesButton.IsEnabled = false;
        try
        {
            var devices = await _adb.GetDevicesAsync();
            foreach (var d in devices)
            {
                var path = _icons.GetIcon(d.Serial) ?? "ms-appx:///Assets/DeviceDefault.png";
                d.IconSource = new BitmapImage(new Uri(path));
            }
            _devices = devices;
            DevicesList.ItemsSource = _devices;
            var online = devices.Where(d => d.State == "device").ToList();
            DeviceHint.Text = online.Count == 0
                ? "未找到设备。请开启 USB 调试并连接手机，或用 adb connect 连接 WiFi 设备。"
                : $"发现 {online.Count} 台在线设备。右键设备可设置图标。";
            if (_selectedDevice is not null)
                _selectedDevice = devices.FirstOrDefault(x => x.Serial == _selectedDevice.Serial) ?? _selectedDevice;
        }
        catch (Exception ex) { DeviceHint.Text = $"设备扫描失败：{ex.Message}"; }
        finally
        {
            RefreshRing.IsActive = false;
            RefreshDevicesButton.IsEnabled = true;
        }
    }

    private void RefreshDevices_Click(object sender, RoutedEventArgs e) => _ = RefreshDevicesAsync();

    private void DevicesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedDevice = DevicesList.SelectedItem as AndroidDevice;
        _notify?.SetDevice(_selectedDevice?.State == "device" ? _selectedDevice.Serial : null);
    }

    private void DevicesList_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not ListView list) return;
        var device = (e.OriginalSource as FrameworkElement)?.DataContext as AndroidDevice;
        if (device is null) return;
        _selectedDevice = device;

        var menu = new MenuFlyout();
        var set = new MenuFlyoutItem { Text = "设置自定义图标…" };
        set.Click += SetIcon_Click;
        menu.Items.Add(set);
        var clear = new MenuFlyoutItem { Text = "清除自定义图标" };
        clear.Click += ClearIcon_Click;
        menu.Items.Add(clear);
        menu.ShowAt(list, e.GetPosition(list));
    }

    private async void SetIcon_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDevice is null || _icons is null) return;
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, _windowHwnd);
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".bmp");
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        try
        {
            var dest = _icons.SetIcon(_selectedDevice.Serial, file.Path);
            _selectedDevice.IconSource = new BitmapImage(new Uri(dest));
            RefreshDeviceListBinding();
            ShowToast("图标已设置");
        }
        catch (Exception ex) { ShowToast("设置图标失败：" + ex.Message); }
    }

    private void ClearIcon_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDevice is null || _icons is null) return;
        _icons.ClearIcon(_selectedDevice.Serial);
        _selectedDevice.IconSource = new BitmapImage(new Uri("ms-appx:///Assets/DeviceDefault.png"));
        RefreshDeviceListBinding();
        ShowToast("已清除图标");
    }

    private void RefreshDeviceListBinding()
    {
        DevicesList.ItemsSource = null;
        DevicesList.ItemsSource = _devices;
    }

    // ---------- scrcpy ----------
    private void OnScrcpyStatus(string status) =>
        DispatcherQueue.TryEnqueue(() => CenterStatus.Text = status);

    // 音频设备被独占导致 scrcpy 自动降级为静音：置灰音频开关并给出提示。
    private void OnAudioFallback() => DispatcherQueue.TryEnqueue(() =>
    {
        NoAudioSwitch.IsEnabled = false;
        NoAudioSwitch.IsOn = true;
        MicForwardSwitch.IsEnabled = false;
        MicForwardSwitch.IsOn = false;
        AudioFallbackHint.Visibility = Visibility.Visible;
    });

    // 每次点「开始投屏」恢复音频开关，给用户一次新机会（关闭独占后可恢复音频）。
    private void ResetAudioControls()
    {
        NoAudioSwitch.IsEnabled = true;
        MicForwardSwitch.IsEnabled = true;
        AudioFallbackHint.Visibility = Visibility.Collapsed;
    }

    private void OnPlaybackEnded() => DispatcherQueue.TryEnqueue(() =>
    {
        App.HideTextOverlay();
        StopButton.IsEnabled = false;
        StartButton.IsEnabled = true;
        EmptyState.Visibility = Visibility.Visible;
        HostContainer.Visibility = Visibility.Collapsed;
        CenterStatus.Text = "投屏连接已断开";
        if (_isFullscreen) ToggleFullscreen();
    });

    private ScrcpyOptions BuildOptions()
    {
        static int TagInt(ComboBox cb) =>
            cb.SelectedItem is ComboBoxItem i && int.TryParse(i.Tag?.ToString(), out var v) ? v : 0;
        static string TagStr(ComboBox cb) =>
            (cb.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";

        string encoder = EncoderCombo.Text?.Trim() ?? "";
        int bracket = encoder.IndexOf("  [", StringComparison.Ordinal);
        if (bracket >= 0) encoder = encoder[..bracket].Trim();

        bool mic = MicForwardSwitch.IsOn;
        return new ScrcpyOptions
        {
            Serial = _selectedDevice?.Serial ?? "",
            MaxSize = TagInt(MaxSizeCombo),
            MaxFps = TagInt(FpsCombo),
            VideoBitRate = TagStr(BitrateCombo),
            VideoCodec = TagStr(CodecCombo),
            VideoEncoder = encoder,
            ShowTouches = ShowTouchesSwitch.IsOn,
            TurnScreenOff = ScreenOffSwitch.IsOn,
            StayAwake = StayAwakeSwitch.IsOn,
            NoAudio = NoAudioSwitch.IsOn && !mic,
            AudioSourceMic = mic,
            Rotation = TagInt(RotationCombo),
            Vsync = VsyncSwitch.IsOn,
        };
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDevice is null || _selectedDevice.State != "device")
        {
            CenterStatus.Text = "请先在左侧选择一台在线设备";
            return;
        }
        try
        {
            EmptyState.Visibility = Visibility.Collapsed;
            HostContainer.Visibility = Visibility.Visible;
            ResetAudioControls();
            _micForward = MicForwardSwitch.IsOn;
            _scrcpy!.Start(BuildOptions());
            StartButton.IsEnabled = false;
            StopButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            CenterStatus.Text = $"启动失败：{ex.Message}";
            EmptyState.Visibility = Visibility.Visible;
            HostContainer.Visibility = Visibility.Collapsed;
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_isFullscreen) ToggleFullscreen();
        App.HideTextOverlay();
        _scrcpy?.Stop();
        StopButton.IsEnabled = false;
        StartButton.IsEnabled = true;
        EmptyState.Visibility = Visibility.Visible;
        HostContainer.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// Closing the main window must tear down every child process. Otherwise
    /// scrcpy / recorder / gnirehtet relay survive as orphans with no window.
    /// </summary>
    private async void AppWindow_Closing(Microsoft.UI.Windowing.AppWindow sender,
        Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        try
        {
            App.HideTextOverlay();
            _scrcpy?.Stop();
            _recorder?.Stop();
            if (_tether is not null && _tether.IsRunning)
                await _tether.StopAsync(true);   // also restore phone WiFi
        }
        catch { /* best effort during shutdown */ }
    }

    private void HostContainer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var hwnd = _scrcpy?.WindowHandle ?? IntPtr.Zero;
        if (hwnd != IntPtr.Zero) NativeMethods.FocusWindow(hwnd);
        RootGrid.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }

    private void LayoutTimer_Tick(object? sender, object e)
    {
        var hwnd = _scrcpy?.WindowHandle ?? IntPtr.Zero;
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return;
        if (_isFullscreen) return;  // fullscreen window is positioned by NativeMethods

        var transform = HostContainer.TransformToVisual(null);
        var point = transform.TransformPoint(new Windows.Foundation.Point(0, 0));
        double scale = NativeMethods.GetScaleFactor(_windowHwnd);
        int x = (int)Math.Round(point.X * scale);
        int y = (int)Math.Round(point.Y * scale);
        int w = (int)Math.Round(HostContainer.ActualWidth * scale);
        int h = (int)Math.Round(HostContainer.ActualHeight * scale);
        if (w > 0 && h > 0) NativeMethods.PlaceWindow(hwnd, x, y, w, h);
    }

    // ---------- F11 fullscreen ----------
    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.F11)
        {
            e.Handled = true;
            ToggleFullscreen();
        }
    }

    private void ToggleFullscreen()
    {
        var hwnd = _scrcpy?.WindowHandle ?? IntPtr.Zero;
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            ShowToast("请先开始投屏");
            return;
        }
        if (!_isFullscreen)
        {
            NativeMethods.MakeFullscreen(hwnd);
            _isFullscreen = true;
            // pop up the always-on-top text overlay for Chinese input; scrcpy
            // itself still handles native keys (arrows / backspace / esc / enter)
            if (_selectedDevice is not null && _adb is not null)
                App.ShowTextOverlay(_adb, _selectedDevice.Serial);
            CenterStatus.Text = "全屏中 — 按 F11 退出";
        }
        else
        {
            App.HideTextOverlay();
            var transform = HostContainer.TransformToVisual(null);
            var point = transform.TransformPoint(new Windows.Foundation.Point(0, 0));
            double scale = NativeMethods.GetScaleFactor(_windowHwnd);
            int x = (int)Math.Round(point.X * scale);
            int y = (int)Math.Round(point.Y * scale);
            int w = (int)Math.Round(HostContainer.ActualWidth * scale);
            int h = (int)Math.Round(HostContainer.ActualHeight * scale);
            NativeMethods.RestoreEmbedded(hwnd, _windowHwnd, x, y, w, h);
            _isFullscreen = false;
            CenterStatus.Text = "投屏已连接";
        }
    }

    private async void RefreshEncoders_Click(object sender, RoutedEventArgs e)
    {
        if (_scrcpy is null) return;
        EncoderHint.Text = "正在读取设备编码器…";
        try
        {
            var encoders = await _scrcpy.ListEncodersAsync();
            EncoderCombo.ItemsSource = encoders.Select(x => $"{x.Name}  [{x.Kind}/{x.Codec}]").ToList();
            EncoderHint.Text = encoders.Count > 0
                ? $"已读取 {encoders.Count} 个编码器。GSI 崩溃时请选 (sw) 软件编码器。"
                : "未读取到编码器，请确认设备已连接。";
        }
        catch (Exception ex) { EncoderHint.Text = $"读取失败：{ex.Message}"; }
    }

    // ---------- recording ----------
    private async void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_recorder is null) return;
        if (_recorder.IsRecording)
        {
            _recorder.Stop();
            RecordButton.Content = "开始录制";
            RecordHint.Text = "已停止录制：" + _recordPath;
            return;
        }
        if (_selectedDevice is null || _selectedDevice.State != "device")
        {
            RecordHint.Text = "请先在左侧选择一台在线设备";
            return;
        }
        var save = new FileSavePicker();
        InitializeWithWindow.Initialize(save, _windowHwnd);
        save.SuggestedStartLocation = PickerLocationId.VideosLibrary;
        save.FileTypeChoices.Add("MP4 视频", new List<string> { ".mp4" });
        save.SuggestedFileName = $"scrcpy-{DateTime.Now:yyyyMMdd-HHmmss}.mp4";
        var file = await save.PickSaveFileAsync();
        if (file is null) return;

        _recordPath = file.Path;
        var opts = BuildOptions();
        try
        {
            _recorder.Start(_selectedDevice.Serial, _recordPath, opts.VideoCodec, opts.VideoEncoder);
            RecordButton.Content = "停止录制";
            RecordHint.Text = "正在录制到 " + _recordPath;
        }
        catch (Exception ex) { RecordHint.Text = "录制启动失败：" + ex.Message; }
    }

    // ---------- file transfer ----------
    // ---------- USB reverse tethering ----------
    private async void TetherStart_Click(object sender, RoutedEventArgs e)
    {
        if (_tether is null) return;
        if (_selectedDevice is null || _selectedDevice.State != "device")
        {
            TetherHint.Text = "请先在左侧选择一台在线设备";
            return;
        }
        if (!_tether.IsAvailable)
        {
            TetherHint.Text = "缺少 gnirehtet.exe / gnirehtet.apk（程序目录）";
            return;
        }
        TetherStartButton.IsEnabled = false;
        try
        {
            await _tether.StartAsync(_selectedDevice.Serial, TetherWifiOffCheck.IsChecked == true);
            TetherStopButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            TetherHint.Text = "开启失败：" + ex.Message;
            TetherStartButton.IsEnabled = true;
        }
    }

    private async void TetherStop_Click(object sender, RoutedEventArgs e)
    {
        if (_tether is null) return;
        TetherStopButton.IsEnabled = false;
        try { await _tether.StopAsync(TetherWifiOffCheck.IsChecked == true); }
        catch (Exception ex) { TetherHint.Text = "关闭时出错：" + ex.Message; }
        TetherStartButton.IsEnabled = true;
    }

    private async void PickFiles_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDevice is null || _selectedDevice.State != "device" || _transfer is null)
        {
            TransferHint.Text = "请先在左侧选择一台在线设备";
            return;
        }
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, _windowHwnd);
        picker.FileTypeFilter.Add("*");
        var files = await picker.PickMultipleFilesAsync();
        if (files.Count == 0) return;
        await PushFilesAsync(files.Select(f => f.Path));
    }

    private async Task PushFilesAsync(IEnumerable<string> paths)
    {
        if (_selectedDevice is null || _transfer is null) return;
        var list = paths.ToList();
        TransferHint.Text = $"正在传输 {list.Count} 个文件…";
        int ok = 0;
        foreach (var path in list)
        {
            try
            {
                var r = await _transfer.PushAsync(_selectedDevice.Serial, path);
                if (r.Success) ok++;
            }
            catch { /* continue */ }
        }
        TransferHint.Text = $"完成：{ok}/{list.Count} 个文件已发送";
        ShowToast($"已传输 {ok}/{list.Count} 个文件");
    }

    // ---------- text input ----------
    private async void SendText_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDevice is null || _selectedDevice.State != "device" || _textInput is null)
        {
            TextHint.Text = "请先在左侧选择一台在线设备";
            return;
        }
        var text = TextInputBox.Text;
        if (string.IsNullOrWhiteSpace(text)) { TextHint.Text = "文本为空"; return; }
        try
        {
            bool available = await _textInput.IsAvailableAsync(_selectedDevice.Serial);
            if (!available)
            {
                TextHint.Text = "设备未安装 ADBKeyboard（com.android.adbkeyboard）";
                ShowToast("缺少 ADBKeyboard");
                return;
            }
            SendTextButton.IsEnabled = false;
            TextHint.Text = "正在输入…";
            var r = await _textInput.SendAsync(_selectedDevice.Serial, text);
            TextHint.Text = r;
            ShowToast(r);
        }
        catch (Exception ex) { TextHint.Text = $"失败：{ex.Message}"; }
        finally { SendTextButton.IsEnabled = true; }
    }

    private void ClearText_Click(object sender, RoutedEventArgs e)
    {
        TextInputBox.Text = "";
        TextHint.Text = "";
    }

    // ---------- notifications ----------
    private void NotifySwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (NotifySwitch.IsOn)
        {
            // Auto-pick first online device if nothing selected — otherwise polling
            // silently does nothing, which looked like "reading sometimes fails".
            if (_selectedDevice is null || _selectedDevice.State != "device")
            {
                var first = _devices.FirstOrDefault(d => d.State == "device");
                if (first is not null)
                {
                    _selectedDevice = first;
                    DevicesList.SelectedItem = first;
                }
            }
            if (_selectedDevice?.State == "device")
                _notify?.SetDevice(_selectedDevice.Serial);
            _notifyTimer?.Start();
            ShowToast(_selectedDevice is null ? "请先连接设备" : "通知读取已开启");
        }
        else
        {
            _notifyTimer?.Stop();
        }
    }

    private async void NotifyTimer_Tick(object? sender, object e)
    {
        if (_notify is null || _notifyBusy) return;
        // Re-resolve device each tick so unplugging/reconnecting doesn't break it
        var device = _selectedDevice;
        if (device is null || device.State != "device")
            device = _devices.FirstOrDefault(d => d.State == "device");
        if (device is null) return;
        _notifyBusy = true;
        try
        {
            if (_notify.CurrentSerial != device.Serial) _notify.SetDevice(device.Serial);
            await _notify.PollAsync();
        }
        catch { /* ignore transient failures */ }
        finally { _notifyBusy = false; }
    }

    private void OnNotificationReceived(PhoneNotification n) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            _notifications.Insert(0, n);
            if (_notifications.Count > 200) _notifications.RemoveAt(_notifications.Count - 1);
            NotificationsList.ItemsSource = null;
            NotificationsList.ItemsSource = _notifications;

            if (PcToastSwitch.IsOn)
            {
                // Always show an in-app popup (reliable even for unpackaged apps)
                NotifPopupTitle.Text = string.IsNullOrWhiteSpace(n.Title) ? n.Package : n.Title;
                NotifPopupText.Text = n.Text;
                NotifPopup.Visibility = Visibility.Visible;
                _notifPopupTimer?.Stop();
                _notifPopupTimer?.Start();

                // Also try a Windows system toast (best-effort)
                try
                {
                    new ToastContentBuilder()
                        .AddText(string.IsNullOrWhiteSpace(n.Title) ? n.Package : n.Title)
                        .AddText(n.Text)
                        .AddText("来自手机 · " + n.Package)
                        .Show();
                }
                catch { /* toast best-effort */ }
            }
        });

    private async void ExportNotify_Click(object sender, RoutedEventArgs e)
    {
        if (_notifications.Count == 0) { ShowToast("没有可导出的通知"); return; }
        var save = new FileSavePicker();
        InitializeWithWindow.Initialize(save, _windowHwnd);
        save.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        save.FileTypeChoices.Add("文本文件", new List<string> { ".txt" });
        save.SuggestedFileName = $"notifications-{DateTime.Now:yyyyMMdd-HHmmss}.txt";
        var file = await save.PickSaveFileAsync();
        if (file is null) return;
        try
        {
            await FileIO.WriteTextAsync(file, NotificationService.ExportText(_notifications));
            ShowToast($"已导出 {_notifications.Count} 条通知");
        }
        catch (Exception ex) { ShowToast("导出失败：" + ex.Message); }
    }

    // ---------- quick keys ----------
    private async void Home_Click(object sender, RoutedEventArgs e) => await SendKeyAsync("KEYCODE_HOME");
    private async void Back_Click(object sender, RoutedEventArgs e) => await SendKeyAsync("KEYCODE_BACK");
    private async void Recents_Click(object sender, RoutedEventArgs e) => await SendKeyAsync("KEYCODE_APP_SWITCH");
    private async void Power_Click(object sender, RoutedEventArgs e) => await SendKeyAsync("KEYCODE_POWER");
    private async void VolumeUp_Click(object sender, RoutedEventArgs e) => await SendKeyAsync("KEYCODE_VOLUME_UP");
    private async void VolumeDown_Click(object sender, RoutedEventArgs e) => await SendKeyAsync("KEYCODE_VOLUME_DOWN");

    private async Task SendKeyAsync(string key)
    {
        if (_selectedDevice is null || _adb is null) return;
        try { await _adb.ShellAsync(_selectedDevice.Serial, $"input keyevent {key}"); }
        catch (Exception ex) { ShowToast($"快捷操作失败：{ex.Message}"); }
    }

    private void ShowToast(string message)
    {
        ToastText.Text = message;
        ToastBar.Visibility = Visibility.Visible;
        _toastTimer?.Stop();
        _toastTimer?.Start();
    }
}
