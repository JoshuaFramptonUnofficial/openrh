using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using static OpenRH.Core.StartWindow.Native;

namespace OpenRH.Core.StartWindow;

/// <summary>
/// The window itself: borderless, never focused, above the game but not above other programs.
/// <see cref="Run"/> creates it, serves its messages and returns when it is closed, all on one thread.
/// </summary>
internal sealed class WaitWindow
{
    // Sizes are for 100% display scaling.
    private const int Width = 480, Height = 194, Pad = 24, BarHeight = 4;
    private const uint TickMs = 33;
    private const int TicksPerCheck = 8;
    private const int SweepMs = 1_800;
    private const string ClassName = "OpenRH.PleaseWait";

    // The overlay's colours (Theme.cs), without their transparency.
    private const uint Panel = 0x161413, Track = 0x35312E, Outline = 0x5A544F, Text = 0xECE9E3, TextMuted = 0xA9A49D, Accent = 0xB4513D;

    private readonly Func<WaitText> _text;
    private readonly Func<long> _elapsedMs;
    private readonly Func<bool> _isOver;
    private readonly uint _fixedDpi;

    private IntPtr _window;
    private IntPtr _monitor;
    private IntPtr _titleFont, _textFont;
    private uint _dpi = 96;
    private int _ticks;
    private bool? _aboveGame;
    private bool _roundedBySystem;
    private Exception? _error;

    /// <param name="fixedDpi">For developer pictures: this scaling instead of the monitor's.</param>
    public WaitWindow(Func<WaitText> text, Func<long> elapsedMs, Func<bool> isOver, uint fixedDpi = 0) =>
        (_text, _elapsedMs, _isOver, _fixedDpi) = (text, elapsedMs, isOver, fixedDpi);

    public IntPtr Handle => _window;

    public void Run()
    {
        try
        {
            SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        }
        catch (EntryPointNotFoundException)
        {
            // Older than Windows 10 1703: the system scales the window.
        }

        var instance = GetModuleHandleW(null);
        WindowProc procedure = OnMessage;
        var windowClass = new WindowClass
        {
            Size = Marshal.SizeOf<WindowClass>(),
            Procedure = Marshal.GetFunctionPointerForDelegate(procedure),
            Instance = instance,
            ClassName = ClassName,
        };
        if (RegisterClassExW(ref windowClass) == 0)
        {
            throw new Win32Exception();
        }

        try
        {
            _window = CreateWindowExW(
                WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, ClassName, "OpenRH: please wait", WS_POPUP,
                0, 0, Width, Height, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            if (_window == IntPtr.Zero)
            {
                throw new Win32Exception();
            }

            RoundCorners();
            FollowGame();
            ShowWindow(_window, SW_SHOWNOACTIVATE);
            if (SetTimer(_window, new UIntPtr(1), TickMs, IntPtr.Zero) == UIntPtr.Zero)
            {
                // Without the timer nothing would ever close it.
                throw new Win32Exception();
            }

            while (GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                DispatchMessageW(ref message);
            }
        }
        finally
        {
            if (_window != IntPtr.Zero)
            {
                DestroyWindow(_window);
            }

            DeleteFonts();
            UnregisterClassW(ClassName, instance);
            GC.KeepAlive(procedure);
        }

        if (_error is not null)
        {
            throw new InvalidOperationException("The window could not be drawn.", _error);
        }
    }

    // Windows calls this directly: an exception that leaves it would end the game.
    private IntPtr OnMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            switch (message)
            {
                case WM_TIMER:
                    Tick(window);
                    return IntPtr.Zero;
                case WM_PAINT:
                    var dc = BeginPaint(window, out var info);
                    try
                    {
                        Paint(window, dc);
                    }
                    finally
                    {
                        EndPaint(window, ref info);
                    }

                    return IntPtr.Zero;
                case WM_PRINTCLIENT:
                    Paint(window, wParam);
                    return IntPtr.Zero;
                case WM_ERASEBKGND:
                    return new IntPtr(1);
                case WM_MOUSEACTIVATE:
                    return new IntPtr(MA_NOACTIVATE);
                case WM_DPICHANGED:
                case WM_DISPLAYCHANGE:
                    _monitor = IntPtr.Zero;
                    return IntPtr.Zero;
                case WM_DESTROY:
                    _window = IntPtr.Zero;
                    PostQuitMessage(0);
                    return IntPtr.Zero;
            }
        }
        catch (Exception ex)
        {
            if (_error is null)
            {
                _error = ex;
                PostQuitMessage(0);
            }

            return IntPtr.Zero;
        }

