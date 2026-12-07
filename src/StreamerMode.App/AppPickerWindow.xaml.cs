using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using StreamerMode.App.Native;
using StreamerMode.App.Services;
using StreamerMode.Core.Detection;
using StreamerMode.Core.Settings;

namespace StreamerMode.App;

public enum PickerMode { Apps, Websites }

/// <summary>Auswahl einer App (mit Icons) oder einer Website.</summary>
public partial class AppPickerWindow : Window
{
    /// <summary>Websites, bei denen Streamer oft versehentlich etwas zeigen.</summary>
    private static readonly (string Name, string Match, bool Cover)[] SuggestedSites =
    {
        ("Gmail", "mail.google.com", false),
        ("Outlook im Web", "outlook.live.com", false),
        ("Outlook (Firma)", "outlook.office.com", false),
        ("GMX", "gmx.net", false),
        ("WEB.DE", "web.de", false),
        ("PayPal", "paypal.com", true),
        ("Amazon-Konto", "amazon.de/gp/css", true),
        ("Google-Passwörter", "passwords.google.com", true),
        ("Bitwarden", "vault.bitwarden.com", true),
        ("Sparkasse", "sparkasse.de", true),
        ("Online-Banking", "Online-Banking", true),
        ("Twitch-Dashboard", "dashboard.twitch.tv", false),
        ("YouTube Studio", "studio.youtube.com", false),
        ("Discord im Browser", "discord.com/channels", false),
        ("WhatsApp Web", "web.whatsapp.com", true),
        ("Google Maps", "google.com/maps", false),
    };

    private readonly PickerMode _mode;
    private List<InstalledApp> _apps = new();

    public TriggerEntry? Result { get; private set; }

    public AppPickerWindow(PickerMode mode)
    {
        InitializeComponent();
        _mode = mode;
        if (mode == PickerMode.Apps)
        {
            Title = "App hinzufügen";
            Heading.Text = "Welche App?";
            Intro.Text = "Klicke auf eine App. Sobald sie läuft, schaltet sich der Streamer Mode ein.";
            Search.Visibility = Visibility.Visible;
            Search.Tag = "Suchen …";
            Loaded += async (_, _) =>
            {
                Search.Focus();
                _apps = await Task.Run(AppCatalog.Load);
                Loading.Visibility = Visibility.Collapsed;
                ShowApps("");
            };
        }
        else
        {
            Title = "Website hinzufügen";
            Heading.Text = "Welche Website?";
            Intro.Text = "Gib eine Adresse ein (z. B. paypal.com) oder ein Wort aus dem Seitentitel (z. B. Online-Banking). Ist die Seite offen, wird sie geschwärzt.";
            WebsiteInput.Visibility = Visibility.Visible;
            ListLabel.Text = "Oder wähle einen Vorschlag";
            Loading.Visibility = Visibility.Collapsed;
            Loaded += (_, _) => WebsiteBox.Focus();
            foreach (var (name, match, cover) in SuggestedSites)
            {
                var tile = Tile(IconCache.Letter(name), name, match);
                _ = SetWebIconAsync(tile, match, name);
                tile.Click += (_, _) => Finish(new TriggerEntry
                {
                    Kind = TriggerKind.Website, Match = match, DisplayName = name, CoverWindow = cover,
                });
                Tiles.Children.Add(tile);
            }
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32Windows.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
    }

    private void ShowApps(string filter)
    {
        Tiles.Children.Clear();
        var list = _apps.Where(a => filter.Length == 0
                                    || a.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                                    || a.ProcessName.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        ListLabel.Text = list.Count == 0 ? "Nichts gefunden" : $"{list.Count} Apps";
        foreach (var app in list)
        {
            var tile = Tile(IconCache.ForApp(app.ExePath, app.Name), app.Name, app.ProcessName + ".exe");
            tile.Click += (_, _) => Finish(new TriggerEntry
            {
                Kind = TriggerKind.App, Match = app.ProcessName, DisplayName = app.Name, IconPath = app.ExePath,
            });
            Tiles.Children.Add(tile);
        }
    }

    private Button Tile(ImageSource icon, string name, string detail)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var img = new Image { Source = icon, Width = 40, Height = 40, Margin = new Thickness(0, 4, 0, 10) };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        panel.Children.Add(img);
        panel.Children.Add(new TextBlock
        {
            Text = name, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 130,
        });
        panel.Children.Add(new TextBlock
        {
            Text = detail, Style = (Style)FindResource("Sub"), FontSize = 11, TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, MaxWidth = 130,
        });
        return new Button
        {
            Style = (Style)FindResource("Ghost"), Content = panel, Width = 154, Height = 124,
            Margin = new Thickness(0, 0, 10, 10), Background = (Brush)FindResource("Card"), ToolTip = name,
        };
    }

    private static async Task SetWebIconAsync(Button tile, string match, string name)
    {
        var icon = await IconCache.ForWebsiteAsync(match, name);
        if (tile.Content is StackPanel { Children: [Image img, ..] }) img.Source = icon;
    }

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        if (_mode == PickerMode.Apps && Loading.Visibility != Visibility.Visible) ShowApps(Search.Text.Trim());
    }

    private void OnWebsiteKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnAddWebsite(sender, e);
    }

    private void OnAddWebsite(object sender, RoutedEventArgs e)
    {
        var text = WebsiteBox.Text.Trim();
        if (text.Length < 3) { WebsiteBox.Focus(); return; }
        var match = WebsiteMatcher.Normalize(text);
        var host = WebsiteMatcher.HostOf(text) ?? text;
        string name = host.Contains('.') ? char.ToUpper(WebsiteMatcher.SiteName(host)[0]) + WebsiteMatcher.SiteName(host)[1..] : text;
        Finish(new TriggerEntry { Kind = TriggerKind.Website, Match = host.Contains('.') ? match : text, DisplayName = name, CoverWindow = true });
    }

    private void Finish(TriggerEntry entry)
    {
        Result = entry;
        DialogResult = true;
    }
}
