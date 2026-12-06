using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace AirQLive.Core.Research;

public sealed record ResearchSample(DateTimeOffset Time, double?[] Values, bool Fresh, bool Demo = false, bool Suspect = false);
public sealed record MinuteSample(DateTimeOffset Time, double?[] Values, int Count, bool Eligible, string Exclusion);
public sealed record Observation(DateTimeOffset Start, DateTimeOffset End, bool Unusual, string Note, DateTimeOffset SavedAt);
public sealed record EvaluatedMinute(MinuteSample Minute, double[]? Change, bool? Rule, double? Score, bool? Ml, bool? Label,
    string Reason, string? MlExplanation = null, PossibleEvent? EventHint = null, double[]? ModelInput = null,
    ModelInsight? Insight = null);
public sealed record ModelInsight(string DetectionKind, string LearnedComparison, DateTimeOffset? SimilarTime,
    double TrendUnusualness, double StateUnusualness, int[]? ImportantFeatures = null);
public sealed record Accuracy(int TruePositive, int FalsePositive, int FalseNegative, int TrueNegative)
{
    public double? Precision => TruePositive + FalsePositive == 0 ? null : (double)TruePositive / (TruePositive + FalsePositive);
    public double? Recall => TruePositive + FalseNegative == 0 ? null : (double)TruePositive / (TruePositive + FalseNegative);
    public double? F1 => 2 * TruePositive + FalsePositive + FalseNegative == 0 ? null
        : 2.0 * TruePositive / (2 * TruePositive + FalsePositive + FalseNegative);
}
public sealed class ResearchResult
{
    public ResearchSeries? Series { get; init; }
    public DailyResearchModel? DailyModel { get; init; }
    public string ModelVersion => DailyModel?.Version ?? ResearchAnalysis.Version;
    public int TrainingMinutes => DailyModel?.TrainingMinutes ?? 0;
    public int CalibrationMinutes => DailyModel?.CalibrationMinutes ?? 0;
    public DateOnly Day { get; init; }
    public DateTimeOffset GeneratedAt { get; init; }
    public List<EvaluatedMinute> Minutes { get; init; } = new();
    public List<Observation> Observations { get; init; } = new();
    public string ModelStatus { get; init; } = "";
    public string? ModelId { get; init; }
    public double? Threshold { get; init; }
    public DateTimeOffset? BaselineStart { get; init; }
    public DateTimeOffset? BaselineEnd { get; init; }
    public IsolationForest? Forest { get; init; }
    public int BaselineAvailable { get; init; }
    public int RawRows { get; init; }
    public int DemoRows { get; init; }
    public int MalformedRows { get; init; }
    public int SuspectRows { get; init; }
    public Accuracy RuleAccuracy => Measure(false);
    public Accuracy MlAccuracy => Measure(true);
    public int PairedCount => Minutes.Count(m => m.Rule.HasValue && m.Ml.HasValue);
    public int LabelledCount => Minutes.Count(m => m.Rule.HasValue && m.Ml.HasValue && m.Label.HasValue);
    private Accuracy Measure(bool ml)
    {
        var rows = Minutes.Where(m => m.Rule.HasValue && m.Ml.HasValue && m.Label.HasValue).ToArray();
        bool Pred(EvaluatedMinute m) => (ml ? m.Ml : m.Rule)!.Value;
        return new(rows.Count(m => Pred(m) && m.Label == true), rows.Count(m => Pred(m) && m.Label == false),
            rows.Count(m => !Pred(m) && m.Label == true), rows.Count(m => !Pred(m) && m.Label == false));
    }
}

public static class ResearchAnalysis
{
    public const string Version = "airq-research-6-quality-context";
    public const string ContextVersion = "airq-research-5-context";
    public const string TrendVersion = "airq-research-4-trends";
    public const string PreviousVersion = "airq-research-3-trends";
    public const string LegacyVersion = "airq-research-2-daily";
    public const int LearningWindowDays = 7;
    public static readonly string[] Keys = ["co2", "pm2_5", "pm10", "voc", "temperature_outside", "humidity_outside"];
    public static readonly string[] Names = ["CO₂", "PM2.5", "PM10", "VOC-Index", "Temperatur SEN55", "Feuchte SEN55"];
    public static readonly string[] Units = ["ppm", "µg/m³", "µg/m³", "Index", "°C", "% rF"];
    public static readonly string[] PreviousModelFeatures = Keys.Select(k => "delta_1min_" + k)
        .Concat(Keys.Select(k => "delta_5min_" + k)).ToArray();
    public static readonly string[] ModelFeatures = PreviousModelFeatures
        .Concat(Keys.Select(k => "delta_15min_" + k)).ToArray();
    public static readonly double[] RuleLimits = [200, 10, 15, 30, 1, 5];
    public const int TrainingCount = 120;
    public const int CalibrationCount = 60;
    public const int BaselineCount = TrainingCount + CalibrationCount;
    public const int PurgeMinutes = 15;
    public const int MinimumWindowPatterns = BaselineCount + PurgeMinutes;

