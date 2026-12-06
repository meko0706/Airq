using AirQLive.Core.Research;

internal static class ResearchTests
{
    public static void Run(Action<bool, string> check)
    {
        var start = new DateTimeOffset(2026, 9, 20, 0, 0, 0, TimeSpan.FromHours(2));
        var day = new DateOnly(2026, 9, 20);
        var samples = new List<ResearchSample>();
        for (var minute = 0; minute < 300; minute++)
        {
            double?[] values = [700 + 15 * Math.Sin(minute * 0.3), 3 + 0.2 * Math.Sin(minute * 0.5),
                5 + 0.3 * Math.Cos(minute * 0.7), 90 + 2 * Math.Sin(minute * 0.2),
                24 + 0.1 * Math.Sin(minute * 0.1), 45 + 0.3 * Math.Cos(minute * 0.3)];
            if (minute == 260) values[0] += 1500;
            for (var second = 0; second < 60; second += 10) samples.Add(new(start.AddMinutes(minute).AddSeconds(second), values, true));
        }
        var asOf = start.AddHours(6);
        var result = ResearchAnalysis.Analyze(samples, day, asOf: asOf);
        check(result.Forest is not null && result.BaselineAvailable == 180 &&
            result.DailyModel?.TrainingEnd == start.AddMinutes(149) &&
            result.DailyModel?.CalibrationStart == start.AddMinutes(165) && result.BaselineEnd == start.AddMinutes(224),
            "ML trennt 120 Lernminuten und 60 Prüfminuten mit fünfzehn Minuten Abstand");
        check(result.Minutes.Where(m => m.Minute.Time < start.AddMinutes(240)).All(m => m.Ml is null) &&
            result.Minutes.Single(m => m.Minute.Time == start.AddMinutes(240)).Score.HasValue,
            "Keine ML-Bewertung von Lern-, Prüf- oder überlappenden Übergangsminuten");
        check(result.Minutes.Single(m => m.Minute.Time == start.AddMinutes(260)).Rule == true, "Feste Regel erkennt unabhängig den CO₂-Sprung");
        check(result.Minutes.Single(m => m.Minute.Time == start.AddMinutes(260)).Score is > 0 and <= 1,
            "ML liefert einen unabhängigen Ungewöhnlichkeitsrang, ohne die Regelentscheidung zu kopieren");
        var trendMinute = result.Minutes.Single(m => m.Minute.Time == start.AddMinutes(245));
        var fiveMinutesEarlier = result.Minutes.Single(m => m.Minute.Time == start.AddMinutes(240));
        var fifteenMinutesEarlier = result.Minutes.Single(m => m.Minute.Time == start.AddMinutes(230));
        check(trendMinute.ModelInput is { Length: 18 } &&
            Math.Abs(trendMinute.ModelInput[0] - trendMinute.Change![0]) < 1e-9 &&
            Math.Abs(trendMinute.ModelInput[6] - (trendMinute.Minute.Values[0]!.Value - fiveMinutesEarlier.Minute.Values[0]!.Value)) < 1e-9 &&
            Math.Abs(trendMinute.ModelInput[12] - (trendMinute.Minute.Values[0]!.Value - fifteenMinutesEarlier.Minute.Values[0]!.Value)) < 1e-9,
            "Neues ML-Modell nutzt echte Ein-, Fünf- und Fünfzehn-Minuten-Änderungen");
        var trainingScores = result.Minutes.Where(m => m.ModelInput is not null).Take(120).Select(m => result.Forest!.Score(m.ModelInput!)).Order().ToArray();
        check(result.Forest!.Score(Enumerable.Repeat(1e6, ResearchAnalysis.ModelFeatures.Length).ToArray()) > trainingScores[trainingScores.Length / 2],
            "Isolation Forest bewertet gemeinsamen synthetischen Ausreisser höher als typische Trainingspunkte");
        var slowRiseSamples = samples.Select(s =>
        {
            var elapsedMinutes = (int)(s.Time - start).TotalMinutes;
            if (elapsedMinutes < 240) return s;
            var values = (double?[])s.Values.Clone();
            if (elapsedMinutes == 260) values[0] -= 1500; // replace the unrelated test spike
            values[0] += 15 * Math.Min(elapsedMinutes - 239, 30);
            return s with { Values = values };
        }).ToArray();
        var slowRise = ResearchAnalysis.Analyze(slowRiseSamples, day, asOf: asOf);
        var slowRiseMinute = slowRise.Minutes.Single(m => m.Minute.Time == start.AddMinutes(255));
        check(slowRiseMinute.Rule == false && slowRiseMinute.ModelInput is { Length: 18 } &&
            slowRiseMinute.ModelInput[12] > 200 && slowRiseMinute.Ml == true,
            "ML entdeckt langsamen CO₂-Anstieg über fünfzehn Minuten auch ohne ausgelöste Minutenregel");
        var probe = new double[] { 3000, 40, 55, 150, 3, 20, 3000, 40, 55, 150, 3, 20, 3000, 40, 55, 150, 3, 20 };
        var probeScore = result.Forest.Score(probe);
        var beforeTrees = result.Forest.Trees.Count;
        var explanation = ResearchExplanation.ForAlert(result.Forest, probe, probeScore);
        check(explanation.Contains("Modell") && explanation.Contains("könnten") &&
            result.Forest.Score(probe) == probeScore && result.Forest.Trees.Count == beforeTrees,
            "KI-Erklärung bleibt ein vorsichtiger Modellhinweis und verändert die echte Entscheidung nicht");
        check(result.Minutes.Where(m => m.Ml == true).All(m => m.EventHint is not null),
            "Jeder echte KI-Hinweis erhält ein mögliches Szenario");
        var repeated = ResearchExplanation.ForAlert(result.Forest, probe, probeScore);
        check(repeated == explanation, "Gleicher gespeicherter Baum und gleiche Messung ergeben dieselbe Erklärung");
        var invalidExplanationRejected = false;
        try { ResearchExplanation.ForAlert(result.Forest, [double.NaN, 1, 1, 1, 1, 1], probeScore); }
        catch (ArgumentException) { invalidExplanationRejected = true; }
        check(invalidExplanationRejected, "KI-Erklärung akzeptiert keine ungültigen Sensorwerte");
        check(result.Minutes.Take(15).All(m => m.Rule is null && m.Ml is null), "Aufwärmphase ausgeschlossen");
        check(result.LabelledCount == 0 && result.RuleAccuracy.Precision is null, "Unmarkierte Zeit ist unbekannt, nicht automatisch normal");

        var laterChanged = samples.Select(s => s.Time >= start.AddMinutes(240)
            ? s with { Values = [4000, 80, 100, 400, 38, 90] } : s).ToList();
        var replay = ResearchAnalysis.Analyze(laterChanged, day, asOf: asOf);
        check(replay.ModelId == result.ModelId && replay.Threshold == result.Threshold, "Testdaten ändern weder Modell noch Schwelle");
        var early = ResearchAnalysis.Analyze(samples.Take(100 * 6), day, asOf: asOf);
        check(early.Forest is null && early.Minutes.All(m => m.Ml is null), "Zu wenig Daten erzeugen keinen erfundenen ML-Score");

        var labels = new[] { new Observation(start.AddMinutes(260), start.AddMinutes(261), true, "Testspitze <script>", asOf),
            new Observation(start.AddMinutes(245), start.AddMinutes(255), false, "Normale Testphase", asOf) };
        var labelled = ResearchAnalysis.Analyze(samples, day, labels, asOf);
        check(labelled.LabelledCount == 11 && labelled.RuleAccuracy.TruePositive == 1 && labelled.RuleAccuracy.FalsePositive == 0 && labelled.RuleAccuracy.TrueNegative == 10,
            "Konfusionsmatrix zählt ausschliesslich markierte gemeinsame Testminuten");
        check(labelled.RuleAccuracy.Precision == 1 && labelled.RuleAccuracy.Recall == 1 && labelled.RuleAccuracy.F1 == 1, "Precision, Recall und F1 korrekt");
        var html = ResearchReport.Html(labelled);
        check(!html.Contains("Testspitze") && !html.Contains("Beobachtungsprotokoll") && !html.Contains("Vergleich mit deinen Beobachtungen"),
            "Manuell markierte Änderungen erscheinen nicht mehr in der automatischen Auswertung");
        check(html.Contains("Was die KI heute gemeldet hat") && html.Contains("Zwei lokale Lernverfahren") &&
            html.Contains("Nachbarschaftsmodell") && html.Contains("So funktioniert deine KI") && html.Contains("mögliche Szenarien") &&
            html.Contains("Ein Fenster, eine Person oder eine Tätigkeit ist dadurch nicht bestätigt"),
            "Tagesbericht erklärt beide lokalen Lernverfahren und trennt gelernte Auffälligkeit von möglichen Ursachen");
        check(html.Contains("Das Wichtigste auf einen Blick") && html.Contains("Auffällige Phasen") &&
            html.Contains("04:20") && !html.Contains("+02:00"),
            "Tagesbericht bündelt Hinweise und zeigt verständliche Uhrzeiten ohne Zeitzonenanhang");
        check(html.Contains("<h2>Der Tagesverlauf einfach erklärt</h2>") && html.Contains("<summary>Für das Praxisprojekt:") &&
            html.IndexOf("<h2>Der Tagesverlauf einfach erklärt</h2>", StringComparison.Ordinal) < html.IndexOf("<summary>Für das Praxisprojekt:", StringComparison.Ordinal),
            "Einfacher Tagesüberblick steht vor den aufklappbaren technischen Tabellen");
        check(html.Contains("<h2>Was die KI in deinen Messdaten sieht</h2>") &&
            html.IndexOf("<h2>Was die KI in deinen Messdaten sieht</h2>", StringComparison.Ordinal) < html.IndexOf("<h2>Messverlauf</h2>", StringComparison.Ordinal),
            "KI-Ergebnisse sind im Tagesbericht direkt sichtbar und nicht hinter Methodentabellen versteckt");
        var visibleAlertMinutes = labelled.Minutes.Count(m => m.Rule == true || m.Ml == true);
        check(html.Contains("<th>Mögliches Szenario</th>") &&
            System.Text.RegularExpressions.Regex.Matches(System.Net.WebUtility.HtmlDecode(html), "Möglich:").Count >= visibleAlertMinutes &&
            !html.Contains("Aus den Messwerten ergibt sich kein klares Alltagsszenario"),
            "HTML zeigt auch für reine Regelhinweise ein mögliches Szenario statt leerer Felder");
        var airChangeSamples = samples.Select(s =>
        {
            var minute = (int)(s.Time - start).TotalMinutes;
            if (minute < 245 || minute > 260) return s;
            var values = (double?[])s.Values.Clone();
            values[0] = 1000 - 25 * (minute - 245);
            values[3] = 150 - 5 * (minute - 245);
            return s with { Values = values };
        }).ToList();
        var airChangeReport = ResearchReport.Html(ResearchAnalysis.Analyze(airChangeSamples, day, asOf: asOf));
        check(System.Net.WebUtility.HtmlDecode(airChangeReport).Contains("Luftaustausch möglich") && airChangeReport.Contains("04:05–04:20 Uhr"),
            "Einfacher Bericht erklärt eine deutliche CO₂- und VOC-Abnahme mit Uhrzeit");
        check(!System.Net.WebUtility.HtmlDecode(airChangeReport).Contains("Mehr Aktivität oder weniger Lüftung möglich"),
            "Ein einzelner CO₂-Ausreisser wird nicht als anhaltende Aktivität erklärt");
        var interruptedAirChange = airChangeSamples.Where(s => s.Time < start.AddMinutes(250) || s.Time >= start.AddMinutes(256));
        check(!ResearchReport.Html(ResearchAnalysis.Analyze(interruptedAirChange, day, asOf: asOf)).Contains("Luftaustausch möglich"),
            "Einfacher Bericht erfindet keinen Luftwechsel über Messlücken hinweg");

        var withGap = samples.Where(s => s.Time < start.AddMinutes(220) || s.Time >= start.AddMinutes(225)).ToList();
        var gap = ResearchAnalysis.Analyze(withGap, day, asOf: asOf);
        check(gap.Minutes.Where(m => m.Minute.Time >= start.AddMinutes(225) && m.Minute.Time < start.AddMinutes(240)).All(m => m.Rule is null),
            "Längere Messlücke startet neue Aufwärmphase, keine künstliche Änderung über Lücke");
        var missing = samples.Select(s => s.Time >= start.AddMinutes(250) && s.Time < start.AddMinutes(251)
            ? s with { Values = [700, null, 5, 90, 24, 45] } : s);
        var missingResult = ResearchAnalysis.Analyze(missing, day, asOf: asOf);
        check(missingResult.Minutes.Single(m => m.Minute.Time == start.AddMinutes(250)).Rule is null, "Fehlender Messwert wird weder interpoliert noch als null Grad ausgewertet");
        check(missingResult.Minutes.Where(m => m.Minute.Time >= start.AddMinutes(250) && m.Minute.Time <= start.AddMinutes(265)).All(m => m.ModelInput is null) &&
            missingResult.Minutes.Single(m => m.Minute.Time == start.AddMinutes(266)).ModelInput is { Length: 18 },
            "Fünfzehn-Minuten-Verlauf überspringt fehlende Werte nicht und startet erst nach sechzehn gültigen Minuten neu");
        var scripted = result.Minutes.Skip(200).Take(7).Select((m, i) => m with { Ml = i is 0 or 1 or 3 or 6 }).ToArray();
        var grouped = ResearchAnalysis.AlertEpisodes(scripted, mlOnly: true);
        check(grouped.Count == 2 && grouped[0].Count == 3 && grouped[1].Count == 1 &&
            ResearchAnalysis.AlertEpisodes(scripted.Where((_, i) => i != 2).ToArray(), mlOnly: true).Count == 3,
            "KI-Hinweise werden zu Zeiträumen gebündelt, aber nie über Messlücken hinweg");
        var demo = ResearchAnalysis.Analyze(samples.Select(s => s with { Demo = true }), day, asOf: asOf);
        check(demo.Minutes.Count == 0 && demo.Forest is null && demo.DemoRows == samples.Count, "Demozeilen ausgeschlossen");
        check(System.Net.WebUtility.HtmlDecode(ResearchReport.Html(demo)).Contains("nur die Demo-Anzeige") &&
            System.Net.WebUtility.HtmlDecode(ResearchReport.Html(ResearchAnalysis.Analyze([], day, asOf: asOf))).Contains("Aufzeichnung für diesen Tag hat noch nicht begonnen"),
            "HTML nennt auch ohne echte Messwerte eine passende mögliche Ursache statt eines leeren Felds");
        var duplicate = ResearchAnalysis.Analyze(samples.Concat(samples), day, asOf: asOf);
        check(duplicate.Minutes[0].Minute.Count == 6 && duplicate.ModelId == result.ModelId, "Doppelte Zeitstempel verändern Gewichtung und Modell nicht");
        var incomplete = ResearchAnalysis.Aggregate(samples, start.AddMinutes(22).AddSeconds(30));
        check(incomplete.All(m => m.Time < start.AddMinutes(22)), "Laufende Minute noch nicht ausgewertet");
        var laterDay = samples.Concat([new ResearchSample(start.AddDays(1), [9999, 999, 999, 999, 80, 99], true)]);
        check(ResearchAnalysis.Analyze(laterDay, day, asOf: asOf.AddDays(1)).ModelId == result.ModelId, "Zukünftige Tage bleiben bei früherer Tagesauswertung ausgeschlossen");
        var constant = ResearchAnalysis.Analyze(samples.Select(s => s with { Values = [700, 2, 3, 90, 24, 45] }), day, asOf: asOf);
        check(constant.Forest is null, "Konstante Lernphase wird nicht als brauchbares Modell ausgegeben");

        var dir = Path.Combine(Path.GetTempPath(), "AirQLive-ResearchTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var output = ResearchReport.Write(labelled, dir);
            check(File.Exists(output) && File.Exists(Path.ChangeExtension(output, ".csv")) && File.Exists(Path.ChangeExtension(output, ".json"))
                && File.Exists(Path.Combine(dir, "modelle", ResearchAnalysis.Version, labelled.ModelId + ".json")), "HTML, CSV, Methodenprotokoll und trainierte Modelle exportiert");
            var reportCsv = File.ReadAllLines(Path.ChangeExtension(output, ".csv"));
            check(reportCsv[0].Contains("ml_explanation") && reportCsv[0].Contains("possible_event,event_evidence") && reportCsv.Length == labelled.Minutes.Count + 1,
                "CSV enthält die KI-Erklärung ohne Messminuten zu verlieren");
            check(!reportCsv[0].Contains(",label,") && !File.ReadAllText(Path.ChangeExtension(output, ".json")).Contains("LabelledCount"),
                "Neue Exporte benötigen keine manuell markierten Änderungen");
            ResearchReport.AddObservation(dir, labels[0]);
            check(ResearchReport.LoadObservations(dir).Single().Note == labels[0].Note, "Beobachtung über Neustart speicherbar");
            var csvPath = Path.Combine(dir, "airq_2026-09-20.csv");
            File.WriteAllText(csvPath, "received_timestamp,co2,pm2_5,pm10,voc,temperature_outside,humidity_outside,sensor_status,connection_status\n" +
                "\"2026-09-20 12:00:00.000 +02:00\",700,2,3,90,24,45,normal,Connected\n" +
                "\"2026-09-20 12:00:10.000 +02:00\",700,nan,3,90,24,145,normal,Connected\n" +
                "\"2026-09-20 12:00:20.000 +02:00\",700,2,3,90,24,45,demo,Demo\n" +
                "kaputte,zeile\n");
            var read = ResearchAnalysis.ReadData(dir);
            check(read.Rows.Count == 3 && read.Malformed == 1 && read.Rows[1].Values[1] is null && read.Rows[1].Values[5] is null && read.Rows[2].Demo,
                "CSV-Import erhält Zeitzone, trennt Demo und verwirft unbrauchbare Werte");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
