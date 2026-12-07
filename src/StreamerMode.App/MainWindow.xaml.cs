using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StreamerMode.App.Services;
using StreamerMode.Core.Activation;
using StreamerMode.Core.Detection;

namespace StreamerMode.App;

public partial class MainWindow : Window
{
    private readonly Dictionary<SensitiveCategory, CheckBox> _categories = new();
    private bool _loading;

    public MainWindow()
    {
        InitializeComponent();
        foreach (var c in Enum.GetValues<SensitiveCategory>())
        {
            var cb = new CheckBox { Content = c.DisplayName() };
            _categories[c] = cb;
            CategoryPanel.Children.Add(cb);
        }
        LoadFromSettings();
        App.Current.StatusChanged += OnStatusChanged;
        OnStatusChanged();
    }

    private void LoadFromSettings()
    {
        _loading = true;
        var s = App.Current.Settings;
        ModeOn.IsChecked = s.Mode == ActivationMode.On;
        ModeAuto.IsChecked = s.Mode == ActivationMode.Automatic;
        ModeOff.IsChecked = s.Mode == ActivationMode.Off;
        foreach (var (c, cb) in _categories) cb.IsChecked = s.EnabledCategories.Contains(c);
        CustomTerms.Text = string.Join(Environment.NewLine, s.CustomTerms);
        ProcessEnabled.IsChecked = s.ProcessTriggersEnabled;
        Processes.Text = string.Join(Environment.NewLine, s.TriggerProcesses);
        ObsEnabled.IsChecked = s.ObsEnabled;
        ObsHost.Text = s.ObsHost;
        ObsPort.Text = s.ObsPort.ToString(CultureInfo.InvariantCulture);
        ObsPassword.Password = SettingsStore.Unprotect(s.ObsPasswordProtected) ?? "";
        ObsOnStream.IsChecked = s.ObsActivateOnStream;
        ObsOnRecord.IsChecked = s.ObsActivateOnRecord;
        ObsWhenRunning.IsChecked = s.ObsActivateWhenRunning;
        SuppressNotifications.IsChecked = s.SuppressNotifications;
        Hotkey.Text = s.Hotkey;
        Interval.Text = s.ScanIntervalMs.ToString(CultureInfo.InvariantCulture);
        Hold.Text = s.HoldMs.ToString(CultureInfo.InvariantCulture);
        PaddingBox.Text = s.PaddingPx.ToString(CultureInfo.InvariantCulture);
        Accuracy.SelectedIndex = s.OcrScale >= 1.9 ? 2 : s.OcrScale >= 1.4 ? 1 : 0;
        BarColor.Text = s.BarColor;
        CoverUntilScan.IsChecked = s.CoverScreenUntilFirstScan;
        Autostart.IsChecked = s.StartWithWindows;
        StartMinimized.IsChecked = s.StartMinimized;
        _loading = false;
    }

    private void OnModeChecked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var mode = ModeOn.IsChecked == true ? ActivationMode.On
                 : ModeOff.IsChecked == true ? ActivationMode.Off
                 : ActivationMode.Automatic;
        App.Current.SetMode(mode);
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var s = App.Current.Settings;
        s.EnabledCategories = _categories.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
        s.CustomTerms = Lines(CustomTerms.Text);
        s.ProcessTriggersEnabled = ProcessEnabled.IsChecked == true;
        s.TriggerProcesses = Lines(Processes.Text);
        s.ObsEnabled = ObsEnabled.IsChecked == true;
        s.ObsHost = string.IsNullOrWhiteSpace(ObsHost.Text) ? "localhost" : ObsHost.Text.Trim();
        s.ObsPort = Int(ObsPort.Text, 4455, 1, 65535);
        s.ObsPasswordProtected = SettingsStore.Protect(ObsPassword.Password);
        s.ObsActivateOnStream = ObsOnStream.IsChecked == true;
        s.ObsActivateOnRecord = ObsOnRecord.IsChecked == true;
        s.ObsActivateWhenRunning = ObsWhenRunning.IsChecked == true;
        s.SuppressNotifications = SuppressNotifications.IsChecked == true;
        s.Hotkey = Hotkey.Text.Trim();
        s.ScanIntervalMs = Int(Interval.Text, 600, 150, 10000);
        s.HoldMs = Int(Hold.Text, 2500, 0, 60000);
        s.PaddingPx = Int(PaddingBox.Text, 4, 0, 50);
        s.OcrScale = Accuracy.SelectedItem is ComboBoxItem { Tag: string tag }
            ? double.Parse(tag, CultureInfo.InvariantCulture) : 1.5;
        s.BarColor = BarColor.Text.Trim();
        s.CoverScreenUntilFirstScan = CoverUntilScan.IsChecked == true;
        s.StartWithWindows = Autostart.IsChecked == true;
        s.StartMinimized = StartMinimized.IsChecked == true;

        App.Current.ApplySettings();
        SaveInfo.Text = "Gespeichert ✓";
        LoadFromSettings(); // korrigierte Werte (z. B. begrenzte Zahlen) anzeigen
    }

    private void OnClose(object sender, RoutedEventArgs e) => Hide();

    protected override void OnClosing(CancelEventArgs e)
    {
        // Schließen versteckt nur das Fenster; beendet wird über das Taskleisten-Symbol.
        e.Cancel = true;
        Hide();
    }

    private void OnStatusChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnStatusChanged); return; }
        var app = App.Current;
        bool active = app.Controller.IsActive;
        StatusTitle.Text = active ? "Streamer Mode ist AKTIV" : "Streamer Mode ist inaktiv";
        StatusReason.Text = app.Controller.Reason;
        StatusBar.Background = new SolidColorBrush(active ? Color.FromRgb(198, 40, 40) : Color.FromRgb(90, 90, 90));
        HotkeyHint.Text = string.IsNullOrEmpty(app.HotkeyError) ? app.Settings.Hotkey : "";
        ObsStatus.Text = "OBS: " + app.ObsStatus;

        var errors = new[] { app.Engine.LastError, app.HotkeyError }.Where(x => !string.IsNullOrEmpty(x)).ToList();
        OcrError.Text = string.Join(Environment.NewLine, errors);
        OcrError.Visibility = errors.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        _loading = true;
        ModeOn.IsChecked = app.Controller.Mode == ActivationMode.On;
        ModeAuto.IsChecked = app.Controller.Mode == ActivationMode.Automatic;
        ModeOff.IsChecked = app.Controller.Mode == ActivationMode.Off;
        _loading = false;
    }

    private static List<string> Lines(string text) =>
        text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Distinct().ToList();

    private static int Int(string text, int fallback, int min, int max) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? Math.Clamp(v, min, max) : fallback;
}
