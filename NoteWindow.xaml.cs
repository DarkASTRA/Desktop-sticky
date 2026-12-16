using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Sticky.Services;
using MenuItem = System.Windows.Controls.MenuItem;

namespace Sticky;

public partial class NoteWindow : Window
{
    private const int GwlExStyle = -20;
    private const int GwlHwndParent = -8;
    private const int WmWindowPosChanging = 0x0046;
    private const long ToolWindow = 0x80;
    private const long AppWindow = 0x40000;
    private const uint NoSize = 0x0001;
    private const uint NoMove = 0x0002;
    private const uint NoZOrder = 0x0004;
    private const uint NoActivate = 0x0010;
    private static readonly IntPtr Bottom = new(1);

    private readonly Action<NotePlacement> _onPlacementChanged;
    private HwndSource? _hwndSource;
    private NotePlacement? _pendingPlacement;
    private bool _allowClose;
    private bool _dragging;

    public NoteWindow(Action<NotePlacement> onPlacementChanged, Action edit, Action remove)
    {
        _onPlacementChanged = onPlacementChanged;
        InitializeComponent();

        var menu = new System.Windows.Controls.ContextMenu();
        var editItem = new MenuItem { Header = "Edit note" };
        editItem.Click += (_, _) => edit();
        var removeItem = new MenuItem { Header = "Remove note…" };
        removeItem.Click += (_, _) => remove();
        menu.Items.Add(editItem);
        menu.Items.Add(removeItem);
        DragHandle.ContextMenu = menu;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            long style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr((style | ToolWindow) & ~AppWindow));

            // Own by the desktop shell window hosting SHELLDLL_DefView (WorkerW or Progman)
            // so Show Desktop (Win+D) and desktop list view never cover notes.
            EnsureDesktopOwner(hwnd);

            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProc);

            if (_pendingPlacement is { } placement) ApplyPlacement(placement);
            PlaceOnDesktop();
        };
        Loaded += (_, _) => PlaceOnDesktop();
        Activated += (_, _) => PlaceOnDesktop();
        Deactivated += (_, _) => PlaceOnDesktop();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (!_allowClose && !_dragging) FitToScreen();
        }, DispatcherPriority.Background);
        Closing += (_, e) =>
        {
            if (!_allowClose)
            {
                e.Cancel = true;
                return;
            }

            _hwndSource?.RemoveHook(WndProc);
            _hwndSource = null;
        };
    }

    public void SetNoteText(string text) => NoteTextBox.Text = text;

    public void FitToScreen(IReadOnlyCollection<NotePlacement>? occupied = null)
    {
        var origin = _pendingPlacement is null && !IsLoaded ? null : GetCurrentPlacement();
        ApplyPlacement(WindowPlacementHelper.Fit(origin, MeasureNote, occupied));
    }

    private System.Windows.Size MeasureNote(double maxWidth, double maxHeight)
    {
        // Outer Border (2px) + NoteTextBox.Padding (10+10=20px) + TextBoxView internal caret margin (~6px)
        const double horizontalChrome = 28;
        // Outer Border (2px) + DragHandle (18px) + NoteTextBox.Padding (8+10=18px) + TextBoxView margin (~4px)
        const double verticalChrome = 42;

        string text = NoteTextBox.Text.EndsWith('\n') || NoteTextBox.Text.EndsWith('\r')
            ? NoteTextBox.Text + "\u200b"
            : NoteTextBox.Text;

        // Expand tabs conservatively (8 spaces) so tabbed columns do not wrap inside TextBoxView.
        string measureText = text.Replace("\t", "        ");

        var measure = new TextBlock
        {
            Text = measureText,
            FontFamily = NoteTextBox.FontFamily,
            FontSize = NoteTextBox.FontSize,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.None
        };

        measure.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        double desiredWidth = Math.Ceiling(measure.DesiredSize.Width) + horizontalChrome;
        double windowWidth = Math.Clamp(desiredWidth, Math.Min(140, maxWidth), maxWidth);

        measure.TextWrapping = TextWrapping.Wrap;
        measure.Measure(new System.Windows.Size(Math.Max(1, windowWidth - horizontalChrome), double.PositiveInfinity));
        double desiredHeight = Math.Ceiling(measure.DesiredSize.Height) + verticalChrome;

        if (desiredHeight > maxHeight)
        {
            double sbWidth = SystemParameters.VerticalScrollBarWidth;
            windowWidth = Math.Clamp(desiredWidth + sbWidth, Math.Min(140, maxWidth), maxWidth);
            measure.Measure(new System.Windows.Size(Math.Max(1, windowWidth - horizontalChrome - sbWidth), double.PositiveInfinity));
            desiredHeight = Math.Ceiling(measure.DesiredSize.Height) + verticalChrome;
        }

        double windowHeight = Math.Clamp(desiredHeight, Math.Min(68, maxHeight), maxHeight);
        return new System.Windows.Size(windowWidth, windowHeight);
    }

    private void ApplyPlacement(NotePlacement placement)
    {
        _pendingPlacement = placement;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            SetWindowPos(hwnd, Bottom, (int)placement.Left, (int)placement.Top,
                (int)placement.Width, (int)placement.Height, NoActivate);
            return;
        }

        var dipRect = WindowPlacementHelper.ToApproximateDipRect(placement);
        Left = dipRect.Left;
        Top = dipRect.Top;
        Width = dipRect.Width;
        Height = dipRect.Height;
    }

    public void RestorePlacement(NotePlacement placement)
    {
        _pendingPlacement = placement;
        FitToScreen();
    }

    public NotePlacement GetCurrentPlacement()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out var rect))
        {
            return new NotePlacement(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
        }

        return _pendingPlacement ?? new NotePlacement(Left, Top, Width, Height);
    }

    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    private void DragHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragging = true;
        try
        {
            DragMove();
        }
        catch (InvalidOperationException) when (Mouse.LeftButton != MouseButtonState.Pressed)
        {
            // The user released the button before the native move started.
        }
        finally
        {
            _dragging = false;
        }

        FitToScreen();
        _onPlacementChanged(GetCurrentPlacement());
    }

    private void PlaceOnDesktop()
    {
        Topmost = false;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            EnsureDesktopOwner(hwnd);
            SetWindowPos(hwnd, Bottom, 0, 0, 0, 0, NoMove | NoSize | NoActivate);
        }
    }

    private static void EnsureDesktopOwner(IntPtr hwnd)
    {
        IntPtr shellHost = FindDesktopShellHost();
        if (shellHost != IntPtr.Zero && GetWindowLongPtr(hwnd, GwlHwndParent) != shellHost)
        {
            SetWindowLongPtr(hwnd, GwlHwndParent, shellHost);
        }
    }

    private static IntPtr FindDesktopShellHost()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero && FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
        {
            return progman;
        }

        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                found = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        return found != IntPtr.Zero ? found : progman;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmWindowPosChanging && !_dragging && lParam != IntPtr.Zero)
        {
            var pos = Marshal.PtrToStructure<WindowPos>(lParam);
            pos.HwndInsertAfter = Bottom;
            pos.Flags &= ~NoZOrder;
            Marshal.StructureToPtr(pos, lParam, fDeleteOld: false);
        }

        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr Hwnd;
        public IntPtr HwndInsertAfter;
        public int X;
        public int Y;
        public int Cx;
        public int Cy;
        public uint Flags;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string? lpszWindow);

    [StructLayout(LayoutKind.Sequential)]
    private struct RectPixels
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RectPixels rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y,
        int width, int height, uint flags);
}
