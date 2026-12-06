using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace AirQLive.Core.Research;

public static class ResearchReport
{
    public const string ReportVersion = "airq-report-7-quality";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static string N(double? x, string format = "0.##") => x?.ToString(format, CultureInfo.InvariantCulture) ?? "—";
    private static string NoDataScenario(ResearchResult result) => result.RawRows == 0
        ? "Möglich: Die Aufzeichnung für diesen Tag hat noch nicht begonnen oder das Gerät war nicht verbunden."
        : result.RawRows == result.DemoRows
            ? "Möglich: Bisher lief nur die Demo-Anzeige; echte Sensormessungen sind für diesen Tag noch nicht gespeichert."
        : "Möglich: Das Gerät befindet sich nach einem Start oder einer Unterbrechung noch in der Aufwärmphase, oder es fehlen vollständige Messungen.";
    private static bool IsContextModel(string version) => version is ResearchAnalysis.Version or ResearchAnalysis.ContextVersion;
    private static bool IsCurrentTrendModel(string version) => IsContextModel(version) || version == ResearchAnalysis.TrendVersion;
    private static bool IsFiveMinuteTrendModel(string version) => version == ResearchAnalysis.PreviousVersion;
    private static string ModelIntervals(string version) => version == ResearchAnalysis.LegacyVersion
        ? "eine Minute" : IsFiveMinuteTrendModel(version) ? "eine und fünf Minuten" : "eine, fünf und 15 Minuten";

    private static string InterpretationHtml(EpisodeInterpretation explanation, bool withLearning = true)
    {
        var text = $"<p><b>{E(explanation.Scenario)}</b></p>" +
            $"<p><span class='explanation-label'>Daran erkennt man das</span>{E(explanation.Evidence)}</p>" +
            $"<p><span class='explanation-label'>Andere Möglichkeit</span>{E(explanation.Alternative)}</p>" +
            $"<p class='muted'><span class='explanation-label'>Wie deutlich ist das Muster?</span>{E(explanation.Support)}</p>";
        if (withLearning)
            text += $"<details><summary>Vergleich mit früheren Messungen</summary><p class='muted'>{E(explanation.LearningHint)}</p></details>";
        return text;
    }

    public static IReadOnlyList<DayObservation> GetDailyObservations(ResearchResult result)
    {
        var minutes = result.Minutes.Where(m => m.Minute.Eligible && m.Minute.Values.All(v => v.HasValue))
            .ToDictionary(m => m.Minute.Time);
        bool Sustained(EvaluatedMinute start, EvaluatedMinute end, int feature)
        {
            if (!minutes.TryGetValue(end.Minute.Time.AddMinutes(-3), out var earlier)) return false;
            var total = end.Minute.Values[feature]!.Value - start.Minute.Values[feature]!.Value;
            var beforeEnd = earlier.Minute.Values[feature]!.Value - start.Minute.Values[feature]!.Value;
            return Math.Sign(total) == Math.Sign(beforeEnd) && Math.Abs(beforeEnd) >= Math.Abs(total) * 0.5;
        }
        bool DevelopedByMidpoint(EvaluatedMinute start, EvaluatedMinute end, int feature)
        {
            var midpointTime = start.Minute.Time.AddMinutes((end.Minute.Time - start.Minute.Time).TotalMinutes / 2);
            if (!minutes.TryGetValue(midpointTime, out var midpoint)) return false;
            var total = end.Minute.Values[feature]!.Value - start.Minute.Values[feature]!.Value;
            var halfway = midpoint.Minute.Values[feature]!.Value - start.Minute.Values[feature]!.Value;
            return Math.Sign(total) == Math.Sign(halfway) && Math.Abs(halfway) >= Math.Abs(total) * 0.35;
        }
        (EvaluatedMinute First, EvaluatedMinute Last)? BestWindow(int duration,
            Func<EvaluatedMinute, EvaluatedMinute, bool> fits,
            Func<EvaluatedMinute, EvaluatedMinute, double> strength)
        {
            (EvaluatedMinute First, EvaluatedMinute Last)? best = null;
            var bestStrength = double.NegativeInfinity;
            foreach (var end in minutes.Values)
            {
                var startTime = end.Minute.Time.AddMinutes(-duration);
                if (!minutes.TryGetValue(startTime, out var start) ||
                    !Enumerable.Range(1, duration - 1).All(i => minutes.ContainsKey(startTime.AddMinutes(i))) ||
                    !fits(start, end)) continue;
                var score = strength(start, end);
                if (score <= bestStrength) continue;
                best = (start, end);
                bestStrength = score;
            }
            return best;
        }

        var events = new List<DayObservation>();
        var freshAir = BestWindow(15,
            (a, b) => a.Minute.Values[0] - b.Minute.Values[0] >= 150 && a.Minute.Values[3] - b.Minute.Values[3] >= 20 && Sustained(a, b, 0),
            (a, b) => a.Minute.Values[0]!.Value - b.Minute.Values[0]!.Value);
        if (freshAir is { } air)
            events.Add(new(air.First.Minute.Time, air.Last.Minute.Time, "Luftaustausch möglich",
                $"CO₂ fiel von {N(air.First.Minute.Values[0], "0")} auf {N(air.Last.Minute.Values[0], "0")} ppm; der VOC-Index sank ebenfalls.",
                "Alternativ kommen eine Tür, eine Lüftungsanlage oder ein Ortswechsel des Geräts infrage."));

        var activity = BestWindow(30,
            (a, b) => b.Minute.Values[0] - a.Minute.Values[0] >= 150 &&
                (b.Minute.Values[3] - a.Minute.Values[3] >= 15 || b.Minute.Values[5] - a.Minute.Values[5] >= 0.5) &&
                Sustained(a, b, 0) && DevelopedByMidpoint(a, b, 0),
            (a, b) => b.Minute.Values[0]!.Value - a.Minute.Values[0]!.Value);
        if (activity is { } active)
            events.Add(new(active.First.Minute.Time, active.Last.Minute.Time, "Mehr Aktivität oder weniger Lüftung möglich",
                $"CO₂ stieg von {N(active.First.Minute.Values[0], "0")} auf {N(active.Last.Minute.Values[0], "0")} ppm; " +
                    (active.Last.Minute.Values[5] - active.First.Minute.Values[5] >= 0.5 ? "auch die Feuchte nahm zu." : "auch der VOC-Index nahm zu."),
                "Alternativ kann geringerer Luftaustausch den Anstieg erklären."));

        var particles = BestWindow(15,
            (a, b) => b.Minute.Values[1] - a.Minute.Values[1] >= 2 && b.Minute.Values[3] - a.Minute.Values[3] >= 30 && Sustained(a, b, 1),
            (a, b) => (b.Minute.Values[1]!.Value - a.Minute.Values[1]!.Value) * 50 +
                b.Minute.Values[3]!.Value - a.Minute.Values[3]!.Value);
        if (particles is { } source)
            events.Add(new(source.First.Minute.Time, source.Last.Minute.Time, "Zusätzliche Quelle in der Luft möglich",
                $"PM2.5 stieg von {N(source.First.Minute.Values[1], "0.0")} auf {N(source.Last.Minute.Values[1], "0.0")} µg/m³; " +
                    $"der VOC-Index von {N(source.First.Minute.Values[3], "0")} auf {N(source.Last.Minute.Values[3], "0")}.",
                "Alternativ kommen Spray, Reinigung oder Luft von draussen infrage."));
        // A long elevated state is useful context even when no change detector fires.
        List<EvaluatedMinute> longestHighCo2 = [], currentHighCo2 = [];
        foreach (var minute in minutes.Values.OrderBy(m => m.Minute.Time))
        {
            if (minute.Minute.Values[0] >= 1000 &&
                (currentHighCo2.Count == 0 || minute.Minute.Time - currentHighCo2[^1].Minute.Time == TimeSpan.FromMinutes(1)))
                currentHighCo2.Add(minute);
            else
            {
                if (currentHighCo2.Count > longestHighCo2.Count) longestHighCo2 = currentHighCo2;
                currentHighCo2 = minute.Minute.Values[0] >= 1000 ? [minute] : [];
            }
        }
        if (currentHighCo2.Count > longestHighCo2.Count) longestHighCo2 = currentHighCo2;
        if (longestHighCo2.Count >= 30)
            events.Add(new(longestHighCo2[0].Minute.Time, longestHighCo2[^1].Minute.Time,
                "CO₂ längere Zeit erhöht",
                $"CO₂ lag mindestens {longestHighCo2.Count} Minuten bei mindestens 1000 ppm und erreichte {N(longestHighCo2.Max(m => m.Minute.Values[0]), "0")} ppm.",
                "Möglich sind längerer Aufenthalt im Raum oder wenig Luftaustausch; alternativ kann auch ein anderer CO₂-Eintrag beteiligt sein."));
        return events.OrderBy(e => e.Start).ToList();
    }
    public static List<Observation> LoadObservations(string directory)
    {
        var path = Path.Combine(directory, "beobachtungen.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<List<Observation>>(File.ReadAllText(path)) ?? [] : [];
    }
    public static void AddObservation(string directory, Observation observation)
    {
        if (observation.End - observation.Start < TimeSpan.FromMinutes(1) || observation.End - observation.Start > TimeSpan.FromDays(1))
            throw new ArgumentException("Der Beobachtungszeitraum muss zwischen einer Minute und einem Tag liegen.");
        var observations = LoadObservations(directory);
        observations.Add(observation);
        Directory.CreateDirectory(directory);
        AtomicWrite(Path.Combine(directory, "beobachtungen.json"), JsonSerializer.Serialize(observations, Json));
    }
    public static void AtomicWrite(string path, string content)
    {
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, content, new UTF8Encoding(false));
        File.Move(temporary, path, true);
    }

