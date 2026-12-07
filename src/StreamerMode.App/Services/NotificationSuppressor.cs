using Microsoft.Win32;
using StreamerMode.App.Native;
using StreamerMode.Core.Settings;

namespace StreamerMode.App.Services;

/// <summary>
/// Unterdrückt Windows-Benachrichtigungen (Popups unten rechts), solange der Streamer Mode aktiv ist,
/// und stellt danach den vorherigen Zustand wieder her.
///
/// Windows hat dafür keine offizielle Schnittstelle. Wir nutzen deshalb dieselben Schalter, die auch
/// die Einstellungen-App setzt:
///  1. Fokus-Assistent / „Nicht stören“ auf „Nur Alarme“ (über die Windows Notification Facility),
///  2. die Schalter „Benachrichtigungen von Apps“ in der Registry.
/// Der alte Zustand wird vor dem Ändern in den Einstellungen gespeichert, damit er auch nach einem
/// Absturz beim nächsten Start zurückgestellt wird.
/// </summary>
public sealed class NotificationSuppressor
{
    private const ulong WNF_SHEL_QUIETHOURS_ACTIVE_PROFILE_CHANGED = 0x0D83063EA3BF1C75;
    private const int ProfileAlarmsOnly = 2;

    private const string PushKey = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";
    private const string NocKey = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

    private readonly StreamerSettings _settings;

    public NotificationSuppressor(StreamerSettings settings) => _settings = settings;

    public bool IsSuppressing => _settings.PendingNotificationRestore != null;

    public void Suppress()
    {
        if (IsSuppressing) return;
        var state = new NotificationRestoreState
        {
            FocusAssistProfile = ReadFocusAssist(),
            ToastEnabled = ReadDword(PushKey, "ToastEnabled"),
            NocToastsEnabled = ReadDword(NocKey, "NOC_GLOBAL_SETTING_TOASTS_ENABLED"),
        };
        _settings.PendingNotificationRestore = state;
        SettingsStore.Save(_settings); // erst merken, dann ändern

        bool wnf = WriteFocusAssist(ProfileAlarmsOnly);
        WriteDword(PushKey, "ToastEnabled", 0);
        WriteDword(NocKey, "NOC_GLOBAL_SETTING_TOASTS_ENABLED", 0);
        BroadcastChange();
        Log.Write($"Benachrichtigungen unterdrückt (Fokus-Assistent gesetzt: {wnf})");
    }

    public void Restore()
    {
        var state = _settings.PendingNotificationRestore;
        if (state == null) return;

        WriteFocusAssist(state.FocusAssistProfile ?? 0);
        RestoreDword(PushKey, "ToastEnabled", state.ToastEnabled);
        RestoreDword(NocKey, "NOC_GLOBAL_SETTING_TOASTS_ENABLED", state.NocToastsEnabled);
        BroadcastChange();

        _settings.PendingNotificationRestore = null;
        SettingsStore.Save(_settings);
        Log.Write("Benachrichtigungen wiederhergestellt");
    }

    private static int? ReadFocusAssist()
    {
        try
        {
            ulong name = WNF_SHEL_QUIETHOURS_ACTIVE_PROFILE_CHANGED;
            var buf = new byte[4];
            int size = buf.Length;
            int status = Win32.NtQueryWnfStateData(ref name, IntPtr.Zero, IntPtr.Zero, out _, buf, ref size);
            if (status != 0) return null;
            return size >= 4 ? BitConverter.ToInt32(buf, 0) : 0;
        }
        catch { return null; }
    }

    private static bool WriteFocusAssist(int profile)
    {
        try
        {
            ulong name = WNF_SHEL_QUIETHOURS_ACTIVE_PROFILE_CHANGED;
            var buf = BitConverter.GetBytes(profile);
            return Win32.NtUpdateWnfStateData(ref name, buf, buf.Length, IntPtr.Zero, IntPtr.Zero, 0, 0) == 0;
        }
        catch (Exception ex)
        {
            Log.Write("Fokus-Assistent konnte nicht gesetzt werden: " + ex.Message);
            return false;
        }
    }

    private static int? ReadDword(string key, string value)
    {
        using var k = Registry.CurrentUser.OpenSubKey(key);
        return k?.GetValue(value) is int i ? i : null;
    }

    private static void WriteDword(string key, string value, int data)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(key);
            k.SetValue(value, data, RegistryValueKind.DWord);
        }
        catch (Exception ex) { Log.Write($"Registry {value}: {ex.Message}"); }
    }

    private static void RestoreDword(string key, string value, int? original)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(key);
            if (original is int v) k.SetValue(value, v, RegistryValueKind.DWord);
            else k.DeleteValue(value, throwOnMissingValue: false);
        }
        catch (Exception ex) { Log.Write($"Registry {value}: {ex.Message}"); }
    }

    private static void BroadcastChange()
    {
        Win32.SendMessageTimeout(Win32.HWND_BROADCAST, Win32.WM_SETTINGCHANGE, UIntPtr.Zero, "Notifications",
            Win32.SMTO_ABORTIFHUNG, 200, out _);
    }
}