    // Empirical mid-ranks preserve the ability to exceed a tied/constant
    // calibration channel. They are unusualness ranks, never probabilities.
    public static double CalibrationRank(double value, IReadOnlyList<double> calibration)
    {
        if (!double.IsFinite(value) || calibration.Count == 0 || calibration.Any(x => !double.IsFinite(x)))
            throw new ArgumentException("Ungültige Kalibrierungswerte.");
        var lower = 0;
        var tied = 0;
        foreach (var reference in calibration)
        {
            var tolerance = 1e-10 * Math.Max(1, Math.Max(Math.Abs(value), Math.Abs(reference)));
            if (Math.Abs(value - reference) <= tolerance) tied++;
            else if (reference < value) lower++;
        }
        return (lower + 0.5 * tied) / calibration.Count;
    }

    public static double CalibrateCombinedThreshold(IReadOnlyList<double> trends, IReadOnlyList<double> states)
    {
        if (trends.Count < CalibrationCount || trends.Count != states.Count)
            throw new ArgumentException("Mindestens 60 gepaarte Kalibrierungsminuten nötig.");
        var combined = trends.Select((value, i) => Math.Max(CalibrationRank(value, trends), CalibrationRank(states[i], states)))
            .Order().ToArray();
        return combined[(int)Math.Ceiling(0.95 * combined.Length) - 1];
    }