    private const string PreviousReportArchive = "archiv-vor-airq-research-6-quality-context";
    private const string PreviousExplanationArchive = "archiv-vor-airq-report-7-quality";
    public static bool NeedsRefresh(string htmlPath)
    {
        if (!File.Exists(htmlPath)) return true;
        var metadataPath = Path.ChangeExtension(htmlPath, ".json");
        if (!File.Exists(metadataPath)) return true;
        try
        {
            using var metadata = JsonDocument.Parse(File.ReadAllText(metadataPath));
            return metadata.RootElement.ValueKind != JsonValueKind.Object ||
                !metadata.RootElement.TryGetProperty("ReportVersion", out var version) ||
                version.ValueKind != JsonValueKind.String || version.GetString() != ReportVersion;
        }
        catch (JsonException) { return true; }
    }

    private static void ArchiveReport(string stem, string directory)
    {
        Directory.CreateDirectory(directory);
        foreach (var extension in new[] { ".html", ".csv", ".json" })
        {
            var source = stem + extension;
            var target = Path.Combine(directory, Path.GetFileName(source));
            if (File.Exists(source) && !File.Exists(target)) File.Copy(source, target, false);
        }
    }
    private static bool UsesCurrentModelVersion(string metadataPath)
    {
        try
        {
            using var metadata = JsonDocument.Parse(File.ReadAllText(metadataPath));
            return metadata.RootElement.ValueKind == JsonValueKind.Object &&
                metadata.RootElement.TryGetProperty("Version", out var version) &&
                version.ValueKind == JsonValueKind.String && version.GetString() == ResearchAnalysis.Version;
        }
        catch (JsonException) { return false; }
    }
    private static string ModelDirectory(string directory, string version) => IsContextModel(version)
        ? Path.Combine(directory, "modelle", version) : Path.Combine(directory, "modelle");
    private static DailyResearchModel? ReadModel(string path) => File.Exists(path)
        ? JsonSerializer.Deserialize<DailyResearchModel>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Leeres Tagesmodell; keine automatische Überschreibung.") : null;

    public static DailyResearchModel? LoadModel(string directory, DateOnly day, bool currentOnly = false)
    {
        var current = ReadModel(Path.Combine(ModelDirectory(directory, ResearchAnalysis.Version), $"tagesmodell_{day:yyyy-MM-dd}.json"));
        if (current is not null || currentOnly) return current;
        var previousContext = ReadModel(Path.Combine(ModelDirectory(directory, ResearchAnalysis.ContextVersion), $"tagesmodell_{day:yyyy-MM-dd}.json"));
        if (previousContext is not null) return previousContext;
        return ReadModel(Path.Combine(directory, "modelle", $"tagesmodell_{day:yyyy-MM-dd}.json"));
    }

