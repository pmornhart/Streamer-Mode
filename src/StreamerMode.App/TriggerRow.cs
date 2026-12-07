using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using StreamerMode.App.Services;
using StreamerMode.Core.Settings;

namespace StreamerMode.App;

/// <summary>Eine Zeile in der Liste „Apps &amp; Websites“.</summary>
public sealed class TriggerRow : INotifyPropertyChanged
{
    private readonly Action _changed;
    private ImageSource _icon;

    public TriggerRow(TriggerEntry entry, Action changed)
    {
        Entry = entry;
        _changed = changed;
        if (entry.Kind == TriggerKind.App)
            _icon = IconCache.ForApp(entry.IconPath, Name);
        else
        {
            _icon = IconCache.Letter(Name);
            _ = LoadWebIconAsync();
        }
    }

    public TriggerEntry Entry { get; }

    public string Name => Entry.DisplayName.Length > 0 ? Entry.DisplayName : Entry.Match;

    public string Detail => Entry.Kind == TriggerKind.App ? "App · " + Entry.Match + ".exe" : "Website · " + Entry.Match;

    public ImageSource Icon
    {
        get => _icon;
        private set { _icon = value; OnChanged(); }
    }

    public bool Activates
    {
        get => Entry.Activates;
        set { Entry.Activates = value; OnChanged(); _changed(); }
    }

    public bool CoverWindow
    {
        get => Entry.CoverWindow;
        set { Entry.CoverWindow = value; OnChanged(); _changed(); }
    }

    private async Task LoadWebIconAsync()
    {
        try { Icon = await IconCache.ForWebsiteAsync(Entry.Match, Name); } catch { }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnChanged([CallerMemberName] string? p = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
}