    /// <summary>
    /// Set the daily decision threshold using only chronologically held-out
    /// scores. The median/MAD cap limits contamination by a short event block.
    /// It does not estimate detection accuracy or event probabilities.
    /// </summary>
    public static double CalibrateThreshold(IReadOnlyList<double> scores)
    {
        if (scores.Count < 4 || scores.Any(s => !double.IsFinite(s)))
            throw new ArgumentException("Mindestens vier gültige Kalibrierungswerte nötig.", nameof(scores));
        var ordered = scores.Order().ToArray();
        static double Median(IReadOnlyList<double> sorted) => sorted.Count % 2 == 0
            ? (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2
            : sorted[sorted.Count / 2];
        var percentile = ordered[(int)Math.Ceiling(0.95 * ordered.Length) - 1];
        var median = Median(ordered);
        var deviations = ordered.Select(s => Math.Abs(s - median)).Order().ToArray();
        var mad = Median(deviations);
        return mad > 1e-6 ? Math.Min(percentile, median + 3 * mad) : percentile;
    }

    public static List<List<EvaluatedMinute>> AlertEpisodes(IReadOnlyList<EvaluatedMinute> minutes, bool mlOnly)
    {
        var episodes = new List<List<EvaluatedMinute>>();
        List<EvaluatedMinute>? current = null;
        DateTimeOffset? previous = null;
        var quiet = 0;
        foreach (var minute in minutes.OrderBy(m => m.Minute.Time))
        {
            if (!minute.Minute.Eligible || (previous.HasValue && minute.Minute.Time - previous.Value != TimeSpan.FromMinutes(1)))
            {
                current = null;
                quiet = 0;
            }
            previous = minute.Minute.Time;
            if (!minute.Minute.Eligible) continue;
            var alert = mlOnly ? minute.Ml == true : minute.Ml == true || minute.Rule == true;
            if (!alert)
            {
                if (++quiet > 1) current = null;
                continue;
            }
            if (current is null) { current = []; episodes.Add(current); }
            current.Add(minute);
            quiet = 0;
        }
        return episodes;
    }

    public static (List<ResearchSample> Rows, int Malformed) ReadData(string directory)
    {
        var rows = new List<ResearchSample>();
        var malformed = 0;
        if (!Directory.Exists(directory)) return (rows, malformed);
        foreach (var file in Directory.GetFiles(directory, "airq_*.csv").Order(StringComparer.Ordinal))
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var parser = new TextFieldParser(stream, Encoding.UTF8) { HasFieldsEnclosedInQuotes = true };
            parser.SetDelimiters(",");
            if (parser.EndOfData) continue;
            var header = parser.ReadFields()!;
            var indexes = header.Select((name, i) => (name: name.TrimStart('\uFEFF'), i)).ToDictionary(x => x.name, x => x.i);
            while (!parser.EndOfData)
            {
                string[] fields;
                try { fields = parser.ReadFields()!; }
                catch (MalformedLineException) { malformed++; continue; }
                string Field(string key) => indexes.TryGetValue(key, out var i) && i < fields.Length ? fields[i] : "";
                if (fields.Length != header.Length || !DateTimeOffset.TryParse(Field("received_timestamp"), CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var time)) { malformed++; continue; }
                var demo = Field("connection_status").Equals("Demo", StringComparison.OrdinalIgnoreCase) || Field("sensor_status") == "demo";
                var values = Keys.Select(key => double.TryParse(Field(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
                    && double.IsFinite(n) ? (double?)n : null).ToArray();
                // Invalid readings stay missing; never fill or replace with zero.
                for (var i = 0; i < values.Length; i++)
                    if (values[i] is { } v && ((i < 4 && v < 0) || (i == 0 && v == 0) || (i == 5 && (v < 0 || v > 100)))) values[i] = null;
                rows.Add(new(time, values, Field("sensor_status") == "normal" && Field("connection_status") == "Connected", demo));
            }
        }
        // Identical timestamps copied into multiple exports must not double weight a minute.
        return (ExcludeTruncatedHistory(rows.OrderBy(r => r.Time).DistinctBy(r => r.Time).ToList()), malformed);
    }

    private static List<ResearchSample> ExcludeTruncatedHistory(List<ResearchSample> rows)
    {
        // Earlier app versions could accept numeric prefixes from damaged
        // serial lines. Require a close value on BOTH sides, a one/two-digit
        // prefix of their integer part, and an immediate return. Sustained
        // changes and positive VOC peaks remain untouched. Keep raw CSV intact.
        for (var i = 1; i < rows.Count - 1; i++)
        {
            var before = rows[i - 1];
            var current = rows[i];
            var after = rows[i + 1];
            if (!before.Fresh || !current.Fresh || !after.Fresh ||
                before.Demo || current.Demo || after.Demo ||
                current.Time - before.Time > TimeSpan.FromSeconds(30) ||
                after.Time - current.Time > TimeSpan.FromSeconds(30)) continue;
            double?[]? cleaned = null;
            foreach (var feature in new[] { 3, 5 }) // VOC and outside humidity
            {
                if (before.Values[feature] is not { } left ||
                    current.Values[feature] is not { } center ||
                    after.Values[feature] is not { } right) continue;
                var close = feature == 3 ? Math.Max(3, Math.Max(left, right) * 0.03) : 0.25;
                if (center <= 0 || center > Math.Min(left, right) * 0.35 ||
                    Math.Abs(left - right) > close || center != Math.Truncate(center)) continue;
                var prefix = center.ToString("0", CultureInfo.InvariantCulture);
                var leftInteger = Math.Truncate(left).ToString("0", CultureInfo.InvariantCulture);
                var rightInteger = Math.Truncate(right).ToString("0", CultureInfo.InvariantCulture);
                if (prefix.Length >= Math.Min(leftInteger.Length, rightInteger.Length) ||
                    !leftInteger.StartsWith(prefix, StringComparison.Ordinal) ||
                    !rightInteger.StartsWith(prefix, StringComparison.Ordinal)) continue;
                cleaned ??= (double?[])current.Values.Clone();
                cleaned[feature] = null;
            }
            if (cleaned is not null) rows[i] = current with { Values = cleaned, Suspect = true };
        }
        return rows;
    }

    public static List<MinuteSample> Aggregate(IEnumerable<ResearchSample> source, DateTimeOffset asOf)
    {
        DateTimeOffset? segmentStart = null, previous = null;
        var rows = new List<(ResearchSample Row, bool Warm)>();
        foreach (var row in source.Where(r => !r.Demo && r.Time <= asOf).OrderBy(r => r.Time).DistinctBy(r => r.Time))
        {
            if (previous is null || row.Time - previous.Value > TimeSpan.FromSeconds(90)) segmentStart = row.Time;
            rows.Add((row, row.Time - segmentStart!.Value < TimeSpan.FromMinutes(15)));
            previous = row.Time;
        }
        return rows.GroupBy(x => x.Row.Time.ToUnixTimeSeconds() / 60).Select(group =>
        {
            var first = group.First().Row.Time;
            var time = DateTimeOffset.FromUnixTimeSeconds(group.Key * 60).ToOffset(first.Offset);
            var values = Enumerable.Range(0, Keys.Length).Select(i =>
            {
                var present = group.Where(x => x.Row.Fresh && x.Row.Values[i].HasValue).Select(x => x.Row.Values[i]!.Value).ToArray();
                return present.Length == 0 ? (double?)null : present.Average();
            }).ToArray();
            var complete = group.Count(x => x.Row.Fresh && x.Row.Values.All(v => v.HasValue));
            var exclusion = group.Any(x => x.Warm) ? "Aufwärmphase (15 min)"
                : complete < 3 || values.Any(v => !v.HasValue) ? "Zu wenige vollständige Messungen (mind. 3/min)" : "";
            return new MinuteSample(time, values, group.Count(), exclusion.Length == 0, exclusion);
        }).Where(m => m.Time.AddMinutes(1) <= asOf).ToList();
    }

    public static ResearchResult Analyze(IEnumerable<ResearchSample> source, DateOnly day, IEnumerable<Observation>? observations = null,
        DateTimeOffset? asOf = null, int malformed = 0, ResearchSeries? series = null, DailyResearchModel? frozenModel = null)
    {
        var now = asOf ?? DateTimeOffset.Now;
        var rows = source.Where(r => DateOnly.FromDateTime(r.Time.DateTime) <= day && r.Time <= now && (series is null || series.Contains(r.Time))).OrderBy(r => r.Time).ToList();
        var minutes = Aggregate(rows, now);
        var changes = new Dictionary<DateTimeOffset, double[]>();
        var trends = new Dictionary<DateTimeOffset, double[]>();
        var longTrends = new Dictionary<DateTimeOffset, double[]>();
        for (var i = 1; i < minutes.Count; i++)
            if (minutes[i].Eligible && minutes[i - 1].Eligible && minutes[i].Time - minutes[i - 1].Time == TimeSpan.FromMinutes(1))
                changes[minutes[i].Time] = minutes[i].Values.Select((v, j) => v!.Value - minutes[i - 1].Values[j]!.Value).ToArray();
        // A five-minute trend is available only after six consecutive valid
        // minutes. Never bridge a gap or the warm-up period with a model input.
        for (var i = 5; i < minutes.Count; i++)
        {
            if (!Enumerable.Range(i - 5, 6).All(j => minutes[j].Eligible) ||
                !Enumerable.Range(i - 4, 5).All(j => minutes[j].Time - minutes[j - 1].Time == TimeSpan.FromMinutes(1))) continue;
            var oneMinute = changes[minutes[i].Time];
            var fiveMinutes = minutes[i].Values.Select((v, j) => v!.Value - minutes[i - 5].Values[j]!.Value);
            trends[minutes[i].Time] = oneMinute.Concat(fiveMinutes).ToArray();
        }
        // The longer trend starts only after sixteen consecutive eligible
        // minutes. Gaps and warm-up samples cannot become a slow-change signal.
        for (var i = 15; i < minutes.Count; i++)
        {
            if (!Enumerable.Range(i - 15, 16).All(j => minutes[j].Eligible) ||
                !Enumerable.Range(i - 14, 15).All(j => minutes[j].Time - minutes[j - 1].Time == TimeSpan.FromMinutes(1))) continue;
            var shortTrend = trends[minutes[i].Time];
            var fifteenMinutes = minutes[i].Values.Select((v, j) => v!.Value - minutes[i - 15].Values[j]!.Value);
            longTrends[minutes[i].Time] = shortTrend.Concat(fifteenMinutes).ToArray();
        }
        var legacyModel = frozenModel?.Version == LegacyVersion;
        var previousModel = frozenModel?.Version == PreviousVersion;
        var modelInputs = legacyModel ? changes : previousModel ? trends : longTrends;
        // Daily learning uses only preceding days. Purging fifteen minutes
        // prevents overlapping raw observations across the 15-minute windows.
        var history = modelInputs.Where(x => DateOnly.FromDateTime(x.Key.DateTime) >= day.AddDays(-LearningWindowDays)
            && DateOnly.FromDateTime(x.Key.DateTime) < day).ToArray();
        var calibrationCount = Math.Clamp((int)Math.Ceiling(history.Length * 0.2), CalibrationCount, 720);
        var calibrationRows = history.TakeLast(calibrationCount).ToArray();
        var trainingRows = calibrationRows.Length == 0 ? []
            : history.Where(x => x.Key < calibrationRows[0].Key.AddMinutes(-PurgeMinutes)).ToArray();
        var bootstrap = trainingRows.Length < TrainingCount || calibrationRows.Length < CalibrationCount;
        var candidates = modelInputs.Where(x => DateOnly.FromDateTime(x.Key.DateTime) >= day.AddDays(-LearningWindowDays)).ToArray();
        if (bootstrap)
        {
            trainingRows = candidates.Take(TrainingCount).ToArray();
            calibrationRows = trainingRows.Length < TrainingCount ? [] : candidates
                .Where(x => x.Key > trainingRows[^1].Key.AddMinutes(PurgeMinutes)).Take(CalibrationCount).ToArray();
        }
        var baseline = trainingRows.Concat(calibrationRows).ToArray();
        var minuteByTime = minutes.ToDictionary(m => m.Time);
        double[] Levels(DateTimeOffset time) => minuteByTime[time].Values.Select(v => v!.Value).ToArray();
        IsolationForest? forest = null;
        double? threshold = null;
        string? modelId = null;
        DailyResearchModel? dailyModel = frozenModel;
        if (dailyModel is not null && ((dailyModel.Version != Version && dailyModel.Version != ContextVersion && dailyModel.Version != TrendVersion && dailyModel.Version != PreviousVersion && dailyModel.Version != LegacyVersion) ||
            dailyModel.Day != day || dailyModel.SeriesId != (series?.Id ?? "legacy")))
            throw new InvalidDataException("Gespeichertes Tagesmodell gehört nicht zu dieser Auswertung.");
        var status = $"Die KI lernt deinen Raum kennen: {trainingRows.Length} von 120 Lernminuten und {calibrationRows.Length} von 60 Prüfminuten. Dazwischen bleiben 15 Minuten Abstand.";
        if (dailyModel is null && trainingRows.Length >= TrainingCount && calibrationRows.Length >= CalibrationCount)
        {
            if (trainingRows.Select(x => string.Join(";", x.Value.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))).Distinct().Count() < 4)
                status = "Zu wenig Variation in der Lernphase. Messaufbau prüfen; noch keine ML-Bewertung.";
            else
            {
                forest = new();
                forest.Fit(trainingRows.Select(x => x.Value).ToArray());
                var room = LearnedRoomModel.Fit(trainingRows.Select(x => new RoomReference(x.Key, Levels(x.Key))).ToArray());
                var trendCalibration = calibrationRows.Select(x => forest.Score(x.Value)).ToArray();
                var roomCalibration = calibrationRows.Select(x => room.Distance(Levels(x.Key))).ToArray();
                var trendCenter = Enumerable.Range(0, ModelFeatures.Length).Select(i =>
                {
                    var sorted = trainingRows.Select(x => x.Value[i]).Order().ToArray();
                    return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
                }).ToArray();
                threshold = CalibrateCombinedThreshold(trendCalibration, roomCalibration);
                var signature = Version + "|" + (series?.Id ?? "legacy") + "|" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    + "|" + trainingRows.Length + "|" + calibrationRows.Length
                    + "|" + string.Join("|", baseline.Select(x => x.Key.ToString("O") + ":" +
                    string.Join(";", x.Value.Concat(Levels(x.Key)).Select(v => v.ToString("R", CultureInfo.InvariantCulture)))));
                modelId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(signature)))[..16];
                dailyModel = new(Version, day, series?.Id ?? "legacy", modelId, baseline[0].Key, baseline[^1].Key,
                    trainingRows.Length, calibrationRows.Length, bootstrap, threshold.Value, forest.SampleSize, forest.Trees,
                    room, trendCalibration, roomCalibration, trendCenter, trainingRows[^1].Key, calibrationRows[0].Key, PurgeMinutes);
            }
        }
        if (dailyModel is not null)
        {
            forest ??= dailyModel.Restore();
            threshold = dailyModel.Threshold;
            modelId = dailyModel.Id;
            status = $"Tagesmodell {day:dd.MM.yyyy}: {dailyModel.TrainingMinutes:N0} Trainingsminuten + {dailyModel.CalibrationMinutes:N0} getrennte Kalibrierungsminuten. "
                + (dailyModel.Bootstrap ? "Erstes Modell aus der Startphase; Bewertung erst danach. " : "Gelernt aus früheren Tagen (höchstens 7 Tage). ")
                + (dailyModel.Version == LegacyVersion
                    ? "Bisheriges Tagesmodell bleibt für diesen Tag fest. Die verbesserte Verlaufserkennung gilt für künftig neu erstellte Tagesmodelle."
                    : dailyModel.Version == PreviousVersion
                        ? "Prüft Änderungen über eine und fünf Minuten. Dieses Tagesmodell bleibt unverändert; künftig werden auch langsamere Entwicklungen geprüft."
                        : dailyModel.Version == TrendVersion
                            ? "Gespeichertes Verlaufsmodell: prüft eine, fünf und fünfzehn Minuten."
                            : $"Lernt typische Raumzustände und Veränderungen über eine, fünf und 15 Minuten. Raumgedächtnis: {dailyModel.RoomModel!.ReferenceCount} Vergleichsmuster. Für diesen Tag fest; lernt am nächsten Messtag weiter.");
        }
        var labels = (observations ?? []).OrderBy(o => o.SavedAt).ToList();
        var minuteIndex = minutes.Select((minute, index) => (minute.Time, index)).ToDictionary(x => x.Time, x => x.index);
        var evaluated = new List<EvaluatedMinute>();
        foreach (var minute in minutes.Where(m => DateOnly.FromDateTime(m.Time.DateTime) == day))
        {
            var delta = changes.GetValueOrDefault(minute.Time);
            var modelInput = modelInputs.GetValueOrDefault(minute.Time);
            var reasons = delta is null ? [] : Names.Where((_, i) => Math.Abs(delta[i]) > RuleLimits[i]).ToArray();
            var canScore = forest is not null && modelInput is not null && minute.Time > dailyModel!.BaselineEnd.AddMinutes(dailyModel.PurgeMinutes);
            double? score = null;
            ModelInsight? insight = null;
            var trendRank = 0.0;
            var stateRank = 0.0;
            if (canScore)
            {
                var trendScore = forest!.Score(modelInput!);
                if (dailyModel!.Version is Version or ContextVersion)
                {
                    trendRank = CalibrationRank(trendScore, dailyModel.TrendCalibration!);
                    stateRank = CalibrationRank(dailyModel.RoomModel!.Distance(Levels(minute.Time)), dailyModel.RoomCalibration!);
                    score = Math.Max(trendRank, stateRank);
                }
                else score = trendScore;
            }
            // A label must cover the entire minute; unlabelled is never assumed normal.
            var label = labels.LastOrDefault(o => o.Start <= minute.Time && o.End >= minute.Time.AddMinutes(1));
            var mlAlert = score is not null && score > threshold;
            string? explanation = null;
            PossibleEvent? eventHint = null;
            if (mlAlert)
            {
                if (dailyModel!.Version is Version or ContextVersion)
                {
                    (explanation, insight, eventHint) = ResearchExplanation.ForLearnedAlert(dailyModel, forest!,
                        Levels(minute.Time), modelInput!, trendRank, stateRank);
                }
                else
                {
                    explanation = ResearchExplanation.ForAlert(forest!, modelInput!, score!.Value);
                    eventHint = EventHypotheses.Suggest(minutes, minuteIndex[minute.Time]) ?? EventHypotheses.FromModelInput(modelInput);
                }
            }
            evaluated.Add(new(minute, delta, delta is null ? null : reasons.Length > 0, score,
                score is null ? null : mlAlert, label?.Unusual,
                delta is null ? (minute.Eligible ? "Keine gültige Vorgängerminute" : minute.Exclusion)
                    : reasons.Length > 0 ? string.Join(", ", reasons) : "Keine feste Änderungsschwelle überschritten",
                explanation, eventHint, modelInput, insight));
        }
        var daily = rows.Where(r => DateOnly.FromDateTime(r.Time.DateTime) == day).ToArray();
        return new ResearchResult { Series = series, DailyModel = dailyModel, Day = day, GeneratedAt = now, Minutes = evaluated,
            Observations = labels.Where(o => DateOnly.FromDateTime(o.Start.DateTime) == day).ToList(), ModelStatus = status,
            ModelId = modelId, Threshold = threshold, Forest = forest, BaselineAvailable = dailyModel is null ? baseline.Length : dailyModel.TrainingMinutes + dailyModel.CalibrationMinutes,
            BaselineStart = dailyModel?.BaselineStart ?? (baseline.Length == 0 ? null : baseline[0].Key),
            BaselineEnd = dailyModel?.BaselineEnd ?? (baseline.Length == 0 ? null : baseline[^1].Key),
            RawRows = daily.Length, DemoRows = daily.Count(r => r.Demo), MalformedRows = malformed,
            SuspectRows = daily.Count(r => r.Suspect) };
    }
}