    public static string Write(ResearchResult result, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        var stem = Path.Combine(outputDirectory, $"tagesbericht_{result.Day:yyyy-MM-dd}");
        var models = ModelDirectory(outputDirectory, result.ModelVersion);
        var snapshot = Path.Combine(models, $"tagesmodell_{result.Day:yyyy-MM-dd}.json");
        var existing = ReadModel(snapshot);
        // Validate before touching any report; a conflicting frozen model must leave the old output intact.
        if (result.DailyModel is not null && existing is not null && existing.Id != result.ModelId)
            throw new InvalidOperationException("Ein bestehendes Tagesmodell darf nicht ersetzt werden.");
        if (NeedsRefresh(stem + ".html") && (File.Exists(stem + ".html") || File.Exists(stem + ".json")))
            ArchiveReport(stem, Path.Combine(outputDirectory, PreviousExplanationArchive));
        if (IsContextModel(result.ModelVersion) && File.Exists(stem + ".json") && !UsesCurrentModelVersion(stem + ".json"))
        {
            ArchiveReport(stem, Path.Combine(outputDirectory, PreviousReportArchive));
        }
        string B(bool? value) => value is null ? "" : value.Value ? "1" : "0";
        static string Q(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
        var csv = new StringBuilder("timestamp," + string.Join(',', ResearchAnalysis.Keys) + ",samples,eligible,rule,ml_score,ml,reason,ml_explanation,possible_event,event_evidence,detection_kind,learned_comparison,similar_training_time,trend_unusualness,state_unusualness\n");
        foreach (var m in result.Minutes)
            csv.AppendLine(string.Join(',', new[] { m.Minute.Time.ToString("O") }.Concat(m.Minute.Values.Select(v => v?.ToString("R", CultureInfo.InvariantCulture) ?? ""))
                .Concat([m.Minute.Count.ToString(), B(m.Minute.Eligible), B(m.Rule), m.Score?.ToString("R", CultureInfo.InvariantCulture) ?? "", B(m.Ml), m.Reason, m.MlExplanation ?? "", m.EventHint?.Name ?? "", m.EventHint?.Evidence ?? "",
                    m.Insight?.DetectionKind ?? "", m.Insight?.LearnedComparison ?? "", m.Insight?.SimilarTime?.ToString("O") ?? "",
                    m.Insight?.TrendUnusualness.ToString("R", CultureInfo.InvariantCulture) ?? "", m.Insight?.StateUnusualness.ToString("R", CultureInfo.InvariantCulture) ?? ""]).Select(Q)));
        AtomicWrite(stem + ".csv", csv.ToString());
        if (result.Forest is not null)
        {
            Directory.CreateDirectory(models);
            if (result.DailyModel is not null)
            {
                if (existing is null) AtomicWrite(snapshot, JsonSerializer.Serialize(result.DailyModel, Json));
            }
            AtomicWrite(Path.Combine(models, result.ModelId + ".json"), JsonSerializer.Serialize(new {
                Version = result.ModelVersion, result.Series, result.Day, result.TrainingMinutes, result.CalibrationMinutes, result.ModelId, result.Threshold, result.BaselineStart, result.BaselineEnd,
                Features = result.ModelVersion == ResearchAnalysis.LegacyVersion
                    ? ResearchAnalysis.Keys.Select(k => "delta_1min_" + k)
                    : result.ModelVersion == ResearchAnalysis.PreviousVersion
                        ? ResearchAnalysis.PreviousModelFeatures : ResearchAnalysis.ModelFeatures, result.Forest.Seed,
                result.Forest.SampleSize, result.Forest.Trees,
                result.DailyModel?.RoomModel, result.DailyModel?.TrendCalibration, result.DailyModel?.RoomCalibration,
                result.DailyModel?.TrendCenter, result.DailyModel?.TrainingEnd, result.DailyModel?.CalibrationStart, result.DailyModel?.PurgeMinutes }, Json));
        }
        AtomicWrite(stem + ".json", JsonSerializer.Serialize(new {
            Version = result.ModelVersion, ReportVersion, result.Series, result.Day, result.GeneratedAt, result.ModelId, result.ModelStatus,
            result.Threshold, result.BaselineStart, result.BaselineEnd, result.BaselineAvailable,
            result.RawRows, result.DemoRows, result.MalformedRows, result.SuspectRows, result.PairedCount,
            RuleAlertCount = result.Minutes.Count(m => m.Rule == true && m.Ml.HasValue), MlAlertCount = result.Minutes.Count(m => m.Ml == true),
            RuleThresholds = ResearchAnalysis.Keys.Zip(ResearchAnalysis.RuleLimits).ToDictionary(x => x.First, x => x.Second),
            TentativePatternCounts = result.Minutes.Where(m => m.Ml == true && m.EventHint is not null).GroupBy(m => m.EventHint!.Name).ToDictionary(g => g.Key, g => g.Count()),
            result.TrainingMinutes, result.CalibrationMinutes, LearningWindowDays = ResearchAnalysis.LearningWindowDays, Bootstrap = result.DailyModel?.Bootstrap,
            Algorithms = IsContextModel(result.ModelVersion) ? new[] { "Isolation Forest (18 change features)", "Robust-scaled 5-nearest-neighbour room baseline (6 level features)" } : new[] { "Isolation Forest" },
            ThresholdMethod = IsContextModel(result.ModelVersion) ? "empirical midranks per channel; max(trend, state); p95 of combined calibration ranks; strict greater-than; not an event probability"
                : result.ModelVersion == ResearchAnalysis.TrendVersion ? "min(p95, median + 3*MAD); p95 if MAD <= 1e-6" : "p99-nearest-rank",
            result.DailyModel?.TrainingEnd, result.DailyModel?.CalibrationStart, result.DailyModel?.PurgeMinutes,
            RoomReferenceCount = result.DailyModel?.RoomModel?.ReferenceCount ?? 0,
            Comparison = new { Both = result.Minutes.Count(m => m.Rule == true && m.Ml == true),
                OnlyMl = result.Minutes.Count(m => m.Rule == false && m.Ml == true),
                OnlyRule = result.Minutes.Count(m => m.Rule == true && m.Ml == false),
                Neither = result.Minutes.Count(m => m.Rule == false && m.Ml == false) },
            ModelWindowsMinutes = result.ModelVersion == ResearchAnalysis.LegacyVersion ? new[] { 1 }
                : IsFiveMinuteTrendModel(result.ModelVersion) ? new[] { 1, 5 } : new[] { 1, 5, 15 },
            WarmupMinutes = 15, MinimumSamplesPerMinute = 3 }, Json));
        AtomicWrite(stem + ".html", Html(result,
            File.Exists(Path.Combine(outputDirectory, PreviousReportArchive, Path.GetFileName(stem) + ".html")),
            File.Exists(Path.Combine(outputDirectory, PreviousExplanationArchive, Path.GetFileName(stem) + ".html"))));
        return stem + ".html";
    }

    public static string Html(ResearchResult r, bool hasPreviousReport = false, bool hasPreviousExplanation = false)
    {
        var paired = r.Minutes.Where(m => m.Rule.HasValue && m.Ml.HasValue).ToArray();
        var html = new StringBuilder("""
<!doctype html><html lang="de"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>AirQ · Tagesauswertung</title><style>
:root{color-scheme:dark}*{box-sizing:border-box}body{margin:0;background:#0c1119;color:#eaf1fa;font:15px/1.6 system-ui,sans-serif}main{max-width:1120px;margin:auto;padding:42px 24px}h1{font-size:36px;margin:4px 0 12px}h2{font-size:23px;margin:32px 0 12px}h3{margin:0 0 12px;font-size:17px}p{max-width:95ch}.eyebrow{color:#6ee0b3;letter-spacing:2px;font-size:12px}small,.muted{color:#9dadc3}.cards,.charts{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:16px}.card{padding:22px;background:#151e2b;border:1px solid #2b3b50;border-radius:14px}.big{font-size:30px;font-weight:650;color:#6ee0b3}.notice{border-left:3px solid #e3b968;background:#232117;padding:16px 20px;margin:20px 0}table{border-collapse:collapse;width:100%;font-size:14px}th,td{text-align:left;padding:10px 12px;border-bottom:1px solid #2b3b50}th{color:#a9bad1}a{color:#7edec0}.scroll{overflow:auto}svg{width:100%;height:auto;display:block}svg text{fill:#9dadc3;font:11px system-ui}.legend span{display:inline-block;margin-right:20px}.rule{color:#f4ba63}.ml{color:#ba9cff}details{padding:14px 0}button{background:#28694f;color:white;border:0;border-radius:6px;padding:10px 16px;cursor:pointer}@media(max-width:700px){.cards,.charts{grid-template-columns:1fr}main{padding:24px 14px}h1{font-size:28px}}@media print{:root{color-scheme:light}body{background:white;color:#111}.card{background:#fff;border:1px solid #aaa;break-inside:avoid}.muted,small,th,svg text{color:#444;fill:#444}.notice{background:#f6f2e8}button{display:none}a{color:#175d43}}
.lead{font-size:18px;color:#c8d8e8;max-width:70ch}.quick{margin:28px 0 36px;padding:26px;border:1px solid #31566a;border-radius:18px;background:linear-gradient(135deg,#173644,#172333)}.quick h2{margin:0 0 6px}.quick .muted{margin:0}.story-list{display:grid;grid-template-columns:repeat(auto-fit,minmax(230px,1fr));gap:14px;margin:18px 0}.story{padding:20px;border:1px solid #34536b;border-radius:14px;background:#111f2d}.story h3{margin:8px 0;font-size:18px}.story p{margin:8px 0 0}.story-time{color:#79d8c5;font-weight:700}.plain-note{padding:12px 16px;border-left:3px solid #79d8c5;color:#c5d5e5;background:#132631}.expand{margin:20px 0;border:1px solid #304257;border-radius:12px;background:#141e2b}.expand summary{cursor:pointer;padding:17px 20px;font-weight:650;color:#b5e4d5}.expand[open] summary{border-bottom:1px solid #304257}.expand-body{padding:8px 20px 22px}.expand-body h2:first-child{margin-top:12px}.chart-note{color:#a9bad1;max-width:75ch}@media print{.expand{break-inside:avoid}.expand summary{color:#175d43}}
.ai-summary{margin:0 0 30px;padding:22px 26px;border:1px solid #405070;border-radius:16px;background:#1a2030}.ai-summary h2{margin:0 0 8px}.ai-summary>p{margin:8px 0}.ai-list{display:grid;grid-template-columns:repeat(auto-fit,minmax(260px,1fr));gap:12px;margin:14px 0}.ai-item{padding:14px 18px;background:#151c2b;border:1px solid #39435e;border-radius:10px}.ai-item strong{color:#d4c1ff}.ai-item p{margin:5px 0 0}@media print{.ai-summary,.ai-item{background:#fff;border-color:#aaa;break-inside:avoid}}
.how{margin:20px 0 26px;padding:20px 24px;border:1px solid #304257;border-radius:14px;background:#131f2a}.how h2{margin:0 0 12px;font-size:20px}.steps{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:20px}.steps p{margin:6px 0}.steps strong{color:#79d8c5}.explanation-label{display:block;color:#b5dace;font-size:12px;font-weight:650;margin:12px 0 3px}.ai-item summary{cursor:pointer;color:#b5c6da;font-size:13px}@media(max-width:700px){.steps{grid-template-columns:1fr;gap:10px}}@media print{.how{background:white;border-color:#aaa}.steps strong,.explanation-label{color:#175d43}}
</style><main><div class="eyebrow">AIRQ LIVE / PRAXISPROJEKT</div>
""");
        html.Append($"<h1>Luftqualität · {r.Day:dd.MM.yyyy}</h1><p class='muted'>Stand {r.GeneratedAt:dd.MM.yyyy HH:mm:ss} Uhr · " +
            (r.Day >= DateOnly.FromDateTime(r.GeneratedAt.DateTime) ? "Laufender Tag – vorläufige Auswertung" : "Auswertung der gespeicherten Tagesdaten") + "</p>");
        html.Append($"<p class='lead'>Messreihe: <strong>{E(r.Series?.Name ?? "Testdaten")}</strong>. Was ist für diesen Raum ungewöhnlich – und was könnte dahinterstecken? Die KI vergleicht neue Messwerte mit ihrem gelernten Raumalltag.</p>");
        if (hasPreviousReport)
            html.Append($"<p class='plain-note'>Neu mit Raumvergleich ausgewertet. Die <a href='{PreviousReportArchive}/tagesbericht_{r.Day:yyyy-MM-dd}.html'>frühere Auswertung</a> bleibt erhalten; Ergebnisse verschiedener Modellversionen können abweichen.</p>");
        if (hasPreviousExplanation)
            html.Append($"<p class='muted'>Mit verständlicheren Erklärungen aktualisiert. Die <a href='{PreviousExplanationArchive}/tagesbericht_{r.Day:yyyy-MM-dd}.html'>vorherige Berichtsfassung</a> bleibt erhalten. Das gespeicherte Tagesmodell bleibt unverändert.</p>");
        html.Append("<section class='how'><h2>So funktioniert deine KI</h2><div class='steps'>" +
            "<div><strong>1 · Kennenlernen</strong><p>Sie lernt aus früheren Messungen, welche Luftwerte an deinem Messplatz üblich sind.</p></div>" +
            "<div><strong>2 · Vergleichen</strong><p>Sie prüft neue Werte und Veränderungen über 1, 5 und 15 Minuten. Passt das zum bisherigen Alltag?</p></div>" +
            "<div><strong>3 · Erklären</strong><p>Die App betrachtet mehrere Sensoren zusammen und nennt eine mögliche Erklärung – mit Messhinweisen und einer Alternative.</p></div></div>" +
            "<p class='muted'>Alles läuft auf deinem Laptop. Die KI kennt nur deine Messdaten. Sie kann keinen Menschen und kein offenes Fenster sehen.</p>" +
            "<details><summary>Ein Beispiel – und wie sie dazulernt</summary><p>Fällt CO₂ und ändert sich gleichzeitig die Temperatur, könnte ein Fenster geöffnet worden sein. Eine offene Tür oder Lüftungsanlage kann ähnlich aussehen. Steigt CO₂ über längere Zeit, passt das beispielsweise zu Aufenthalt im Raum oder weniger Luftaustausch.</p>" +
            "<p>Die KI lernt täglich aus bis zu sieben vergangenen Tagen. Das heutige Modell bleibt heute fest; neue Messungen können erst an einem Folgetag zum Lernen beitragen. Mehr Daten garantieren keine besseren Ergebnisse: Häufig wiederkehrende Auffälligkeiten können für die KI zum Alltag werden.</p>" +
            "<p>Die App verwendet zwei echte lokale Lernverfahren. Die möglichen Ursachen werden aus dem gemeinsamen Messverlauf abgeleitet; es wurden keine bestätigten Tätigkeiten trainiert. Dafür wird kein Online-Sprachmodell wie ChatGPT verwendet.</p></details></section>");
        var validMinutes = r.Minutes.Where(m => m.Minute.Eligible).OrderBy(m => m.Minute.Time).ToArray();
        var aiEpisodes = ResearchAnalysis.AlertEpisodes(r.Minutes, mlOnly: true);
        var overviewStart = html.Length;
        html.Append("<section class='quick'><h2>Der Tagesverlauf einfach erklärt</h2><p class='muted'>Zusätzliche Messbefunde aus dem Tagesverlauf. Diese Orientierung ist unabhängig von den KI-Hinweisen.</p>");
        if (validMinutes.Length == 0)
            html.Append($"<p>{E(NoDataScenario(r))}</p>");
        else
        {
            var events = GetDailyObservations(r);
            if (events.Count == 0)
                html.Append(aiEpisodes.Count > 0
                    ? "<p>Die auffälligen Phasen und ihre möglichen Erklärungen stehen in der KI-Karte oben. Die Kurven darunter zeigen den gesamten Verlauf.</p>"
                    : paired.Length > 0
                        ? "<p>Die bisher geprüften Werte passen zum gelernten Alltag. Möglich sind ähnliche Nutzung und Lüftung wie in den vergangenen Messungen.</p>"
                        : "<p>Es liegen erste auswertbare Messungen vor. Mit einer längeren Aufzeichnung werden gemeinsame Entwicklungen der Luftwerte sichtbar.</p>");
            else
            {
                html.Append("<div class='story-list'>");
                foreach (var item in events)
                    html.Append($"<article class='story'><span class='story-time'>{item.Start:HH:mm}–{item.End:HH:mm} Uhr</span><h3>{E(item.Title)}</h3><p>{E(item.Evidence)}</p><p class='muted'>{E(item.Uncertainty)}</p></article>");
                html.Append("</div>");
            }
            var expected = (int)(validMinutes[^1].Minute.Time - validMinutes[0].Minute.Time).TotalMinutes + 1;
            var unavailable = expected - validMinutes.Length;
            html.Append($"<p class='plain-note'>Messung von {validMinutes[0].Minute.Time:HH:mm} bis {validMinutes[^1].Minute.Time:HH:mm} Uhr. " +
                (unavailable > 0 ? $"Dazwischen waren {unavailable} Minuten wegen Lücken oder Aufwärmphase nicht auswertbar." : "Alle Minuten dazwischen waren auswertbar.") + "</p>");
        }
        html.Append("</section>");
        if (r.SuspectRows > 0)
            html.Append($"<p class='plain-note'>Datenqualität: {r.SuspectRows} einzelne Rohmessung{(r.SuspectRows == 1 ? "" : "en")} mit abgeschnitten wirkenden Zahlen wurden bei der Auswertung vorsichtig ausgeklammert. Die gespeicherte Rohdatei blieb unverändert.</p>");
        var overview = html.ToString(overviewStart, html.Length - overviewStart);
        html.Length = overviewStart;
        html.Append("<section class='ai-summary'><h2>Was die KI in deinen Messdaten sieht</h2>");
        if (r.Forest is null)
            html.Append("<p>Die KI braucht zuerst einige Stunden mit auswertbaren Messungen, um deinen Raum kennenzulernen. " +
                (validMinutes.Length == 0 ? E(NoDataScenario(r)) : "Im Tagesverlauf darunter findest du bereits mögliche Abläufe aus den vorhandenen Messungen.") + "</p>");
        else
        {
            html.Append(IsContextModel(r.ModelVersion)
                ? "<p>Die KI hat den bisherigen Alltag an deinem Messplatz gelernt. Sie prüft, ob die Luftwerte oder ihr Verlauf davon abweichen.</p>"
                : $"<p>Dieses gespeicherte ältere Tagesmodell prüft Änderungen über {ModelIntervals(r.ModelVersion)}.</p>");
            if (paired.Length == 0)
                html.Append("<p>Die Lernbasis ist bereit. Für diesen Tag liegen noch keine späteren Minuten nach der getrennten Lern- und Prüfphase vor. Möglich ist bisher eine kurze Aufzeichnung oder eine Unterbrechung.</p>");
            else if (aiEpisodes.Count == 0)
                html.Append("<p>Die geprüften Minuten passen bisher zum gelernten Alltag. Möglich sind eine ähnliche Nutzung und Lüftung wie während der Lernphase; auch wiederkehrende Aktivitäten können zum gewohnten Muster gehören.</p>");
            else
            {
                html.Append($"<p><strong>{aiEpisodes.Count} auffällige{(aiEpisodes.Count == 1 ? "r Zeitraum" : " Zeiträume")}</strong> bisher. {(aiEpisodes.Count == 1 ? "Hier ist die mögliche Erklärung:" : "Die letzten zwei:")}</p><div class='ai-list'>");
                foreach (var episode in aiEpisodes.TakeLast(2).Reverse())
                {
                    var explanation = EpisodeInterpreter.Explain(r.Minutes, episode);
                    html.Append($"<div class='ai-item'><strong>{episode[0].Minute.Time:HH:mm}–{episode[^1].Minute.Time.AddMinutes(1):HH:mm} Uhr</strong>{InterpretationHtml(explanation)}</div>");
                }
                html.Append("</div>");
            }
        }
        html.Append("<p class='muted'>Die Auffälligkeit ist aus Messdaten gelernt. Die möglichen Ursachen sind Deutungen: Ein Fenster, eine Person oder eine Tätigkeit ist dadurch nicht bestätigt.</p></section>");
        html.Append(overview);
        html.Append("<h2>Messverlauf</h2><p class='chart-note'>Die Kurven zeigen gültige Minutenwerte. Unterbrechungen bleiben offen. VOC ist ein relativer Index und verrät nicht, welcher Stoff gemessen wurde.</p><div class='charts'>");
        foreach (var i in new[] { 0, 1, 3 }) html.Append(Chart(r, i));
        html.Append("</div><details class='expand'><summary>Weitere Kurven: PM10, Temperatur und Feuchte</summary><div class='expand-body charts'>");
        foreach (var i in new[] { 2, 4, 5 }) html.Append(Chart(r, i));
        html.Append("</div></details><details class='expand'><summary>Für das Praxisprojekt: Zahlen, KI-Vergleich und Methode</summary><div class='expand-body'>");
        html.Append("<p>Täglich weiterlernendes Modell · Höchstens sieben vergangene Tage als Lernbasis.</p>");
        html.Append($"<div class='cards'><div class='card'><div class='big'>{r.RawRows - r.DemoRows:N0}</div>echte Rohmessungen · {r.Minutes.Count} abgeschlossene Minuten</div>" +
            $"<div class='card'><div class='big'>{r.PairedCount}</div>Minuten mit vergleichbarer Regel- und ML-Bewertung</div></div>");
        html.Append($"<div class='notice'><strong>{E(r.ModelStatus)}</strong><br>Temperatur und Feuchte: SEN55 im Gerät, noch nicht gegen eine Referenz abgeglichen. VOC ist ein Index, keine Konzentration. Auffälligkeit bedeutet hier ein ungewohntes Messmuster, keine Gesundheitswarnung.</div>");
        html.Append("<h2>Das Wichtigste auf einen Blick</h2>");
        if (validMinutes.Length == 0)
            html.Append($"<p>{E(NoDataScenario(r))}</p>");
        else
        {
            var windowMinutes = (int)(validMinutes[^1].Minute.Time - validMinutes[0].Minute.Time).TotalMinutes + 1;
            html.Append($"<p>Gültige Messungen von <strong>{validMinutes[0].Minute.Time:HH:mm}</strong> bis <strong>{validMinutes[^1].Minute.Time:HH:mm} Uhr</strong>: " +
                $"{validMinutes.Length} von {windowMinutes} Minuten im beobachteten Zeitraum. " +
                (windowMinutes > validMinutes.Length ? "Lücken und ausgeschlossene Minuten sind in der Grafik nicht verbunden." : "Keine Lücke zwischen den gültigen Minuten.") + "</p>");
        }
        var episodes = ResearchAnalysis.AlertEpisodes(r.Minutes, mlOnly: false);
        if (episodes.Count == 0)
            html.Append(validMinutes.Length == 0 ? "<p>Es gibt noch keinen auswertbaren Zeitraum.</p>"
                : "<p>Bisher wurde kein auffälliger Zeitraum gemeldet. Der Vergleich bezieht sich auf auswertbare Messungen; eine noch laufende Lernphase ist kein Zeichen für ruhige Luft.</p>");
        else
        {
            html.Append("<h3>Auffällige Phasen</h3><p class='muted'>Benachbarte Warnminuten sind zu Phasen zusammengefasst. Die längsten Phasen stehen oben; alle Einzelheiten folgen weiter unten. Mögliche Ursachen bleiben Vermutungen.</p><div class='scroll'><table><tr><th>Zeitraum</th><th>Hinweise</th><th>Messmuster</th><th>Mögliche Deutung</th></tr>");
            foreach (var episode in episodes.OrderByDescending(e => e.Count).ThenBy(e => e[0].Minute.Time).Take(8))
            {
                var first = episode[0].Minute.Time;
                var last = episode[^1].Minute.Time;
                var ruleCount = episode.Count(m => m.Rule == true);
                var mlCount = episode.Count(m => m.Ml == true);
                var explanation = EpisodeInterpreter.Explain(r.Minutes, episode);
                html.Append($"<tr><td>{first:HH:mm}–{last.AddMinutes(1):HH:mm} Uhr</td><td>Regel {ruleCount}× · KI {mlCount}×</td><td>{E(explanation.Evidence)}</td><td><b>{E(explanation.Scenario)}</b><br>{E(explanation.Alternative)}<br><small>{E(explanation.Support)}</small></td></tr>");
            }
            html.Append("</table></div>");
            if (episodes.Count > 8) html.Append($"<p class='muted'>{episodes.Count - 8} weitere kürzere Phasen stehen in der Tabelle der auffälligen Minuten und im CSV-Export.</p>");
        }
        html.Append("<h2>Was die KI heute gemeldet hat</h2>");
        html.Append(IsContextModel(r.ModelVersion)
            ? "<p>Zwei lokale Lernverfahren ergänzen sich: Isolation Forest erkennt ungewohnte Verläufe. Ein Nachbarschaftsmodell lernt frühere Kombinationen der sechs Luftwerte und bemerkt ungewohnte Raumzustände. So kann auch ein länger anhaltender Zustand auffallen, obwohl sich gerade wenig ändert.</p>"
            : "<p>Das gespeicherte ältere Modell verwendet Isolation Forest für ungewohnte Änderungen.</p>");
        html.Append(IsCurrentTrendModel(r.ModelVersion)
            ? "<p>Das Modell betrachtet kurze Änderungen und Entwicklungen über fünf und 15 Minuten. Für den längsten Verlauf braucht es 16 gültige Minuten ohne Lücke.</p>"
            : $"<p>Dieses gespeicherte Tagesmodell betrachtet Änderungen über {ModelIntervals(r.ModelVersion)}. Neue Modelle berücksichtigen Änderungen über eine, fünf und 15 Minuten.</p>");
        html.Append("<p>Das Modell entscheidet, welche Zeiträume ungewöhnlich sind. Die App schlägt danach aus CO₂-, VOC-, Feinstaub- und Klimamustern mögliche Szenarien vor. Die Szenarienamen sind fachliche Deutungen und werden jeweils als Möglichkeit formuliert.</p>");
        html.Append($"<div class='cards'><div class='card'><div class='big'>{aiEpisodes.Count}</div>Zeiträume mit KI-Hinweisen · {paired.Count(m => m.Ml == true)} auffällige Minuten</div><div class='card'><div class='big'>{paired.Count(m => m.Rule == true)}</div>Hinweise der festen Regel in {r.PairedCount} gemeinsam geprüften Minuten</div></div>");
        html.Append("<div class='notice'>Die Auswertung läuft automatisch. Der Vergleich mit der festen Regel zeigt unterschiedliche Meldungen, aber keine bewiesene Trefferquote.</div>");
        var recentAlerts = aiEpisodes.TakeLast(5).Reverse().ToArray();
        if (recentAlerts.Length > 0)
        {
            html.Append("<h3>Die letzten KI-Szenarien</h3><p class='muted'>Zusammenhängende Hinweise erscheinen als ein Zeitraum. Die Erklärung betrachtet die Phase und ihre Vorgeschichte zusammen.</p><div class='scroll'><table><tr><th>Zeitraum</th><th>Was könnte passiert sein?</th><th>Vergleich mit dem gelernten Alltag</th><th>Feste Regel</th></tr>");
            foreach (var episode in recentAlerts)
            {
                var explanation = EpisodeInterpreter.Explain(r.Minutes, episode);
                html.Append($"<tr><td>{episode[0].Minute.Time:HH:mm}–{episode[^1].Minute.Time.AddMinutes(1):HH:mm} Uhr<br><small>{episode.Count} auffällige Minute{(episode.Count == 1 ? "" : "n")}</small></td><td>{InterpretationHtml(explanation, withLearning: false)}</td><td>{E(explanation.LearningHint)}</td><td>{(episode.Any(m => m.Rule == true) ? "Auch auffällig" : "Unauffällig")}</td></tr>");
            }
            html.Append("</table></div><p class='muted'>Die Erklärung nennt einflussreiche Messgrössen und, beim neuen Raumvergleich, die Abweichung von ähnlichen früheren Zuständen. Das erklärt den Modellhinweis; eine Ursache ist damit nicht bewiesen. Alle KI-Hinweise und Werte stehen in der CSV-Datei.</p>");
        }
        else html.Append(paired.Length == 0
            ? "<p class='muted'>Für diesen Tag wurden noch keine Minuten gemeinsam geprüft. Nach der Lernphase können neue Messungen beurteilt werden.</p>"
            : "<p class='muted'>Bisher kein KI-Hinweis in den gemeinsam geprüften Minuten. Die geprüften Luftwerte passen zum gelernten Alltag; auch vertraute Aktivitäten können dabei sein.</p>");
        html.Append("<h2>Messwerte des Tages</h2><p class='muted'>Statistik und Kurven verwenden nur gültige Minutenmittel nach der Aufwärmphase; Lücken werden nicht verbunden.</p><div class='scroll'><table><tr><th>Messgrösse</th><th>Minimum</th><th>Mittelwert</th><th>Maximum</th><th>Minuten</th></tr>");
        for (var i = 0; i < ResearchAnalysis.Keys.Length; i++)
        {
            var values = r.Minutes.Where(m => m.Minute.Eligible && m.Minute.Values[i].HasValue).Select(m => m.Minute.Values[i]!.Value).ToArray();
            html.Append($"<tr><td>{E(ResearchAnalysis.Names[i])} · {E(ResearchAnalysis.Units[i])}</td><td>{N(values.Length > 0 ? values.Min() : null)}</td><td>{N(values.Length > 0 ? values.Average() : null)}</td><td>{N(values.Length > 0 ? values.Max() : null)}</td><td>{values.Length}</td></tr>");
        }
        html.Append("</table></div><h2>Regel und Machine Learning im Vergleich</h2><p>Die folgenden Meldungen beziehen sich ausschliesslich auf dieselben Minuten nach der Lernphase. Mehr Meldungen bedeuten nicht automatisch eine bessere Erkennung.</p>");
        html.Append($"<div class='cards'><div class='card'><h3>Feste Änderungsregel</h3><div class='big'>{paired.Count(m => m.Rule == true)}</div>auffällige Minuten</div><div class='card'><h3>{(IsContextModel(r.ModelVersion) ? "Lernender Raum- und Verlaufvergleich" : "Isolation Forest")}</h3><div class='big'>{paired.Count(m => m.Ml == true)}</div>auffällige Minuten</div></div>");
        html.Append($"<p>Beide auffällig: <b>{paired.Count(m => m.Rule == true && m.Ml == true)}</b> · Nur Regel: <b>{paired.Count(m => m.Rule == true && m.Ml == false)}</b> · Nur ML: <b>{paired.Count(m => m.Rule == false && m.Ml == true)}</b> · Beide unauffällig: <b>{paired.Count(m => m.Rule == false && m.Ml == false)}</b>.</p>");
        html.Append("<p class='muted'>Ohne unabhängig bekannte Ereignisse sind Treffer, Fehlalarme und eine bessere Trefferquote nicht bestimmbar.</p>");
        html.Append("<h2>Auffällige Minuten</h2><p class='muted'>Hier erscheinen auch Regel-Treffer vor Abschluss der ML-Lernphase. Jede angezeigte Minute enthält eine mögliche Deutung. Der Modellwert ist ein Vergleichsmass, keine Wahrscheinlichkeit für ein Ereignis. Die vollständige Minutentabelle steht in der CSV-Datei.</p><div class='scroll'><table><tr><th>Zeit</th><th>Regel</th><th>Modellwert</th><th>KI</th><th>Regelbegründung</th><th>Hinweis</th><th>Mögliches Szenario</th></tr>");
        var minuteSamples = r.Minutes.Select(m => m.Minute).ToArray();
        var minuteIndexes = r.Minutes.Select((m, i) => (m.Minute.Time, i)).ToDictionary(x => x.Time, x => x.i);
        foreach (var m in r.Minutes.Where(m => m.Rule == true || m.Ml == true).Take(300))
        {
            var scenario = m.EventHint ?? EventHypotheses.Suggest(minuteSamples, minuteIndexes[m.Minute.Time])
                ?? EventHypotheses.FromModelInput(m.ModelInput ?? m.Change);
            html.Append($"<tr><td>{m.Minute.Time:HH:mm} Uhr</td><td>{(m.Rule == true ? "Auffällig" : "Unauffällig")}</td><td>{N(m.Score, "0.000")}</td><td>{(m.Ml is null ? "Noch nicht bewertet" : m.Ml.Value ? "Auffällig" : "Unauffällig")}</td><td>{E(m.Reason)}</td><td>{E(m.MlExplanation ?? "Die feste Regel bemerkte diese Änderung.")}</td><td>{E(scenario.Display)}</td></tr>");
        }
        html.Append("</table></div><p class='muted'>Maximal 300 auffällige Minuten in dieser Ansicht; alle Ergebnisse im CSV-Export.</p>");
        html.Append("<h2>Datenqualität und Methode</h2>");
        html.Append($"<p>{r.Minutes.Count(m => !m.Minute.Eligible)} Minuten wegen Aufwärmphase oder Datenqualität ausgeschlossen. {r.DemoRows} Demozeilen ausgeschlossen. {r.MalformedRows} fehlerhafte CSV-Zeilen im eingelesenen Datenbestand übersprungen. Bei {r.SuspectRows} Tages-Rohzeilen wurde ein isolierter, abgeschnitten wirkender Zahlenwert nur für die Analyse als fehlend behandelt. Die Rohdatei blieb unverändert. Fehlende Minuten werden nicht ergänzt.</p>");
        html.Append("<p>Eine Minute benötigt mindestens drei vollständige Messungen. Nach Beginn einer Aufzeichnung oder einer Lücke über 90 Sekunden werden 15 Minuten als Aufwärmphase ausgeschlossen; das garantiert noch keine abgeschlossene physikalische Stabilisierung. Die feste Regel prüft die Änderung zur vorherigen gültigen Minute.</p>");
        html.Append($"<p>Das Tagesmodell prüft Änderungen über {ModelIntervals(r.ModelVersion)}. " +
            (IsCurrentTrendModel(r.ModelVersion)
                ? "Für den 15-Minuten-Verlauf braucht es 16 aufeinanderfolgende gültige Minuten. "
                : IsFiveMinuteTrendModel(r.ModelVersion)
                    ? "Für den Fünf-Minuten-Verlauf braucht es sechs aufeinanderfolgende gültige Minuten. "
                    : "Das gespeicherte ältere Modell bleibt für diesen Tag unverändert. ") +
            "Über Lücken hinweg berechnet es keinen Verlauf. " +
            (IsContextModel(r.ModelVersion) ? "Das ergänzende Raumzustandsmodell kann auch ungewöhnliche Werte ohne weitere Änderung erkennen; ein oft gesehener hoher Wert kann trotzdem als vertraut gelten.</p>"
                : "Längere hohe Messwerte ohne weitere Änderung sind für dieses ältere Modell keine ML-Meldung; sie können oben als eigener Messbefund stehen.</p>"));
        html.Append("<p>Die feste Regel meldet eine Auffälligkeit, sobald mindestens eine absolute Minutenänderung grösser ist als:</p><ul>");
        for (var i = 0; i < ResearchAnalysis.Keys.Length; i++) html.Append($"<li>{E(ResearchAnalysis.Names[i])}: {N(ResearchAnalysis.RuleLimits[i])} {E(ResearchAnalysis.Units[i])}/min</li>");
        html.Append("</ul><p>Diese Schwellen sind vorab festgelegte Projektparameter, keine gesetzlichen oder medizinischen Grenzwerte. Beide Verfahren können Ereignisse übersehen. Eine gelernte Auffälligkeit ist auch kein Luftqualitätsgrenzwert.</p>");
        var thresholdMethod = r.ModelVersion == ResearchAnalysis.TrendVersion
            ? "Die Schwelle ist der kleinere Wert aus dem 95. Perzentil der Kalibrierung und deren Median plus dreimal dem Median der absoluten Abweichungen (MAD); bei praktisch null MAD gilt nur das Perzentil. So beeinflusst ein kurzer starker Ereignisblock die Schwelle weniger."
            : "Die gespeicherte Schwelle dieses älteren Modells wurde mit dem 99. Perzentil der Kalibrierung bestimmt.";
        if (IsContextModel(r.ModelVersion))
        {
            html.Append("<p>Isolation Forest: 100 Bäume, maximal 128 Stichproben pro Baum, Seed 42; 18 Merkmale aus Änderungen über eine, fünf und 15 Minuten. Das Raumzustandsmodell nutzt die sechs absoluten Luftwerte, eine nur im Training gelernte robuste Skalierung und die fünf nächsten Nachbarn aus höchstens 512 Trainingsreferenzen.</p>");
            html.Append("<p>Beide Modellwerte werden mit ihren getrennt zurückgehaltenen Kalibrierungswerten verglichen. Daraus entstehen empirische Ränge mit mittlerem Rang bei gleichen Werten. Der höhere der beiden Ränge entscheidet; die Schwelle ist das 95. Perzentil der kombinierten Kalibrierungsränge. Eine Meldung benötigt einen strikt höheren Wert. Diese Ränge sind keine Ereigniswahrscheinlichkeiten und garantieren keine bestimmte Fehlalarmquote.</p>");
            html.Append("<p>Jeden Tag wird aus höchstens sieben früheren Kalendertagen dieser Messreihe neu gelernt. Die chronologisch letzten 20 % (mindestens 60, höchstens 720 Muster) dienen der Kalibrierung. Davor und vor der späteren Bewertung bleiben jeweils 15 Minuten Abstand, damit die 15-Minuten-Verläufe keine gemeinsamen Rohwerte verwenden. Für den Start werden mindestens 120 Trainingsmuster und 60 Kalibrierungsmuster mit 15 Minuten Abstand benötigt. Bei einer lückenlosen Folge umfasst das 195 Muster. Erst spätere Minuten nach dem Abstand werden bewertet. Heute bewertete Messungen ändern das gespeicherte heutige Modell nicht; sie dürfen an Folgetagen zur Lernbasis beitragen.</p>");
            html.Append($"<p>Training endet: {E(r.DailyModel?.TrainingEnd?.ToString("dd.MM.yyyy HH:mm"))} Uhr · Kalibrierung beginnt: {E(r.DailyModel?.CalibrationStart?.ToString("dd.MM.yyyy HH:mm"))} Uhr · gespeicherte Raumreferenzen: {r.DailyModel?.RoomModel?.ReferenceCount ?? 0}. Szenariobezeichnungen sind fachliche Hypothesen; es wurden keine bestätigten Tätigkeitsklassen trainiert.</p>");
        }
        else
            html.Append($"<p>Dieses ältere Tagesmodell verwendet Isolation Forest mit 100 Bäumen, maximal 128 Stichproben pro Baum und Seed 42. {thresholdMethod} Zum Start dienen 120 Trainings- und 60 Kalibrierungsmuster. Seine ursprüngliche Lernbasis und Schwelle bleiben erhalten.</p>");
        html.Append($"<p>Modell-ID: {E(r.ModelId ?? "noch keines")} · Lernzeitraum: {E(r.BaselineStart?.ToString("dd.MM.yyyy HH:mm"))} bis {E(r.BaselineEnd?.ToString("dd.MM.yyyy HH:mm"))} Uhr · ML-Schwelle: {N(r.Threshold, "0.000000")} (Modellwert muss strikt grösser sein). Dieses Tagesmodell verwendet {r.TrainingMinutes} Trainings- und {r.CalibrationMinutes} Kalibrierungsmuster. Die Lernphase ist unüberwacht und kann selbst Auffälligkeiten enthalten. Gespeicherte Tagesmodelle bleiben innerhalb ihrer Version fest. Eine Neuauswertung mit einer neuen Modellversion wird getrennt gespeichert; frühere Berichte bleiben im Archiv. Eine neue Messreihe trennt die Lernbasis bei einem Standortwechsel. Häufige ungewöhnliche Ereignisse können beim Weiterlernen als üblich erscheinen; mehr Daten garantieren keine bessere Erkennung.</p>");
        html.Append("<p>Übertragbarkeit: Das Projekt zeigt Datenerfassung, Verarbeitung und Zustandsüberwachung. Eine Vorhersage von Geräteausfällen oder Wartungszeitpunkten ist damit nicht nachgewiesen.</p><p>Algorithmische Grundlage: <a href='https://www.lamda.nju.edu.cn/publication/tkdd11.pdf'>Liu, Ting und Zhou: Isolation-Based Anomaly Detection</a>. Die App verwendet eine lokale C#-Implementierung; keine Datenübertragung an einen KI-Dienst.</p>");
        html.Append($"<p><a href='tagesbericht_{r.Day:yyyy-MM-dd}.csv'>Minutendaten als CSV</a> · <a href='tagesbericht_{r.Day:yyyy-MM-dd}.json'>Methoden- und Ergebnisprotokoll</a></p></div></details><p class='muted'>AirQ Praxisprojekt · {r.ModelVersion} · {ReportVersion} · Bericht lokal erstellt</p></main></html>");
        return html.ToString();
    }

    private static string Chart(ResearchResult r, int feature)
    {
        var points = r.Minutes.Where(m => m.Minute.Eligible && m.Minute.Values[feature].HasValue).ToArray();
        var chart = new StringBuilder($"<div class='card'><h3>{E(ResearchAnalysis.Names[feature])} <small>{E(ResearchAnalysis.Units[feature])}</small></h3>");
        if (points.Length == 0) return chart.Append("<p class='muted'>Noch keine Messwerte.</p></div>").ToString();
        var min = points.Min(p => p.Minute.Values[feature]!.Value);
        var max = points.Max(p => p.Minute.Values[feature]!.Value);
        var range = Math.Max(max - min, 1);
        min -= range * 0.08; max += range * 0.08;
        var start = points[0].Minute.Time;
        var span = Math.Max((points[^1].Minute.Time - start).TotalMinutes, 1);
        var color = new[] { "#83bfff", "#f4bf72", "#f5cb83", "#caa8ff", "#ff9c9c", "#74d9c7" }[feature];
        double X(EvaluatedMinute p) => 48 + 420 * (p.Minute.Time - start).TotalMinutes / span;
        double Y(EvaluatedMinute p) => 160 - 130 * (p.Minute.Values[feature]!.Value - min) / (max - min);
        chart.Append($"<svg viewBox='0 0 500 200' role='img' aria-label='{E(ResearchAnalysis.Names[feature])} Tagesverlauf'><path d='M48 25V165H478' fill='none' stroke='#41516a'/><text x='2' y='36'>{N(max)}</text><text x='2' y='163'>{N(min)}</text><text x='48' y='190'>{start:HH:mm}</text><text x='422' y='190'>{points[^1].Minute.Time:HH:mm}</text>");
        for (var tick = 1; tick <= 3; tick++)
            chart.Append($"<text x='{N(48 + 105 * tick)}' y='190'>{start.AddMinutes(span * tick / 4):HH:mm}</text>");
        EvaluatedMinute? previous = null;
        foreach (var p in points)
        {
            if (previous is not null && p.Minute.Time - previous.Minute.Time == TimeSpan.FromMinutes(1))
                chart.Append($"<path d='M{N(X(previous))} {N(Y(previous))}L{N(X(p))} {N(Y(p))}' stroke='{color}' stroke-width='1.6' fill='none'/>");
            var x = X(p); var y = Y(p);
            var title = E($"{p.Minute.Time:HH:mm} Uhr · {N(p.Minute.Values[feature])} {ResearchAnalysis.Units[feature]}");
            chart.Append($"<circle cx='{N(x)}' cy='{N(y)}' r='1.5' fill='{color}'><title>{title}</title></circle>");
            previous = p;
        }
        return chart.Append("</svg></div>").ToString();
    }
}
