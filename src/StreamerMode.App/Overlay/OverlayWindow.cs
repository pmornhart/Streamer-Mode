using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using StreamerMode.App.Native;
using StreamerMode.Core.Detection;
using Drawing = System.Drawing;

namespace StreamerMode.App.Overlay;

/// <summary>
/// Durchsichtiges, nicht anklickbares Fenster über einem ganzen Monitor, auf das die Balken gezeichnet werden.
/// Es liegt immer ganz oben, nimmt keine Klicks an und taucht weder in der Taskleiste noch bei Alt+Tab auf.
/// </summary>
public sealed class OverlayWindow : Window
{
    private readonly Canvas _canvas = new();
    private Drawing.Rectangle _bounds;
    private IntPtr _hwnd;
    private Brush _brush = Brushes.Black;
    private bool _coverAll;

    public OverlayWindow(Drawing.Rectangle monitorBounds)
    {
        _bounds = monitorBounds;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        Title = "Streamer Mode Overlay";
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0; Top = 0; Width = 10; Height = 10;
        Content = _canvas;
    }

    public void SetBarColor(Color c)
    {
        _brush = new SolidColorBrush(c);
        _brush.Freeze();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        long ex = Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE).ToInt64();
        ex |= Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_LAYERED;
        Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, new IntPtr(ex));
        ApplyBounds();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        ApplyBounds();
    }

    public void MoveTo(Drawing.Rectangle monitorBounds)
    {
        _bounds = monitorBounds;
        ApplyBounds();
    }

    /// <summary>Positioniert das Fenster in physischen Pixeln exakt auf den Monitor und holt es nach ganz oben.</summary>
    public void ApplyBounds()
    {
        if (_hwnd == IntPtr.Zero) return;
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height,
            Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
    }

    /// <summary>Holt das Overlay wieder über andere „immer oben“-Fenster.</summary>
    public void BringToTop()
    {
        if (_hwnd == IntPtr.Zero) return;
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0,
            Win32.SWP_NOACTIVATE | Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_SHOWWINDOW);
    }

    /// <summary>Deckt den ganzen Monitor ab (z. B. bis der erste Scan fertig ist).</summary>
    public void SetCoverAll(bool cover)
    {
        _coverAll = cover;
        if (cover)
        {
            foreach (UIElement c in _canvas.Children) c.Visibility = Visibility.Collapsed;
            _canvas.Background = _brush;
        }
        else
        {
            _canvas.Background = Brushes.Transparent;
        }
    }

    /// <param name="regions">Rechtecke in physischen Pixeln relativ zum Monitor.</param>
    /// <remarks>Die Balken-Elemente werden wiederverwendet und nur verschoben – das bleibt flüssig.</remarks>
    public void SetRegions(IReadOnlyList<PixelRect> regions)
    {
        if (_coverAll) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        while (_canvas.Children.Count < regions.Count)
            _canvas.Children.Add(new Rectangle { Fill = _brush, RadiusX = 2, RadiusY = 2, IsHitTestVisible = false });
        for (int i = 0; i < _canvas.Children.Count; i++)
        {
            var rect = (Rectangle)_canvas.Children[i];
            if (i >= regions.Count) { rect.Visibility = Visibility.Collapsed; continue; }
            var r = regions[i];
            rect.Fill = _brush;
            rect.Width = Math.Max(1, r.Width / dpi.DpiScaleX);
            rect.Height = Math.Max(1, r.Height / dpi.DpiScaleY);
            Canvas.SetLeft(rect, r.X / dpi.DpiScaleX);
            Canvas.SetTop(rect, r.Y / dpi.DpiScaleY);
            rect.Visibility = Visibility.Visible;
        }
    }
}
