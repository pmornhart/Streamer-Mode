using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using StreamerMode.App.Native;
using StreamerMode.App.Services;
using StreamerMode.Core.Activation;
using StreamerMode.Core.Detection;
using StreamerMode.Core.Settings;

namespace StreamerMode.App;

public partial class MainWindow : Window
{
    private static readonly (string Hex, string Name)[] Colors =
    {
        ("#000000", "Schwarz"), ("#1F2430", "Dunkelgrau"), ("#E5383B", "Rot"), ("#7C3AED", "Lila"), ("#2563EB", "Blau"),
    };

    private readonly Dictionary<SensitiveCategory, CheckBox> _categories = new();
    private readonly System.Collections.ObjectModel.ObservableCollection<TriggerRow> _rows = new();
    private bool _loading;
    private readonly System.Windows.Threading.DispatcherTimer _dashTimer;
    private string _lastEventsKey = "";
    private readonly List<CheckBox> _streamingApps = new();

    private static App AppRef => App.Current;
    private static StreamerSettings S => App.Current.Settings;

    public MainWindow()
    {
        InitializeComponent();
        VersionText.Text = "Version " + UpdateService.Current;
        TriggerList.ItemsSource = _rows;

        foreach (var c in Enum.GetValues<SensitiveCategory>().Where(c => c != SensitiveCategory.CustomTerm))
        {
            var cb = new CheckBox { Style = (Style)FindResource("Switch"), Content = c.DisplayName(), Margin = new Thickness(0, 6, 24, 6) };
            cb.Click += OnCommit;
            _categories[c] = cb;
            CategoryGrid.Children.Add(cb);
        }
        foreach (var (hex, name) in Colors)
        {
            var b = new Button { Style = (Style)FindResource("IconButton"), Width = 38, Height = 38, Margin = new Thickness(0, 0, 8, 0), ToolTip = name, Tag = hex };
            b.Content = new Ellipse
            {
                Width = 26, Height = 26, Fill = (Brush)new BrushConverter().ConvertFromString(hex)!,
                Stroke = (Brush)FindResource("Line"), StrokeThickness = 2,
            };
            b.Click += OnColor;
            ColorPanel.Children.Add(b);
        }

        foreach (var app in StreamingApps.All)
        {
            var cb = new CheckBox { Style = (Style)FindResource("Switch"), Content = app.Name, Tag = app.Id, Margin = new Thickness(0, 4, 0, 4) };
            cb.Click += OnStreamingAppCommit;
            _streamingApps.Add(cb);
            StreamingAppPanel.Children.Add(cb);
        }

        LoadFromSettings();
        AppRef.StatusChanged += OnStatusChanged;
        OnStatusChanged();

        // Dashboard zweimal pro Sekunde auffrischen, solange das Fenster offen ist
        _dashTimer = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(500),
            System.Windows.Threading.DispatcherPriority.Background, (_, _) => { if (IsVisible) RefreshDashboard(); }, Dispatcher);
        RefreshDashboard();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32Windows.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
    }

    // ---------------- Laden ----------------

    private void LoadFromSettings()
    {
        _loading = true;
        foreach (var (c, cb) in _categories) cb.IsChecked = S.EnabledCategories.Contains(c);
        var d = S.MyData;
        foreach (var (box, list) in MyFields(d)) box.Text = string.Join(Environment.NewLine, list);
        ObsEnabled.IsChecked = S.ObsEnabled;
        ObsHost.Text = S.ObsHost;
        ObsPort.Text = S.ObsPort.ToString(CultureInfo.InvariantCulture);
        ObsPassword.Password = SettingsStore.Unprotect(S.ObsPasswordProtected) ?? "";
        ObsOnStream.IsChecked = S.ObsActivateOnStream;
        ObsOnRecord.IsChecked = S.ObsActivateOnRecord;
        ObsWhenRunning.IsChecked = S.ObsActivateWhenRunning;
        MeldEnabled.IsChecked = S.MeldEnabled;
        MeldOnStream.IsChecked = S.MeldActivateOnStream;
        MeldOnRecord.IsChecked = S.MeldActivateOnRecord;
        BuildMonitorChoice();
        foreach (var cb in _streamingApps) cb.IsChecked = S.StreamingAppsWhenRunning.Contains((string)cb.Tag);
        (S.ObsSafetyDelayMs switch { <= 0 => Delay0, <= 300 => Delay300, <= 600 => Delay600, _ => Delay1000 }).IsChecked = true;
        SuppressNotifications.IsChecked = S.SuppressNotifications;
        Autostart.IsChecked = S.StartWithWindows;
        StartMinimized.IsChecked = S.StartMinimized;
        CheckUpdates.IsChecked = S.CheckForUpdates;
        Hotkey.Text = S.Hotkey;
        (S.OcrScale >= 1.9 ? Acc2 : S.OcrScale >= 1.4 ? Acc15 : Acc1).IsChecked = true;
        (S.Target switch { RedactionTarget.Obs => TargetObs, RedactionTarget.Both => TargetBoth, _ => TargetScreen }).IsChecked = true;
        UpdateColorSelection();
        RebuildTriggerRows();
        _loading = false;
    }

    private void RebuildTriggerRows()
    {
        _rows.Clear();
        foreach (var t in S.Triggers) _rows.Add(new TriggerRow(t, Commit));
        TriggerEmpty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateColorSelection()
    {
        foreach (Button b in ColorPanel.Children)
            if (b.Content is Ellipse e)
                e.Stroke = string.Equals((string)b.Tag, S.BarColor, StringComparison.OrdinalIgnoreCase)
                    ? (Brush)FindResource("Ink") : (Brush)FindResource("Line");
    }

    // ---------------- Speichern (sofort) ----------------

    private void Commit()
    {
        if (_loading) return;
        S.EnabledCategories = _categories.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
        S.SuppressNotifications = SuppressNotifications.IsChecked == true;
        S.StartWithWindows = Autostart.IsChecked == true;
        S.StartMinimized = StartMinimized.IsChecked == true;
        S.CheckForUpdates = CheckUpdates.IsChecked == true;
        AppRef.ApplySettings();
    }

    private void OnCommit(object sender, RoutedEventArgs e) => Commit();
    private void OnTextChangedCommit(object sender, RoutedEventArgs e) => Commit();

    private void OnObsCommit(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.ObsEnabled = ObsEnabled.IsChecked == true;
        S.ObsHost = string.IsNullOrWhiteSpace(ObsHost.Text) ? "localhost" : ObsHost.Text.Trim();
        S.ObsPort = int.TryParse(ObsPort.Text.Trim(), out var p) ? Math.Clamp(p, 1, 65535) : 4455;
        S.ObsPasswordProtected = SettingsStore.Protect(ObsPassword.Password);
        S.ObsActivateOnStream = ObsOnStream.IsChecked == true;
        S.ObsActivateOnRecord = ObsOnRecord.IsChecked == true;
        S.ObsActivateWhenRunning = ObsWhenRunning.IsChecked == true;
        Commit();
    }

    private (TextBox Box, List<string> List)[] MyFields(PersonalData d) => new[]
    {
        (MyNames, d.Names), (MyUsernames, d.Usernames), (MyPhones, d.Phones), (MyEmails, d.Emails),
        (MyAddresses, d.Addresses), (MyPlaces, d.Places), (MyOther, d.Other),
    };

    private System.Windows.Threading.DispatcherTimer? _myDataTimer;

    /// <summary>Beim Tippen kurz abwarten, dann sofort übernehmen – so wirkt es, ohne das Feld verlassen zu müssen.</summary>
    private void OnMyDataChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        _myDataTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(600),
            System.Windows.Threading.DispatcherPriority.Background, (_, _) => { _myDataTimer!.Stop(); SaveMyData(); }, Dispatcher);
        _myDataTimer.Stop();
        _myDataTimer.Start();
    }

    private void OnMyDataCommit(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _myDataTimer?.Stop();
        SaveMyData();
    }

    private void SaveMyData()
    {
        var d = new PersonalData();
        foreach (var (box, list) in MyFields(d))
            list.AddRange(box.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Distinct());
        S.MyData = d;
        Commit();
    }

    private void OnMeldCommit(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.MeldEnabled = MeldEnabled.IsChecked == true;
        S.MeldActivateOnStream = MeldOnStream.IsChecked == true;
        S.MeldActivateOnRecord = MeldOnRecord.IsChecked == true;
        Commit();
    }

    private void OnCopyMaskUrl(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(MaskUrl.Text); ((Button)sender).Content = "Kopiert ✓"; }
        catch { MaskUrl.SelectAll(); MaskUrl.Focus(); }
    }

    private void BuildMonitorChoice()
    {
        MonitorPanel.Children.Clear();
        var screens = System.Windows.Forms.Screen.AllScreens;
        int n = 1;
        foreach (var sc in screens)
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("Segment"), GroupName = "StreamMonitor", Tag = sc.DeviceName,
                Content = $"Bildschirm {n++}{(sc.Primary ? " (Haupt)" : "")} · {sc.Bounds.Width}×{sc.Bounds.Height}",
                IsChecked = S.StreamMonitor == sc.DeviceName || (string.IsNullOrEmpty(S.StreamMonitor) && sc.Primary),
            };
            rb.Checked += (_, _) =>
            {
                if (_loading) return;
                S.StreamMonitor = sc.Primary ? null : (string)rb.Tag;
                Commit();
            };
            MonitorPanel.Children.Add(rb);
        }
    }

    private void OnStreamingAppCommit(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.StreamingAppsWhenRunning = _streamingApps.Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
        Commit();
    }

    private void OnDelayChecked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string tag }) return;
        S.ObsSafetyDelayMs = int.Parse(tag, CultureInfo.InvariantCulture);
        Commit();
    }

    private void OnAccuracyChecked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string tag }) return;
        S.OcrScale = double.Parse(tag, CultureInfo.InvariantCulture);
        Commit();
    }

    private void OnColor(object sender, RoutedEventArgs e)
    {
        S.BarColor = (string)((Button)sender).Tag;
        UpdateColorSelection();
        Commit();
    }

    private void OnModeChecked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppRef.SetMode(ModeOn.IsChecked == true ? ActivationMode.On : ModeOff.IsChecked == true ? ActivationMode.Off : ActivationMode.Automatic);
    }

    private void OnTargetChecked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.Target = TargetObs.IsChecked == true ? RedactionTarget.Obs : TargetBoth.IsChecked == true ? RedactionTarget.Both : RedactionTarget.Screen;
        // OBS gewählt, aber nicht eingerichtet: gleich zur OBS-Seite führen
        if (S.Target != RedactionTarget.Screen && !S.ObsEnabled)
        {
            S.ObsEnabled = true;
            _loading = true; ObsEnabled.IsChecked = true; _loading = false;
        }
        Commit();
        OnStatusChanged();
    }

    private void OnPower(object sender, RoutedEventArgs e)
    {
        AppRef.SetMode(PowerButton.IsChecked == true ? ActivationMode.On : ActivationMode.Off);
    }

    private void OnHotkeyKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;
        if (key is Key.Back or Key.Delete) { S.Hotkey = ""; Hotkey.Text = ""; Commit(); return; }
        var parts = new List<string>();
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        if (parts.Count == 0 && key is not (>= Key.F1 and <= Key.F24)) return; // einzelne Taste ohne Strg/Alt wäre zu leicht versehentlich
        parts.Add(key.ToString());
        S.Hotkey = string.Join("+", parts);
        Hotkey.Text = S.Hotkey;
        Commit();
        OnStatusChanged();
    }

    // ---------------- Apps & Websites ----------------

    private void OnAddApp(object sender, RoutedEventArgs e) => OpenPicker(PickerMode.Apps);
    private void OnAddWebsite(object sender, RoutedEventArgs e) => OpenPicker(PickerMode.Websites);

    private void OpenPicker(PickerMode mode)
    {
        var picker = new AppPickerWindow(mode) { Owner = this };
        if (picker.ShowDialog() != true || picker.Result == null) return;
        var t = picker.Result;
        bool exists = S.Triggers.Any(x => x.Kind == t.Kind && string.Equals(x.Match, t.Match, StringComparison.OrdinalIgnoreCase));
        if (!exists) S.Triggers.Add(t);
        RebuildTriggerRows();
        Commit();
    }

    private void OnRemoveTrigger(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is not TriggerRow row) return;
        S.Triggers.Remove(row.Entry);
        RebuildTriggerRows();
        Commit();
    }

    // ---------------- Navigation ----------------

    private void OnNav(object sender, RoutedEventArgs e)
    {
        if (PageStart == null || sender is not RadioButton { Tag: string page }) return;
        foreach (var p in new FrameworkElement[] { PageStart, PageMine, PageTriggers, PageWhat, PageObs, PageSettings })
            p.Visibility = p.Name == page ? Visibility.Visible : Visibility.Collapsed;
        Scroller.ScrollToTop();
    }

    // ---------------- Fotos (für README und Vorschau) ----------------

    /// <summary>Zeigt jede Seite einmal und speichert sie als PNG (2-fache Auflösung). Wird mit --screenshots gestartet.</summary>
    public async Task SaveScreenshotsAsync(string folder)
    {
        System.IO.Directory.CreateDirectory(folder);
        ErrorText.Visibility = Visibility.Collapsed;
        var root = (FrameworkElement)Content;
        if (root is Panel panel) panel.Background = (Brush)FindResource("Bg");

        var navs = new List<RadioButton>();
        void Walk(DependencyObject d)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
            {
                if (child is RadioButton { GroupName: "Nav" } rb) navs.Add(rb);
                Walk(child);
            }
        }
        Walk(this);

        int i = 1;
        foreach (var nav in navs)
        {
            nav.IsChecked = true;
            RefreshDashboard();
            OnStatusChanged();
            ErrorText.Visibility = Visibility.Collapsed;
            await Task.Delay(600);
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            root.UpdateLayout();

            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)(root.ActualWidth * 2), (int)(root.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var file = System.IO.File.Create(System.IO.Path.Combine(folder, $"{i++:00}-{nav.Tag}.png"));
            enc.Save(file);
        }
    }

    // ---------------- Updates ----------------

    private async void OnCheckUpdate(object sender, RoutedEventArgs e)
    {
        UpdateStatus.Text = "Suche …";
        UpdateStatus.Text = await AppRef.CheckForUpdateAsync(interactive: true);
        OnStatusChanged();
    }

    private async void OnInstallUpdate(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "Lade herunter …";
        var progress = new Progress<double>(p => UpdateButton.Content = $"Lade herunter … {p:P0}");
        try { await AppRef.InstallUpdateAsync(progress); }
        catch (Exception ex)
        {
            UpdateButton.IsEnabled = true;
            UpdateButton.Content = "Update installieren";
            MessageBox.Show(this, ex.Message, "Update", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------------- Status ----------------

    private void OnStatusChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnStatusChanged); return; }
        var c = AppRef.Controller;
        bool active = c.IsActive;

        _loading = true;
        PowerButton.IsChecked = active;
        ModeOn.IsChecked = c.Mode == ActivationMode.On;
        ModeAuto.IsChecked = c.Mode == ActivationMode.Automatic;
        ModeOff.IsChecked = c.Mode == ActivationMode.Off;
        _loading = false;

        StatusTitle.Text = active ? "Streamer Mode ist an" : "Streamer Mode ist aus";
        var reason = c.Reason;
        if (active && AppRef.Engine.Output.Length > 0) reason += " · schwärzt " + AppRef.Engine.Output;
        StatusReason.Text = char.ToUpper(reason[0]) + reason[1..] + ".";

        Chips.Children.Clear();
        if (!string.IsNullOrEmpty(S.Hotkey)) AddChip("Tastenkürzel " + S.Hotkey.Replace("Ctrl", "Strg").Replace("Shift", "Umschalt"), "Muted");
        if (S.ObsEnabled) AddChip(AppRef.ObsConnected ? "OBS verbunden" : "OBS nicht verbunden", AppRef.ObsConnected ? "Ok" : "Warn");
        if (active && S.SuppressNotifications) AddChip("Benachrichtigungen stumm", "Ok");
        AddChip(S.MyData.Count == 0 ? "Meine Daten noch leer – bitte eintragen" : $"{S.MyData.Count} eigene Daten geschützt",
            S.MyData.Count == 0 ? "Warn" : "Ok");

        MeldStatusText.Text = AppRef.MeldStatus;
        MeldDot.Fill = (Brush)FindResource(AppRef.MeldConnected ? "Ok" : "Muted");
        if (AppRef.MaskPage is { } page)
        {
            MaskUrl.Text = page.Url;
            int clients = page.ClientCount;
            PageStatus.Text = page.Error ?? (clients == 0 ? "Noch keine Browser-Ebene verbunden"
                : clients == 1 ? "1 Browser-Ebene verbunden – bereit" : $"{clients} Browser-Ebenen verbunden – bereit");
            PageDot.Fill = (Brush)FindResource(page.Error != null ? "Warn" : clients > 0 ? "Ok" : "Muted");
        }
        else { MaskUrl.Text = ""; PageStatus.Text = "Browser-Ebene ist ausgeschaltet"; }
        if (S.MeldEnabled && AppRef.MeldConnected) AddChip("Meld verbunden", "Ok");
        if ((AppRef.MaskPage?.ClientCount ?? 0) > 0) AddChip("Browser-Ebene verbunden", "Ok");

        ObsStatus.Text = AppRef.ObsStatus;
        ObsDot.Fill = (Brush)FindResource(AppRef.ObsConnected ? "Ok" : S.ObsEnabled ? "Warn" : "Muted");

        if (S.Target == RedactionTarget.Obs && !AppRef.StreamCanMask)
        {
            TargetHint.Text = AppRef.ObsConnected
                ? "OBS ist verbunden, aber in der aktuellen Szene gibt es keine „Bildschirmaufnahme“. Bis dahin wird sicherheitshalber auf dem Bildschirm geschwärzt."
                : "Weder OBS noch eine Browser-Ebene (Meld & Co.) ist verbunden – siehe Seite „Streaming“. Bis dahin wird sicherheitshalber auf dem Bildschirm geschwärzt.";
            TargetHint.Visibility = Visibility.Visible;
        }
        else TargetHint.Visibility = Visibility.Collapsed;

        var errors = new[] { AppRef.Engine.LastError, AppRef.HotkeyError }.Where(x => !string.IsNullOrEmpty(x)).ToList();
        ErrorText.Text = string.Join(Environment.NewLine, errors);
        ErrorText.Visibility = errors.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (AppRef.AvailableUpdate is { } upd)
        {
            UpdateButton.Visibility = Visibility.Visible;
            if (UpdateButton.IsEnabled) UpdateButton.Content = $"Update auf {upd.Version} installieren";
        }
        else UpdateButton.Visibility = Visibility.Collapsed;
    }

    // ---------------- Dashboard ----------------

    private void RefreshDashboard()
    {
        var engine = AppRef.Engine;
        var (total, byCat, avgMs, activeToday, events) = engine.Stats.Snapshot();

        StatTotal.Text = total.ToString(CultureInfo.CurrentCulture);
        StatNow.Text = engine.IsRunning ? engine.Stats.CurrentBars.ToString(CultureInfo.CurrentCulture) : "–";
        StatSpeed.Text = avgMs is { } ms ? $"{ms:0} ms" : "–";
        StatActive.Text = activeToday.TotalHours >= 1
            ? $"{(int)activeToday.TotalHours} h {activeToday.Minutes} min"
            : $"{activeToday.Minutes} min";

        CategoryBars.Children.Clear();
        int max = byCat.Count > 0 ? byCat.Max(b => b.Count) : 1;
        foreach (var (cat, count) in byCat.Take(6))
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = new TextBlock { Text = cat.DisplayName(), FontSize = 13 };
            var num = new TextBlock { Text = count.ToString(CultureInfo.CurrentCulture), FontSize = 13, Foreground = (Brush)FindResource("Muted") };
            Grid.SetColumn(num, 1);
            row.Children.Add(label);
            row.Children.Add(num);
            var track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = (Brush)FindResource("Card2"), Margin = new Thickness(0, 0, 0, 4) };
            var bar = new Border
            {
                Height = 6, CornerRadius = new CornerRadius(3), Background = (Brush)FindResource("Accent"),
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            track.Child = bar;
            track.SizeChanged += (_, _) => bar.Width = Math.Max(6, track.ActualWidth * count / max);
            var stack = new StackPanel();
            stack.Children.Add(row);
            stack.Children.Add(track);
            CategoryBars.Children.Add(stack);
        }
        CategoryEmpty.Visibility = byCat.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        string key = string.Join("|", events.Select(e => e.Time.Ticks + e.Text));
        if (key != _lastEventsKey)
        {
            _lastEventsKey = key;
            EventList.Children.Clear();
            foreach (var ev in events.Take(7))
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var dot = new Ellipse
                {
                    Width = 8, Height = 8, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                    Fill = (Brush)FindResource(ev.Icon switch { "on" => "Ok", "off" => "Muted", _ => "Accent" }),
                };
                var time = new TextBlock { Text = ev.Time.ToString("HH:mm", CultureInfo.CurrentCulture), FontSize = 12.5, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(10, 0, 0, 0) };
                DockPanel.SetDock(dot, Dock.Left);
                DockPanel.SetDock(time, Dock.Right);
                row.Children.Add(dot);
                row.Children.Add(time);
                row.Children.Add(new TextBlock { Text = ev.Text, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
                EventList.Children.Add(row);
            }
            EventEmpty.Visibility = events.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OnDesktopShortcut(object sender, RoutedEventArgs e)
    {
        Shortcuts.CreateDesktop();
        MessageBox.Show(this, "Die Verknüpfung „Streamer Mode“ liegt jetzt auf deinem Desktop.", "Streamer Mode",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void AddChip(string text, string colorKey)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = (Brush)FindResource(colorKey), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = text, FontSize = 13 });
        Chips.Children.Add(new Border { Style = (Style)FindResource("Chip"), Child = panel });
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        Commit(); // ungespeicherte Texte übernehmen
        e.Cancel = true; // Fenster nur verstecken, die App läuft im Infobereich weiter
        Hide();
    }
}
