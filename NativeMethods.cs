using System.Runtime.InteropServices;
using System.Text;

namespace ScrcpyWinUI;

/// <summary>
/// Win32 P/Invoke helpers used to host the scrcpy SDL window inside the WinUI window.
/// </summary>
internal static class NativeMethods
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool MoveWindow(IntPtr hWnd, int x, int y, int width, int height, bool repaint);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLongPtr(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private const int GWL_STYLE = -16;
    private const int WS_CHILD = 0x40000000;
    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_CAPTION = 0x00C00000;
    private const int WS_THICKFRAME = 0x00040000;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const int SW_HIDE = 0;

    /// <summary>Turn topmost on/off. HWND_TOPMOST=-1, HWND_NOTOPMOST=-2.</summary>
    public static void SetTopMost(IntPtr hWnd, bool top)
    {
        SetWindowPos(hWnd, new IntPtr(top ? -1 : -2), 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE);
    }

    public static IntPtr FindWindowByTitle(string exactTitle)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hWnd, _) =>
        {
            int len = GetWindowTextLength(hWnd);
            if (len == 0 || !IsWindowVisible(hWnd)) return true;
            var sb = new StringBuilder(len + 1);
            GetWindowText(hWnd, sb, sb.Capacity);
            if (string.Equals(sb.ToString(), exactTitle, StringComparison.Ordinal))
            {
                found = hWnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>
    /// Turn a top-level SDL window into a child window of <paramref name="parent"/>.
    /// </summary>
    public static void EmbedAsChild(IntPtr child, IntPtr parent)
    {
        SetParent(child, parent);
        int style = GetWindowLongPtr(child, GWL_STYLE);
        style |= WS_CHILD;
        style &= ~WS_POPUP;
        style &= ~WS_CAPTION;
        style &= ~WS_THICKFRAME;
        SetWindowLongPtr(child, GWL_STYLE, style);
        SetWindowPos(child, IntPtr.Zero, 0, 0, 0, 0,
            SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public static void PlaceWindow(IntPtr hWnd, int x, int y, int width, int height)
    {
        MoveWindow(hWnd, x, y, width, height, true);
    }

    public static void FocusWindow(IntPtr hWnd)
    {
        SetForegroundWindow(hWnd);
        BringWindowToTop(hWnd);
    }

    /// <summary>
    /// Detach the embedded scrcpy window from its host and make it a topmost
    /// borderless fullscreen window (for F11 picture-only fullscreen).
    /// </summary>
    public static void MakeFullscreen(IntPtr hWnd)
    {
        SetParent(hWnd, IntPtr.Zero);
        int style = GetWindowLongPtr(hWnd, GWL_STYLE);
        style &= ~WS_CHILD;
        style |= WS_POPUP;
        SetWindowLongPtr(hWnd, GWL_STYLE, style);

        int w = GetSystemMetrics(0);  // SM_CXSCREEN
        int h = GetSystemMetrics(1);  // SM_CYSCREEN
        SetWindowPos(hWnd, new IntPtr(-1), 0, 0, w, h,
            SWP_FRAMECHANGED);        // HWND_TOPMOST
        ShowWindow(hWnd, 3);          // SW_MAXIMIZE
        SetForegroundWindow(hWnd);
    }

    /// <summary>
    /// Restore a fullscreen scrcpy window back into the embedded host.
    /// </summary>
    public static void RestoreEmbedded(IntPtr hWnd, IntPtr host, int x, int y, int w, int h)
    {
        ShowWindow(hWnd, 9);          // SW_RESTORE
        SetWindowPos(hWnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOZORDER | SWP_NOACTIVATE);
        EmbedAsChild(hWnd, host);
        MoveWindow(hWnd, x, y, w, h, true);
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    public static void HideWindow(IntPtr hWnd) => ShowWindow(hWnd, SW_HIDE);

    public static double GetScaleFactor(IntPtr hWnd)
    {
        uint dpi = GetDpiForWindow(hWnd);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    /// <summary>Primary screen size in device-independent pixels (for window placement).</summary>
    public static (int w, int h) GetPrimaryScreenSizeDip(IntPtr hWnd)
    {
        double scale = GetScaleFactor(hWnd);
        return ((int)(GetSystemMetrics(0) / scale), (int)(GetSystemMetrics(1) / scale));
    }

    // ---------- graceful process shutdown (Ctrl+C) ----------
    private const int CTRL_C_EVENT = 0;
    private const int CTRL_BREAK_EVENT = 1;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GenerateConsoleCtrlEvent(int dwCtrlEvent, uint dwProcessGroupId);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCtrlHandler(IntPtr handlerRoutine, bool add);

    /// <summary>
    /// Ask a child console process (scrcpy) to stop gracefully so it finalizes
    /// the MP4 (writes the moov atom).
    ///
    /// Use CTRL_BREAK_EVENT targeted at the child's process group (its PID), NOT
    /// CTRL_C_EVENT with group 0. Group 0 broadcasts to every process attached to
    /// the console — including us after AttachConsole — which killed the host app.
    /// CREATE_NEW_CONSOLE makes the child its own process-group leader, so its PID
    /// is a valid target group id and only scrcpy receives the signal.
    /// </summary>
    public static bool SendCtrlC(uint processId)
    {
        if (!AttachConsole(processId)) return false;
        // ignore signals ourselves as an extra guard, in case the runtime hooks them
        SetConsoleCtrlHandler(IntPtr.Zero, true);
        try { return GenerateConsoleCtrlEvent(CTRL_BREAK_EVENT, processId); }
        finally
        {
            SetConsoleCtrlHandler(IntPtr.Zero, false);
            FreeConsole();
        }
    }

    /// <summary>Hide the console window of a CREATE_NEW_CONSOLE process right after start.</summary>
    public static void HideConsoleOf(uint processId)
    {
        if (!AttachConsole(processId)) return;
        try
        {
            IntPtr hwnd = GetConsoleWindow();
            if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SW_HIDE);
        }
        finally { FreeConsole(); }
    }
}
