using Microsoft.Win32;

namespace PadCast.Services;

/// <summary>"Start with Windows" via the current user's Run key. Nothing is added unless the user turns it on.</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PadCast";
    public const string Argument = "--autostart";

    private static string Command => $"\"{Environment.ProcessPath}\" {Argument}";

    public static bool IsEnabled()
    {
        if (AppPackage.IsPackaged) return AppPackage.StartupEnabled();
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string;
    }

    /// <summary>Adds or removes the entry. Returns false if the registry refused.</summary>
    public static bool Set(bool enabled)
    {
        if (AppPackage.IsPackaged) return true; // switched in Windows Settings (see SettingsWindow)
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(ValueName, Command);
            else if (key.GetValue(ValueName) != null) key.DeleteValue(ValueName);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Keeps the entry pointing at this exe if the user moved the PadCast folder.</summary>
    public static void Repair()
    {
        if (AppPackage.IsPackaged) return;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        if (key?.GetValue(ValueName) is string current && current != Command) Set(true);
    }
}
