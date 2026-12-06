using System.Text.Json;

namespace AirQLive.Core.Research;

public sealed record ResearchSeries(string Id, string Name, DateTimeOffset Start, DateTimeOffset? End = null)
{
    public string DisplayName => Name + (End.HasValue ? " · abgeschlossen" : " · aktiv");
    public bool Contains(DateTimeOffset time) => time >= Start && (!End.HasValue || time < End.Value);
}

public static class ResearchSeriesStore
{
    public static List<ResearchSeries> Load(string root)
    {
        var path = Path.Combine(root, "messreihen.json");
        if (!File.Exists(path))
        {
            var initial = new List<ResearchSeries> { new("test-bisher", "Bisheriger Testlauf · Standort nicht festgelegt", DateTimeOffset.MinValue) };
            Save(root, initial);
            var oldLabels = Path.Combine(root, "beobachtungen.json");
            var target = DirectoryFor(root, initial[0]);
            Directory.CreateDirectory(target);
            if (File.Exists(oldLabels)) File.Copy(oldLabels, Path.Combine(target, "beobachtungen.json"), false);
            return initial;
        }
        var series = JsonSerializer.Deserialize<List<ResearchSeries>>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Messreihen-Datei ist leer.");
        if (series.Count == 0 || series.Count(s => s.End is null) != 1 || series.Select(s => s.Id).Distinct().Count() != series.Count)
            throw new InvalidDataException("Messreihen-Datei ist ungültig; vorhandene Daten wurden nicht verändert.");
        foreach (var s in series)
            if (s.Id.Length == 0 || s.Id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-') || string.IsNullOrWhiteSpace(s.Name) || s.End <= s.Start)
                throw new InvalidDataException("Ungültige Messreihe.");
        return series;
    }
    public static string DirectoryFor(string root, ResearchSeries series) => Path.Combine(root, "messreihen", series.Id);
    public static ResearchSeries Start(string root, string name, DateTimeOffset at)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
            throw new ArgumentException("Bitte einen Standortnamen mit 1 bis 100 Zeichen eintragen.");
        var series = Load(root);
        var index = series.FindIndex(s => s.End is null);
        if (at <= series[index].Start) throw new ArgumentException("Der neue Beginn muss nach dem bisherigen Beginn liegen.");
        series[index] = series[index] with { End = at };
        var next = new ResearchSeries(Guid.NewGuid().ToString("N"), name.Trim(), at);
        series.Add(next);
        Save(root, series);
        return next;
    }
    private static void Save(string root, List<ResearchSeries> series)
    {
        Directory.CreateDirectory(root);
        ResearchReport.AtomicWrite(Path.Combine(root, "messreihen.json"), JsonSerializer.Serialize(series, new JsonSerializerOptions { WriteIndented = true }));
    }
}

public sealed record DailyResearchModel(string Version, DateOnly Day, string SeriesId, string Id,
    DateTimeOffset BaselineStart, DateTimeOffset BaselineEnd, int TrainingMinutes, int CalibrationMinutes,
    bool Bootstrap, double Threshold, int SampleSize, List<IsolationForest.Node> Trees,
    LearnedRoomModel? RoomModel = null, double[]? TrendCalibration = null, double[]? RoomCalibration = null,
    double[]? TrendCenter = null, DateTimeOffset? TrainingEnd = null, DateTimeOffset? CalibrationStart = null,
    int PurgeMinutes = 0)
{
    public IsolationForest Restore()
    {
        var dimensions = Version == ResearchAnalysis.LegacyVersion ? 6
            : Version == ResearchAnalysis.PreviousVersion ? 12 : 18;
        if (!double.IsFinite(Threshold) || Threshold < 0 || Threshold > 1 ||
            TrainingMinutes < ResearchAnalysis.TrainingCount || CalibrationMinutes < ResearchAnalysis.CalibrationCount ||
            BaselineEnd < BaselineStart)
            throw new InvalidDataException("Ungültige Lern- oder Kalibrierungsdaten im Tagesmodell.");
        if (Version is ResearchAnalysis.Version or ResearchAnalysis.ContextVersion)
        {
            if (RoomModel is null || TrendCalibration is null || RoomCalibration is null || TrendCenter is null ||
                TrendCalibration.Length != CalibrationMinutes || RoomCalibration.Length != CalibrationMinutes ||
                TrendCenter.Length != 18 || TrendCenter.Any(x => !double.IsFinite(x)) ||
                TrendCalibration.Any(x => !double.IsFinite(x) || x < 0 || x > 1) ||
                RoomCalibration.Any(x => !double.IsFinite(x) || x < 0) ||
                TrainingEnd is null || CalibrationStart is null || TrainingEnd < BaselineStart ||
                CalibrationStart > BaselineEnd || CalibrationStart <= TrainingEnd.Value.AddMinutes(15) || PurgeMinutes != 15 ||
                RoomModel.References.Any(r => r.Time < BaselineStart || r.Time > TrainingEnd))
                throw new InvalidDataException("Das gespeicherte Raumgedächtnis oder seine zeitliche Trennung ist ungültig.");
            RoomModel.Validate();
            if (Math.Abs(Threshold - ResearchAnalysis.CalibrateCombinedThreshold(TrendCalibration, RoomCalibration)) > 1e-12)
                throw new InvalidDataException("Die gespeicherte KI-Schwelle passt nicht zur Kalibrierung.");
        }
        return IsolationForest.Restore(SampleSize, Trees, dimensions);
    }
}
