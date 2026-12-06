using Microsoft.Win32;
using System.IO;

namespace AirQLive.Services;

public static class AutoStartService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AirQLive";

    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            var executable = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "AirQLive.exe");
            key.SetValue(ValueName, $"\"{executable}\" --autostart");
        }
        else key.DeleteValue(ValueName, false);
    }
}
