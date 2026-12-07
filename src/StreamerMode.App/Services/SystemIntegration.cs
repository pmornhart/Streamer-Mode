using System.IO;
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

    public static void Set(bool enabled, bool minimized = true)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled && Environment.ProcessPath is { } exe) k.SetValue(Name, minimized ? $"\"{exe}\" --minimized" : $"\"{exe}\"");
        else k.DeleteValue(Name, throwOnMissingValue: false);
    }
}

/// <summary>Symbol im Infobereich der Taskleiste. Zeigt bewusst keine Sprechblasen an (die wären im Stream zu sehen).</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon = new();
    private readonly WinForms.ToolStripMenuItem _off = new("Aus");
    private readonly WinForms.ToolStripMenuItem _on = new("Immer an");
    private readonly WinForms.ToolStripMenuItem _auto = new("Automatisch");
    private readonly Drawing.Icon _activeIcon;
    private readonly Drawing.Icon _idleIcon;

    public event Action<Core.Activation.ActivationMode>? ModeChosen;
    public event Action? OpenRequested;
    public event Action? UpdateRequested;
    public event Action? ExitRequested;

    public TrayIcon()
    {
        using (var s = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/assets/StreamerMode.ico"))!.Stream)
            _activeIcon = new Drawing.Icon(s, WinForms.SystemInformation.SmallIconSize);
        _idleIcon = Grayscale(_activeIcon);

        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add(new WinForms.ToolStripMenuItem("Streamer Mode öffnen", null, (_, _) => OpenRequested?.Invoke())
            { Font = new Drawing.Font(WinForms.SystemInformation.MenuFont, Drawing.FontStyle.Bold) });
        menu.Items.Add(new WinForms.ToolStripSeparator());
        _on.Click += (_, _) => ModeChosen?.Invoke(Core.Activation.ActivationMode.On);
        _auto.Click += (_, _) => ModeChosen?.Invoke(Core.Activation.ActivationMode.Automatic);
        _off.Click += (_, _) => ModeChosen?.Invoke(Core.Activation.ActivationMode.Off);
        menu.Items.AddRange(new WinForms.ToolStripItem[] { _on, _auto, _off });
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Nach Updates suchen", null, (_, _) => UpdateRequested?.Invoke());
        menu.Items.Add("Beenden", null, (_, _) => ExitRequested?.Invoke());
        _icon.ContextMenuStrip = menu;
        _icon.MouseClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) OpenRequested?.Invoke(); };
        _icon.Icon = _idleIcon;
        _icon.Visible = true;
    }

    public void Update(Core.Activation.ActivationMode mode, bool active, string reason)
    {
        _off.Checked = mode == Core.Activation.ActivationMode.Off;
        _on.Checked = mode == Core.Activation.ActivationMode.On;
        _auto.Checked = mode == Core.Activation.ActivationMode.Automatic;
        var text = "Streamer Mode: " + (active ? "AN" : "aus") + (reason.Length > 0 ? " – " + reason : "");
        _icon.Text = text.Length > 127 ? text[..127] : text;
        _icon.Icon = active ? _activeIcon : _idleIcon;
    }

    /// <summary>Graue Version des Icons für „aus“.</summary>
    private static Drawing.Icon Grayscale(Drawing.Icon icon)
    {
        using var src = icon.ToBitmap();
        using var dst = new Drawing.Bitmap(src.Width, src.Height);
        using (var g = Drawing.Graphics.FromImage(dst))
        {
            var m = new Drawing.Imaging.ColorMatrix(new[]
            {
                new[] { .3f, .3f, .3f, 0f, 0f }, new[] { .59f, .59f, .59f, 0f, 0f }, new[] { .11f, .11f, .11f, 0f, 0f },
                new[] { 0f, 0f, 0f, .85f, 0f }, new[] { 0f, 0f, 0f, 0f, 1f },
            });
            using var attrs = new Drawing.Imaging.ImageAttributes();
            attrs.SetColorMatrix(m);
            g.DrawImage(src, new Drawing.Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, Drawing.GraphicsUnit.Pixel, attrs);
        }
        var h = dst.GetHicon();
        var result = (Drawing.Icon)Drawing.Icon.FromHandle(h).Clone();
        Win32.DestroyIcon(h);
        return result;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _activeIcon.Dispose();
        _idleIcon.Dispose();
    }
}

/// <summary>Verknüpfungen im Startmenü und auf dem Desktop, damit man die App wie jede andere öffnen kann.</summary>
public static class Shortcuts
{
    private const string LinkName = "Streamer Mode.lnk";

    public static string StartMenuPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), LinkName);
    public static string DesktopPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), LinkName);

    /// <summary>Legt die Startmenü-Verknüpfung an bzw. biegt sie auf den aktuellen Ort der App um.</summary>
    public static void EnsureStartMenu() => Create(StartMenuPath, onlyIfChanged: true);

    public static void CreateDesktop() => Create(DesktopPath, onlyIfChanged: false);

    private static void Create(string linkPath, bool onlyIfChanged)
    {
        try
        {
            if (Environment.ProcessPath is not { } exe) return;
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return;
            dynamic shell = Activator.CreateInstance(type)!;
            try
            {
                dynamic link = shell.CreateShortcut(linkPath);
                if (onlyIfChanged && File.Exists(linkPath) && string.Equals((string)link.TargetPath, exe, StringComparison.OrdinalIgnoreCase))
                    return;
                link.TargetPath = exe;
                link.WorkingDirectory = Path.GetDirectoryName(exe);
                link.IconLocation = exe + ",0";
                link.Description = "Streamer Mode – private Daten im Stream schwärzen";
                link.Save();
            }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
        }
        catch (Exception ex) { Log.Write("Verknüpfung: " + ex.Message); }
    }
}
