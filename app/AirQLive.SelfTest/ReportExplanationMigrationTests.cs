using System.Text.Json;
using AirQLive.Core.Research;

internal static class ReportExplanationMigrationTests
{
    public static void Run(Action<bool, string> check)
    {
        var tempRoot = Path.GetFullPath(Path.GetTempPath());
        var directory = Path.Combine(tempRoot, "AirQLive-ExplanationMigration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var start = new DateTimeOffset(2026, 9, 24, 8, 0, 0, TimeSpan.FromHours(2));
            var day = DateOnly.FromDateTime(start.DateTime);
            var stem = Path.Combine(directory, $"tagesbericht_{day:yyyy-MM-dd}");
            var htmlPath = stem + ".html";
            check(ResearchReport.NeedsRefresh(htmlPath),
                "Ein noch fehlender Tagesbericht wird für die neue Erklärungsversion erzeugt");

            const string oldHtml = "<html><body>Frühere Auswertung unverändert aufheben.</body></html>";
            const string oldCsv = "timestamp,ml_score\n2026-09-24T08:00:00+02:00,0.8\n";
            var oldMetadata = JsonSerializer.Serialize(new { Version = ResearchAnalysis.Version, ModelId = "fixed-before-update" });
            File.WriteAllText(htmlPath, oldHtml);
            File.WriteAllText(stem + ".csv", oldCsv);
            File.WriteAllText(stem + ".json", oldMetadata);
            var rawPath = Path.Combine(directory, "airq_2026-09-24.csv");
            const string rawData = "received_timestamp,co2\n2026-09-24T08:00:00+02:00,700\n";
            File.WriteAllText(rawPath, rawData);
            check(ResearchReport.NeedsRefresh(htmlPath),
                "Ein Bericht ohne Erklärungsversion wird trotz aktuellem ML-Modell als erneuerbar erkannt");

            var forest = new IsolationForest();
            forest.Fit(Enumerable.Range(0, 120).Select(i => Enumerable.Range(0, 18)
                .Select(f => Math.Sin(i * 0.3 + f) * 0.1).ToArray()).ToArray());
            var room = LearnedRoomModel.Fit(Enumerable.Range(0, 120)
                .Select(i => new RoomReference(start.AddMinutes(i), [700, 3, 4, 100, 22, 45])).ToArray());
            var calibration = Enumerable.Repeat(0.5, 60).ToArray();
            var model = new DailyResearchModel(ResearchAnalysis.Version, day, "migration-test", "fixed-before-update",
                start, start.AddMinutes(194), 120, 60, true,
                ResearchAnalysis.CalibrateCombinedThreshold(calibration, calibration), forest.SampleSize, forest.Trees,
                room, calibration, calibration, new double[18], start.AddMinutes(119), start.AddMinutes(135), 15);
            var modelDirectory = Path.Combine(directory, "modelle", ResearchAnalysis.Version);
            Directory.CreateDirectory(modelDirectory);
            var snapshot = Path.Combine(modelDirectory, $"tagesmodell_{day:yyyy-MM-dd}.json");
            var frozenBytes = JsonSerializer.Serialize(model);
            File.WriteAllText(snapshot, frozenBytes);
            var result = new ResearchResult
            {
                Day = day, GeneratedAt = start.AddHours(12), DailyModel = model, Forest = forest,
                ModelId = model.Id, Threshold = model.Threshold, BaselineStart = model.BaselineStart,
                BaselineEnd = model.BaselineEnd
            };
            ResearchReport.Write(result, directory);
            var archiveDirectory = Directory.GetDirectories(directory, "archiv-vor-" + ResearchReport.ReportVersion).Single();
            check(File.ReadAllText(Path.Combine(archiveDirectory, Path.GetFileName(htmlPath))) == oldHtml &&
                File.ReadAllText(Path.Combine(archiveDirectory, Path.GetFileName(stem + ".csv"))) == oldCsv &&
                File.ReadAllText(Path.Combine(archiveDirectory, Path.GetFileName(stem + ".json"))) == oldMetadata,
                "Neue Erklärungen bewahren frühere HTML-, CSV- und JSON-Auswertungen vollständig im Archiv");
            using (var metadata = JsonDocument.Parse(File.ReadAllText(stem + ".json")))
                check(metadata.RootElement.GetProperty("ReportVersion").GetString() == ResearchReport.ReportVersion &&
                    metadata.RootElement.GetProperty("Version").GetString() == ResearchAnalysis.Version &&
                    !ResearchReport.NeedsRefresh(htmlPath),
                    "Berichtsversion wird unabhängig von der unveränderten ML-Modellversion gespeichert");
            check(File.ReadAllText(snapshot) == frozenBytes && File.ReadAllText(rawPath) == rawData,
                "Die Aktualisierung von Erklärungen verändert weder eingefrorenes Tagesmodell noch Rohmessdaten");

            ResearchReport.Write(result, directory);
            check(File.ReadAllText(Path.Combine(archiveDirectory, Path.GetFileName(htmlPath))) == oldHtml &&
                File.ReadAllText(snapshot) == frozenBytes,
                "Wiederholtes Auswerten überschreibt weder ursprüngliche Berichtsarchive noch das Tagesmodell");

            File.WriteAllText(stem + ".json", "{unterbrochene Metadaten");
            check(ResearchReport.NeedsRefresh(htmlPath),
                "Beschädigte Versionsmetadaten werden beim Prüfen erkannt und nicht als aktueller Bericht behandelt");
            ResearchReport.Write(result, directory);
            check(!ResearchReport.NeedsRefresh(htmlPath) && File.ReadAllText(snapshot) == frozenBytes,
                "Ein beschädigter alter Berichtsindex blockiert die neue Auswertung nicht und verändert kein Tagesmodell");
        }
        finally
        {
            var resolved = Path.GetFullPath(directory);
            if (resolved.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(resolved).StartsWith("AirQLive-ExplanationMigration-", StringComparison.Ordinal))
                Directory.Delete(resolved, true);
        }
    }
}
