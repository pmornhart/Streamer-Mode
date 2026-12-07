using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;
using StreamerMode.App.Native;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace StreamerMode.App.Services;

/// <summary>Globales Tastenkürzel (funktioniert auch, wenn ein Spiel oder OBS im Vordergrund ist).</summary>
public sealed class HotkeyManager : IDisposable
{
    private const int Id = 0x5354; // "ST"
    private readonly HwndSource _source;
    private bool _registered;

    public event Action? Pressed;

    public HotkeyManager()
    {
        _source = new HwndSource(new HwndSourceParameters("StreamerModeHotkey") { ParentWindow = new IntPtr(-3) });
        _source.AddHook(WndProc);
    }

    /// <returns>Leer bei Erfolg, sonst eine Fehlermeldung.</returns>
    public string Register(string gesture)
    {
        Unregister();
        if (string.IsNullOrWhiteSpace(gesture)) return "";
        if (!TryParse(gesture, out uint mods, out uint vk)) return $"Tastenkürzel „{gesture}“ verstehe ich nicht.";
        _registered = Win32.RegisterHotKey(_source.Handle, Id, mods | Win32.MOD_NOREPEAT, vk);
        return _registered ? "" : $"Tastenkürzel „{gesture}“ ist schon von einem anderen Programm belegt.";
    }

    public static bool TryParse(string gesture, out uint mods, out uint vk)
    {
        mods = 0; vk = 0;
        foreach (var raw in gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl": case "strg": case "control": mods |= Win32.MOD_CONTROL; continue;
                case "alt": mods |= Win32.MOD_ALT; continue;
                case "shift": case "umschalt": mods |= Win32.MOD_SHIFT; continue;
                case "win": mods |= Win32.MOD_WIN; continue;
            }
            var name = raw.Length == 1 && char.IsDigit(raw[0]) ? "D" + raw : raw;
            if (!Enum.TryParse<Key>(name, true, out var key)) return false;
            vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        }
        return vk != 0;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_HOTKEY && wParam.ToInt32() == Id)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    private void Unregister()
    {
        if (_registered) Win32.UnregisterHotKey(_source.Handle, Id);
        _registered = false;
    }

    public void Dispose()
    {
        Unregister();
        _source.Dispose();
    }
}

/// <summary>Autostart über HKCU\…\Run (keine Adminrechte nötig).</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "StreamerMode";

    public static void Set(bool enabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled && Environment.ProcessPath is { } exe) k.SetValue(Name, $"\"{exe}\" --minimized");
        else k.DeleteValue(Name, throwOnMissingValue: false);
    }
}

/// <summary>Symbol im Infobereich der Taskleiste. Zeigt bewusst keine Sprechblasen an (die wären im Stream zu sehen).</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon = new();
    private readonly WinForms.ToolStripMenuItem _off = new("Aus");
    private readonly WinForms.ToolStripMenuItem _on = new("An");
    private readonly WinForms.ToolStripMenuItem _auto = new("Automatisch");
    private Drawing.Icon? _current;

    public event Action<Core.Activation.ActivationMode>? ModeChosen;
    public event Action? OpenRequested;
    public event Action? ExitRequested;

    public TrayIcon()
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add(new WinForms.ToolStripMenuItem("Einstellungen öffnen", null, (_, _) => OpenRequested?.Invoke())
            { Font = new Drawing.Font(WinForms.SystemInformation.MenuFont, Drawing.FontStyle.Bold) });
        menu.Items.Add(new WinForms.ToolStripSeparator());
        _off.Click += (_, _) => ModeChosen?.Invoke(Core.Activation.ActivationMode.Off);
        _on.Click += (_, _) => ModeChosen?.Invoke(Core.Activation.ActivationMode.On);
        _auto.Click += (_, _) => ModeChosen?.Invoke(Core.Activation.ActivationMode.Automatic);
        menu.Items.AddRange(new WinForms.ToolStripItem[] { _on, _auto, _off });
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Beenden", null, (_, _) => ExitRequested?.Invoke());
        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => OpenRequested?.Invoke();
        _icon.Visible = true;
        Update(Core.Activation.ActivationMode.Automatic, false, "");
    }

    public void Update(Core.Activation.ActivationMode mode, bool active, string reason)
    {
        _off.Checked = mode == Core.Activation.ActivationMode.Off;
        _on.Checked = mode == Core.Activation.ActivationMode.On;
        _auto.Checked = mode == Core.Activation.ActivationMode.Automatic;
        var text = "Streamer Mode: " + (active ? "AKTIV" : "inaktiv") + (reason.Length > 0 ? " – " + reason : "");
        _icon.Text = text.Length > 127 ? text[..127] : text;

        var old = _current;
        _current = Draw(active);
        _icon.Icon = _current;
        if (old != null) { Win32.DestroyIcon(old.Handle); old.Dispose(); }
    }

    private static Drawing.Icon Draw(bool active)
    {
        using var bmp = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var bg = new Drawing.SolidBrush(active ? Drawing.Color.FromArgb(220, 38, 38) : Drawing.Color.FromArgb(90, 90, 90));
            g.FillEllipse(bg, 1, 1, 30, 30);
            using var bar = new Drawing.SolidBrush(Drawing.Color.White);
            // Stilisierter geschwärzter Text: zwei Balken
            g.FillRectangle(bar, 8, 10, 16, 4);
            g.FillRectangle(bar, 8, 18, 11, 4);
        }
        return Drawing.Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        if (_current != null) { Win32.DestroyIcon(_current.Handle); _current.Dispose(); }
    }
}
