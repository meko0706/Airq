using AirQLive.Core.Research;

internal static class EventHypothesisTests
{
    public static void Run(Action<bool, string> check)
    {
        var start = new DateTimeOffset(2026, 9, 24, 10, 0, 0, TimeSpan.FromHours(2));
        List<MinuteSample> Minutes(Func<int, double?[]> values) =>
            Enumerable.Range(0, 6).Select(i => new MinuteSample(start.AddMinutes(i), values(i), 6, true, "")).ToList();

        var vent = Minutes(i => [1000 - i * 20, 3, 4, 100, 24 - i * 0.1, 45 - i * 0.3]);
        var ventilated = EventHypotheses.Suggest(vent, 5);
        check(ventilated is not null && ventilated.Name.Contains("Fenster") &&
            ventilated.Evidence.Contains("CO₂") && ventilated.Display.StartsWith("Möglich:"),
            "CO₂-Abfall mit Klimaverschiebung erlaubt nur eine vorsichtige Lüftungsvermutung");

        var co2Alone = Minutes(i => [1000 - i * 20, 3, 4, 100, 24, 45]);
        check(EventHypotheses.Suggest(co2Alone, 5)?.Name.Contains("weniger Personen") == true &&
            EventHypotheses.Suggest(co2Alone, 5)?.Name.Contains("Fenster") == false,
            "CO₂-Abfall allein beweist kein geöffnetes Fenster");

        var people = Minutes(i => [650 + i * 20, 3, 4, 100, 24, 45]);
        check(EventHypotheses.Suggest(people, 5)?.Name.Contains("Person") == true &&
            EventHypotheses.Suggest(people, 5)?.Name.Contains("weniger Lüftung") == true,
            "CO₂-Anstieg hält zusätzliche Person und weniger Lüftung als Alternativen offen");

        var scent = Minutes(i => [700, 3, 4, 100 + i * 10, 24, 45]);
        check(EventHypotheses.Suggest(scent, 5)?.Evidence.Contains("VOC-Index") == true &&
            EventHypotheses.Suggest(scent, 5)?.Display.Contains("andere VOC-Quelle") == true,
            "VOC-Index-Anstieg benennt keinen Stoff");

        var dust = Minutes(i => [700, 3 + i * 0.6, 4 + i * 0.6, 100, 24, 45]);
        check(EventHypotheses.Suggest(dust, 5)?.Name.Contains("Staub") == true,
            "Partikelanstieg liefert alternative Staub- oder Aussenluft-Vermutung");

        var quiet = Minutes(i => [700 + i, 3, 4, 100, 24, 45]);
        check(EventHypotheses.Suggest(quiet, 5) is null,
            "Ohne ausreichendes Muster wird keine Alltagssituation erfunden");

        var mixed = Minutes(i => [650 + i * 20, 3 + i * 0.6, 4 + i * 0.6, 100 + i * 10, 24, 45]);
        var evaluated = mixed.Select((minute, i) => new EvaluatedMinute(minute, null, false, 0.8, i == 5, null, "")).ToArray();
        var scenarios = EventHypotheses.ForEpisode(evaluated, [evaluated[5]]);
        check(scenarios.Count == 2 && scenarios.Select(s => s.Name).Distinct().Count() == 2 &&
            scenarios.All(s => !string.IsNullOrWhiteSpace(s.Evidence)),
            "KI-Zeitraum erhält mehrere begründete Szenarien aus gemeinsamem Sensormuster");
        var quietAlert = quiet.Select((minute, i) => new EvaluatedMinute(minute, null, false, 0.8, i == 5, null, "",
            ModelInput: i == 5 ? [0.4, 0.1, 0.1, 2, 0.01, 0.02] : null)).ToArray();
        var fallback = EventHypotheses.ForEpisode(quietAlert, [quietAlert[5]]);
        check(fallback.Count == 1 && fallback[0].Name.Contains("Geruchsquelle") &&
            fallback[0].Evidence.Contains("VOC-Index") && !fallback[0].Display.Contains("nicht sicher"),
            "Auch kleine ungewohnte Muster bekommen eine vorsichtige konkrete Möglichkeit");
        var ruleOnly = quietAlert.Select((m, i) => m with { Ml = false, Rule = i == 5,
            Change = i == 5 ? [0.4, 0.1, 0.1, 2, 0.01, 0.02] : null, ModelInput = null }).ToArray();
        check(EventHypotheses.ForEpisode(ruleOnly, [ruleOnly[5]]).Single().Name.Contains("Geruchsquelle"),
            "Auch ein reiner Regelzeitraum erhält eine sensorbezogene mögliche Deutung");
        var slowRise = new double[18];
        slowRise[12] = 150;
        var slowScenario = EventHypotheses.FromModelInput(slowRise);
        check(slowScenario.Name.Contains("Aufenthalt") && slowScenario.Evidence.Contains("15 Minuten"),
            "Ein neues Verlaufsmodell deutet einen langsamen CO₂-Anstieg mit richtigem Zeitraum");

        var gap = vent.Select(x => x).ToList();
        gap[3] = gap[3] with { Eligible = false };
        check(EventHypotheses.Suggest(gap, 5) is null && EventHypotheses.Suggest(vent, 3) is null,
            "Lücken und zu kurze Verläufe erzeugen keine Eventvermutung");

        var invalid = Minutes(i => [700, 3, 4, 100, 24, 45]);
        invalid[5] = invalid[5] with { Values = [null, 3, 4, 100, 24, 45] };
        check(EventHypotheses.Suggest(invalid, 5) is null,
            "Unvollständige Messwerte erzeugen keine Vermutung");

        var highCo2 = Enumerable.Range(0, 40).Select(i => new EvaluatedMinute(
            new MinuteSample(start.AddMinutes(i), [1100, 3, 4, 100, 24, 45], 6, true, ""),
            null, false, null, null, null, "")).ToList();
        var sustainedHtml = System.Net.WebUtility.HtmlDecode(ResearchReport.Html(new ResearchResult
        {
            Day = DateOnly.FromDateTime(start.DateTime), GeneratedAt = start.AddMinutes(41), Minutes = highCo2
        }));
        check(sustainedHtml.Contains("CO₂ längere Zeit erhöht") && sustainedHtml.Contains("wenig Luftaustausch"),
            "Bericht zeigt einen länger hohen CO₂-Zustand auch ohne Änderungsalarm");
        var splitCo2 = highCo2.Select((m, i) => i == 20 ? m with { Minute = m.Minute with { Eligible = false } } : m).ToList();
        var splitHtml = System.Net.WebUtility.HtmlDecode(ResearchReport.Html(new ResearchResult
        {
            Day = DateOnly.FromDateTime(start.DateTime), GeneratedAt = start.AddMinutes(41), Minutes = splitCo2
        }));
        check(!splitHtml.Contains("CO₂ längere Zeit erhöht"),
            "Unterbrochene CO₂-Phase wird nicht als durchgehend hoch ausgegeben");

        var startSamples = new List<ResearchSample>();
        for (var m = 0; m < 210; m++)
            for (var sec = 0; sec < 60; sec += 10)
                startSamples.Add(new(start.AddMinutes(m).AddSeconds(sec),
                    [700 + 10 * Math.Sin(m * 0.3), 3 + Math.Sin(m * 0.2), 4 + Math.Cos(m * 0.1),
                     100 + Math.Sin(m * 0.5), 24 + Math.Sin(m * 0.1), 45 + Math.Cos(m * 0.1)], true));
        var analyzed = ResearchAnalysis.Analyze(startSamples, DateOnly.FromDateTime(start.DateTime), asOf: start.AddMinutes(211));
        check(analyzed.Minutes.Where(m => m.Ml != true).All(m => m.EventHint is null),
            "Eventhinweise werden nur zu tatsächlichen KI-Alarmen ausgegeben");
    }
}
