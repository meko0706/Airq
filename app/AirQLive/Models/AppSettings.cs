using System.IO;

namespace AirQLive.Models;

public sealed class AppSettings
{
    public string SelectedPort { get; set; } = string.Empty;
    public int BaudRate { get; set; } = 115200;
    public bool AutoReconnect { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool StartMinimizedToTray { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool AlwaysOnTop { get; set; }
    public bool AutoStartLogging { get; set; } = true;
    public string LoggingFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AirQ", "Data");
    public string LoggingMode { get; set; } = "Täglich";
    public int UiUpdateRateMs { get; set; } = 500;
    public int DefaultChartMinutes { get; set; } = 15;
    public bool DefaultChartToday { get; set; }
    public int MaximumHistory { get; set; } = 21600;
    public string StartPage { get; set; } = "Dashboard";
    public bool DemoMode { get; set; }

    public AppSettings Normalize()
    {
        SelectedPort = SelectedPort?.Trim() ?? string.Empty;
        if (BaudRate is not (9600 or 19200 or 38400 or 57600 or 115200 or 230400)) BaudRate = 115200;
        MaximumHistory = Math.Clamp(MaximumHistory, 100, 100000);
        UiUpdateRateMs = Math.Clamp(UiUpdateRateMs, 100, 5000);
        if (DefaultChartMinutes is not (1 or 5 or 15 or 30 or 60)) DefaultChartMinutes = 15;
        if (StartPage is not ("Dashboard" or "Charts" or "Statistics" or "Project" or "Assistant" or "Diagnostics" or "Settings"))
            StartPage = "Dashboard";
        if (string.IsNullOrWhiteSpace(LoggingFolder))
            LoggingFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AirQ", "Data");
        if (!string.Equals(LoggingMode, "Session", StringComparison.OrdinalIgnoreCase)) LoggingMode = "Täglich";
        return this;
    }
}
