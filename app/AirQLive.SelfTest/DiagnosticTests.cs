using AirQLive.Core.Services;

internal static class DiagnosticTests
{
    public static void Run(Action<bool, string> check)
    {
        var now = DateTimeOffset.Now;
        string Line(string status = "00000000", int statusError = 0, int rawError = 0, int nox = 12345, int voc = 32767, string model = "SEN55") =>
            $"[123][I][Sensor.cpp:134] logSEN55Diagnostics(): SEN55_DIAG: status=0x{status} status_error={statusError} raw_error={rawError} raw_nox={nox} raw_voc={voc} uptime_s=123 model={model} firmware=0.3.4-sen55-diag";
        var good = Sen55Diagnostics.Parse(Line(), now)!;
        check(good.Status == 0 && good.RawNox == 12345 && good.RawVoc == 32767 && !good.HasError,
            "SEN55-Diagnose: Status und Rohsignale korrekt gelesen");
        check(Sen55Diagnostics.Parse(Line("00000080"), now) is { GasError: true, HasError: true },
            "SEN55-Diagnose: Gasfehler-Bit 7 erkannt");
        check(Sen55Diagnostics.Parse(Line("000000F0"), now)!.DeviceSummary.Contains("Lüfterfehler") &&
            Sen55Diagnostics.Parse(Line("000000F0"), now)!.DeviceSummary.Contains("Laserfehler"), "SEN55-Diagnose: mehrere Fehler gleichzeitig dekodiert");
        check(Sen55Diagnostics.Parse(Line("00200000"), now) is { FanSpeedWarning: true, HasError: false }, "SEN55-Diagnose: Drehzahlwarnung von Fehler unterschieden");
        check(Sen55Diagnostics.Parse(Line("00080000"), now) is { Cleaning: true, HasError: false, GasError: false },
            "SEN55-Diagnose: Reinigung ist kein Gasfehler");
        check(Sen55Diagnostics.Parse(Line("80000000"), now) is { HasError: false, FanSpeedWarning: false, Cleaning: false },
            "SEN55-Diagnose: reservierte Bits ignoriert");
        check(Sen55Diagnostics.Parse(Line(statusError: 42), now)!.Status is null &&
            Sen55Diagnostics.Parse(Line(statusError: 42), now)!.GasSummary.StartsWith("Nicht geprüft"), "SEN55-Diagnose: Lesefehler niemals als Register null ausgegeben");
        check(Sen55Diagnostics.Parse(Line(rawError: 3), now) is { RawNox: null, RawVoc: null }, "SEN55-Diagnose: Rohdaten-Lesefehler liefert keine gültigen Ticks");
        check(Sen55Diagnostics.Parse(Line(nox: 32767, voc: 65535), now) is { RawNox: null, RawVoc: null },
            "SEN55-Diagnose: Start-/Fehlwert-Sentinels erkannt");
        check(!good.IsFresh(now.AddSeconds(31)) && good.IsFresh(now.AddSeconds(20)), "SEN55-Diagnose: alte Statusdaten verfallen");
        check(Sen55Diagnostics.Parse(Line(model: "SEN54"), now)!.GasSummary.Contains("nicht bestätigt"), "SEN55-Diagnose: anderes Sensormodell nicht als NOx-Erfolg bezeichnet");
        check(Sen55Diagnostics.Parse("SEN55_DIAG: status=0x0", now) is null && Sen55Diagnostics.Parse(Line("XYZ"), now) is null,
            "SEN55-Diagnose: unvollständige oder ungültige Zeilen verworfen");
        check(new AirQualityParser().Parse(Line(), now) is null, "SEN55-Diagnose: Diagnoseticks landen nicht in normalen Messwerten");
    }
}
