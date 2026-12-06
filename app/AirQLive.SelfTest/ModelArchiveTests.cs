using AirQLive.Core.Research;

internal static class ModelArchiveTests
{
    public static void Run(Action<bool, string> check)
    {
        var start = new DateTimeOffset(2026, 9, 20, 0, 0, 0, TimeSpan.FromHours(2));
        var day = DateOnly.FromDateTime(start.DateTime);
        var rows = Enumerable.Range(0, 300).SelectMany(m => Enumerable.Range(0, 6).Select(s =>
            new ResearchSample(start.AddMinutes(m).AddSeconds(s * 10),
                [700 + 20 * Math.Sin(m * .3), 4 + Math.Sin(m * .2), 6 + Math.Cos(m * .1),
                 100 + Math.Sin(m * .4), 24 + .1 * Math.Cos(m * .2), 45 + Math.Sin(m * .1)], true))).ToList();
        var current = ResearchAnalysis.Analyze(rows, day, asOf: start.AddDays(1));
        var legacyModel = current.DailyModel! with { Version = ResearchAnalysis.TrendVersion, Id = "old-v4",
            RoomModel = null, TrendCalibration = null, RoomCalibration = null, TrendCenter = null,
            TrainingEnd = null, CalibrationStart = null, PurgeMinutes = 0, Threshold = .65 };
        var legacy = ResearchAnalysis.Analyze(rows, day, asOf: start.AddDays(1), frozenModel: legacyModel);
        var dir = Path.Combine(Path.GetTempPath(), "AirQ-model-archive-" + Guid.NewGuid().ToString("N"));
        try
        {
            ResearchReport.Write(legacy, dir);
            var stem = $"tagesbericht_{day:yyyy-MM-dd}";
            var original = new[] { ".html", ".json", ".csv" }.ToDictionary(ext => ext, ext => File.ReadAllBytes(Path.Combine(dir, stem + ext)));
            var oldModelFile = Path.Combine(dir, "modelle", $"tagesmodell_{day:yyyy-MM-dd}.json");
            var oldModelBytes = File.ReadAllBytes(oldModelFile);
            check(ResearchReport.LoadModel(dir, day)!.Id == legacyModel.Id && ResearchReport.LoadModel(dir, day, currentOnly: true) is null,
                "Neue Auswertung lädt kein älteres Tagesmodell als aktuelles Lernverfahren");
            ResearchReport.Write(current, dir);
            var archive = Path.Combine(dir, "archiv-vor-" + ResearchAnalysis.Version);
            check(original.All(pair => File.ReadAllBytes(Path.Combine(archive, stem + pair.Key)).SequenceEqual(pair.Value)) &&
                File.ReadAllBytes(oldModelFile).SequenceEqual(oldModelBytes),
                "Methodenwechsel bewahrt frühere HTML-, CSV-, JSON-Berichte und Modell bytegenau");
            check(ResearchReport.LoadModel(dir, day)!.Id == current.ModelId && ResearchReport.LoadModel(dir, day, currentOnly: true)!.Id == current.ModelId,
                "Neues Raumgedächtnis ist sofort aktiv und besitzt getrennte Tagesmodellablage");
            ResearchReport.Write(current, dir);
            check(original.All(pair => File.ReadAllBytes(Path.Combine(archive, stem + pair.Key)).SequenceEqual(pair.Value)) &&
                File.ReadAllText(Path.Combine(dir, stem + ".html")).Contains("archiv-vor-" + ResearchAnalysis.Version),
                "Wiederholtes Auswerten verändert Archiv nicht und verlinkt die frühere Fassung");
            var outputBefore = new[] { ".html", ".json", ".csv" }.ToDictionary(ext => ext, ext => File.ReadAllBytes(Path.Combine(dir, stem + ext)));
            var changed = rows.Select(r => r with { Values = [r.Values[0] + 20, r.Values[1], r.Values[2], r.Values[3], r.Values[4], r.Values[5]] });
            var replacement = ResearchAnalysis.Analyze(changed, day, asOf: start.AddDays(1));
            var rejected = false;
            try { ResearchReport.Write(replacement, dir); }
            catch (InvalidOperationException) { rejected = true; }
            check(rejected && outputBefore.All(pair => File.ReadAllBytes(Path.Combine(dir, stem + pair.Key)).SequenceEqual(pair.Value)),
                "Anderes Modell derselben Tagesversion wird vor jeder Änderung am bestehenden Bericht abgewiesen");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