        return DefWindowProcW(window, message, wParam, lParam);
    }

    private void Tick(IntPtr window)
    {
        if (_isOver())
        {
            DestroyWindow(window);
            return;
        }

        if (_ticks++ % TicksPerCheck == 0)
        {
            FollowGame();
        }

        InvalidateRect(window, IntPtr.Zero, false);
    }

    /// <summary>
    /// Stays on the game's monitor and above the game, but lets a player who switches to another
    /// program work there undisturbed.
    /// </summary>
    private void FollowGame()
    {
        // Without a game window yet: the main monitor, and above everything. The launcher is in front then,
        // and behind it nobody would see that the game is starting.
        var game = FindGameWindow();
        var monitor = MonitorFromWindow(game, MONITOR_DEFAULTTOPRIMARY);
        if (monitor != _monitor)
        {
            _monitor = monitor;
            Place(monitor);
        }

        var front = GetForegroundWindow();
        var above = game == IntPtr.Zero || front == IntPtr.Zero || IsGame(front);
        if (above != _aboveGame)
        {
            _aboveGame = above;
            SetWindowPos(_window, above ? HWND_TOPMOST : front, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    /// <summary>For the time before the first frame: the game has a window and serves it.</summary>
    public static bool GameAnswers() => FindGameWindow() is var game && game != IntPtr.Zero && !IsHungAppWindow(game);

    private static IntPtr FindGameWindow()
    {
        var found = IntPtr.Zero;
        EnumWindowsProc check = (window, _) =>
        {
            if (!IsOwnProcess(window) || !IsWindowVisible(window) || ClassOf(window) != "UnityWndClass")
            {
                return true;
            }

            found = window;
            return false;
        };
        EnumWindows(check, IntPtr.Zero);
        return found;
    }

    // Windows covers a window that does not respond with a stand-in of the class "Ghost".
    private static bool IsGame(IntPtr window) => IsOwnProcess(window) || ClassOf(window) == "Ghost";

    private static bool IsOwnProcess(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    private static string ClassOf(IntPtr window)
    {
        var name = new StringBuilder(64);
        GetClassNameW(window, name, name.Capacity);
        return name.ToString();
    }

    private void Place(IntPtr monitor)
    {
        _dpi = _fixedDpi != 0 ? _fixedDpi : DpiOf(monitor);
        DeleteFonts();
        _titleFont = CreateFont(20, 600);
        _textFont = CreateFont(14, 400);

        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfoW(monitor, ref info);
        var (width, height) = (Scale(Width), Scale(Height));
        SetWindowPos(
            _window,
            IntPtr.Zero,
            (info.Work.Left + info.Work.Right - width) / 2,
            (info.Work.Top + info.Work.Bottom - height) / 2,
            width,
            height,
            SWP_NOZORDER | SWP_NOACTIVATE);
    }

    private static uint DpiOf(IntPtr monitor)
    {
        try
        {
            return GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi : 96;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return 96;
        }
    }

    private void RoundCorners()
    {
        try
        {
            uint round = 2, color = ToColorRef(Outline);
            _roundedBySystem = DwmSetWindowAttribute(_window, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(uint)) == 0;
            DwmSetWindowAttribute(_window, DWMWA_BORDER_COLOR, ref color, sizeof(uint));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Before Windows 11: square corners with a drawn outline.
        }
    }

    private void Paint(IntPtr window, IntPtr target)
    {
        GetClientRect(window, out var area);
        var dc = CreateCompatibleDC(target);
        var bitmap = CreateCompatibleBitmap(target, area.Right, area.Bottom);
        var oldBitmap = SelectObject(dc, bitmap);
        var oldFont = SelectObject(dc, _textFont);
        try
        {
            SetBkMode(dc, TRANSPARENT);
            Draw(dc, area);
            BitBlt(target, 0, 0, area.Right, area.Bottom, dc, 0, 0, SRCCOPY);
        }
        finally
        {
            SelectObject(dc, oldFont);
            SelectObject(dc, oldBitmap);
            DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    private void Draw(IntPtr dc, Rect area)
    {
        if (_roundedBySystem)
        {
            Fill(dc, area, Panel);
        }
        else
        {
            Fill(dc, area, Outline);
            Fill(dc, new Rect(1, 1, area.Right - 1, area.Bottom - 1), Panel);
        }

        var text = _text();
        var (left, right) = (Scale(Pad), area.Right - Scale(Pad));
        Write(dc, text.Title, _titleFont, Text, new Rect(left, Scale(18), right, Scale(46)), DT_SINGLELINE);

        // One under the other by their real height: with another font, as under Proton, lines may break elsewhere.
        var (top, bottom) = (Scale(52), Scale(136));
        top += Write(dc, text.Explanation, _textFont, Text, new Rect(left, top, right, bottom), DT_WORDBREAK) + Scale(6);
        Write(dc, WaitText.Reassurance, _textFont, TextMuted, new Rect(left, top, right, bottom), DT_WORDBREAK);

        var bar = new Rect(left, Scale(140), right, Scale(140 + BarHeight));
        Fill(dc, bar, Track);
        Fill(dc, Filled(bar, text.Fraction), Accent);

        var below = new Rect(left, Scale(154), right, Scale(174));
        Write(dc, text.Progress, _textFont, TextMuted, below, DT_SINGLELINE);
        Write(dc, WaitText.Elapsed(_elapsedMs()), _textFont, TextMuted, below, DT_SINGLELINE | DT_RIGHT);
    }

    /// <summary>The coloured part: the true share, or a piece that travels along the bar when there is none.</summary>
    private static Rect Filled(Rect bar, double? fraction)
    {
        var length = bar.Right - bar.Left;
        if (fraction is { } share)
        {
            return new Rect(bar.Left, bar.Top, bar.Left + (int)(length * Math.Clamp(share, 0, 1)), bar.Bottom);
        }

        var piece = length / 4;
        var start = bar.Left - piece + (int)((length + piece) * (Environment.TickCount64 % SweepMs) / SweepMs);
        return new Rect(Math.Max(bar.Left, start), bar.Top, Math.Min(bar.Right, start + piece), bar.Bottom);
    }

    private static int Write(IntPtr dc, string text, IntPtr font, uint color, Rect area, uint format)
    {
        SelectObject(dc, font);
        SetTextColor(dc, ToColorRef(color));
        return DrawTextW(dc, text, text.Length, ref area, format | DT_NOPREFIX);
    }

    private static void Fill(IntPtr dc, Rect area, uint color)
    {
        var brush = CreateSolidBrush(ToColorRef(color));
        FillRect(dc, ref area, brush);
        DeleteObject(brush);
    }

    private IntPtr CreateFont(int size, int weight)
    {
        const uint defaultCharSet = 1, clearType = 5;
        return CreateFontW(-Scale(size), 0, 0, 0, weight, 0, 0, 0, defaultCharSet, 0, 0, clearType, 0, "Segoe UI");
    }

    private void DeleteFonts()
    {
        DeleteObject(_titleFont);
        DeleteObject(_textFont);
        (_titleFont, _textFont) = (IntPtr.Zero, IntPtr.Zero);
    }

    private int Scale(int size) => (int)(size * _dpi / 96);

    // Windows wants blue first.
    private static uint ToColorRef(uint rgb) => (rgb & 0xFF) << 16 | (rgb & 0xFF00) | rgb >> 16;
}
