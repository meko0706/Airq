using System.Globalization;
using AirQLive.Core.Models;
using AirQLive.Core.Research;
using AirQLive.Core.Services;

internal static class SerialQualityTests
{
    public static void Run(Action<bool, string> check)
    {
        var parser = new AirQualityParser();
        var time = new DateTimeOffset(2026, 10, 2, 12, 0, 0, TimeSpan.FromHours(2));
        const string sen = "[ 7367][I][AirQUserDemo.ino:517] mainApp(): SEN55: " +
            "PM1.0=0.40 ug/m3, PM2.5=0.50 ug/m3, PM4.0=0.50 ug/m3, PM10=0.50 ug/m3, " +
            "VOC=82.00, NOx=nan, temperature_outside=27.65 C, humidity_outside=46.87 %";
        var valid = parser.Parse(sen, time);
        check(valid is not null && valid.Values[Metric.Voc] == 82 &&
            valid.Values[Metric.OutdoorHumidity] == 46.87,
            "Vollständige Firmware-Zeile bleibt lesbar");
        check(parser.Parse(sen.Replace("VOC=82.00", "VOC=8", StringComparison.Ordinal), time) is null &&
            parser.Parse(sen.Replace("humidity_outside=46.87", "humidity_outside=4", StringComparison.Ordinal), time) is null &&
            parser.Parse(sen[..sen.IndexOf(", NOx=", StringComparison.Ordinal)], time) is null,
            "Abgeschnittene VOC-, Feuchte- und Zeilenenden werden vor dem Zusammenführen verworfen");
        check(parser.Parse("SEN55: VOC=82garbage", time) is null &&
            parser.Parse("SEN55: VOC=82.", time) is null,
            "Parser akzeptiert keine numerischen Präfixe vor beschädigten Restzeichen");
        const string scd = "[ 7362][I][AirQUserDemo.ino:513] mainApp(): SCD40: " +
            "CO2=800 ppm, temperature_internal=25.00 C, humidity_internal=45.00 %";
        check(parser.Parse(scd, time)?.Values[Metric.Co2] == 800 &&
            parser.Parse(scd.Replace("humidity_internal=45.00", "humidity_internal=4", StringComparison.Ordinal), time) is null,
            "SCD40-Zeile verlangt ebenfalls vollständige Dezimalfelder");
        check(parser.Parse("SEN55: PM2.5=3.8, VOC=91, NOx=1", time)?.Values[Metric.Voc] == 91,
            "Alternative Sensorzeilen bleiben kompatibel");

        var directory = Path.Combine(Path.GetTempPath(), "AirQLive-SerialQuality-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            var csv = Path.Combine(directory, "airq_2026-10-02.csv");
            var voc = new[] { 82d, 82, 8, 83, 82, 300, 310, 82, 8, 8, 82, 82 };
            var humidity = new[] { 46.87, 46.87, 4, 46.87, 46.87, 46.87, 46.87, 46.87, 46.87, 46.87, 46.87, 46.87 };
            var lines = new List<string>
            {
                "received_timestamp,co2,pm2_5,pm10,voc,temperature_outside,humidity_outside,sensor_status,connection_status"
            };
            for (var i = 0; i < voc.Length; i++)
                lines.Add(string.Join(',',
                    $"\"{time.AddSeconds(i * 10):yyyy-MM-dd HH:mm:ss.fff zzz}\"", "800", "0.5", "0.5",
                    voc[i].ToString(CultureInfo.InvariantCulture), "27.65",
                    humidity[i].ToString(CultureInfo.InvariantCulture), "normal", "Connected"));
            File.WriteAllLines(csv, lines);

            var imported = ResearchAnalysis.ReadData(directory);
            var suspect = imported.Rows[2];
            check(imported.Malformed == 0 && imported.Rows.Count == voc.Length && suspect.Suspect &&
                suspect.Values[3] is null && suspect.Values[5] is null && suspect.Values[0] == 800,
                "Historischer einzelner Zahlenpräfix wird nur in der Auswertung als fehlend markiert");
            check(imported.Rows[5].Values[3] == 300 && imported.Rows[6].Values[3] == 310 &&
                imported.Rows[8].Values[3] == 8 && imported.Rows[9].Values[3] == 8 &&
                imported.Rows.Count(row => row.Suspect) == 1,
                "Echte kurze VOC-Spitzen und anhaltende niedrige Werte bleiben erhalten");
            check(File.ReadAllText(csv).Contains(",8,27.65,4,normal,Connected", StringComparison.Ordinal) &&
                ResearchAnalysis.Analyze(imported.Rows, new DateOnly(2026, 10, 2), asOf: time.AddMinutes(2)).SuspectRows == 1,
                "Roh-CSV bleibt unverändert und der Qualitätszähler zeigt den Ausschluss");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        var modelDirectory = Path.Combine(Path.GetTempPath(), "AirQLive-QualityModel-" + Guid.NewGuid().ToString("N"));
        try
        {
            var samples = new List<ResearchSample>();
            var modelStart = new DateTimeOffset(2026, 10, 2, 0, 0, 0, TimeSpan.FromHours(2));
            for (var minute = 0; minute < 340; minute++)
            {
                double?[] values = [700 + 30 * Math.Sin(minute * 0.12), 2 + 0.3 * Math.Sin(minute * 0.3),
                    3 + 0.4 * Math.Cos(minute * 0.2), 100 + 5 * Math.Sin(minute * 0.17),
                    23 + 0.1 * Math.Sin(minute * 0.09), 45 + 0.4 * Math.Cos(minute * 0.13)];
                for (var second = 0; second < 60; second += 10)
                    samples.Add(new(modelStart.AddMinutes(minute).AddSeconds(second), values, true));
            }
            var day = new DateOnly(2026, 10, 2);
            var current = ResearchAnalysis.Analyze(samples, day, asOf: modelStart.AddHours(7));
            var oldModel = current.DailyModel! with { Version = ResearchAnalysis.ContextVersion, Id = "previous-context-model" };
            var old = ResearchAnalysis.Analyze(samples, day, asOf: modelStart.AddHours(7), frozenModel: oldModel);
            check(current.Forest is not null && old.Forest is not null &&
                current.Minutes.Select(m => m.Score).SequenceEqual(old.Minutes.Select(m => m.Score)),
                "Gespeichertes v5-Raummodell bleibt mit derselben Bewertung lesbar");
            ResearchReport.Write(old, modelDirectory);
            var oldPath = Path.Combine(modelDirectory, "modelle", ResearchAnalysis.ContextVersion, $"tagesmodell_{day:yyyy-MM-dd}.json");
            check(ResearchReport.LoadModel(modelDirectory, day)?.Version == ResearchAnalysis.ContextVersion &&
                ResearchReport.LoadModel(modelDirectory, day, currentOnly: true) is null && File.Exists(oldPath),
                "Altes v5-Modell bleibt vor dem Qualitätsupdate getrennt gespeichert");
            ResearchReport.Write(current, modelDirectory);
            var newPath = Path.Combine(modelDirectory, "modelle", ResearchAnalysis.Version, $"tagesmodell_{day:yyyy-MM-dd}.json");
            check(File.Exists(oldPath) && File.Exists(newPath) &&
                ResearchReport.LoadModel(modelDirectory, day, currentOnly: true)?.Version == ResearchAnalysis.Version &&
                File.Exists(Path.Combine(modelDirectory, "archiv-vor-airq-research-6-quality-context", $"tagesbericht_{day:yyyy-MM-dd}.html")),
                "Bereinigtes v6-Modell ersetzt alte Bäume nicht und archiviert den früheren Bericht");
        }
        finally
        {
            if (Directory.Exists(modelDirectory)) Directory.Delete(modelDirectory, true);
        }
    }
}
