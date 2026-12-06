using AirQLive.Core.Research;

internal static class ScenarioInterpretationTests
{
    public static void Run(Action<bool, string> check)
    {
        var start = new DateTimeOffset(2026, 9, 29, 10, 0, 0, TimeSpan.FromHours(2));
        EvaluatedMinute[] Rows(int count, Func<int, double?[]> values) => Enumerable.Range(0, count).Select(i =>
            new EvaluatedMinute(new(start.AddMinutes(i), values(i), 6, true, ""), null, false, 0.9,
                i == count - 1, null, "", ModelInput: [1, 0, 0, 0, 0, 0])).ToArray();
        EpisodeInterpretation Explain(EvaluatedMinute[] rows) => EpisodeInterpreter.Explain(rows, [rows[^1]]);
        var vent = Rows(16, i => [1400 - i * 20, 3, 5, 140 - i * 3, 24 - i * 0.08, 48 - i * 0.15]);
        vent[^1] = vent[^1] with { Insight = new("Ungewöhnlicher Verlauf", "", start, 1, 0.4, [0]),
            EventHint = new("mehr Frischluft oder weniger Aufenthalt", "CO₂ sank gegenüber den Lernmustern.") };
        var ventilated = Explain(vent);
        check(ventilated.Scenario.Contains("Fenster") && ventilated.Evidence.Contains("CO₂") &&
            ventilated.Evidence.Contains("VOC") && ventilated.Support.Contains("Mehrere Messgrössen") &&
            ventilated.Scenario.StartsWith("Möglich:") && ventilated.Alternative.Contains("anderen Raum"),
            "Gemeinsamer CO₂-, VOC- und Klimaverlauf erweitert den einzelnen Lernhinweis vorsichtig zu einer Lüftungsmöglichkeit");

        var co2Only = Rows(16, i => [1400 - i * 20, 3, 5, 100, 24, 45]);
        check(!Explain(co2Only).Scenario.Contains("Fenster") && Explain(co2Only).Scenario.Contains("Frischluft"),
            "Fallendes CO₂ allein behauptet keine bestimmte Fensteröffnung");
        var gradual = Rows(31, i => [700 + i * 4, 3, 5, 100, 24, 45]);
        check(Explain(gradual).Scenario.Contains("Aufenthalt") && Explain(gradual).Evidence.Contains("30 Minuten") &&
            Explain(gradual).Support.Contains("hält mehrere Minuten"),
            "Langsamer CO₂-Anstieg über dreissig Minuten bekommt eine verständliche Verlaufserklärung");

        var learned = Rows(31, _ => [1300, 3, 5, 100, 24, 45]).Select(row => row with { Ml = true,
            Insight = new("Ungewohnter Raumzustand", "CO₂ liegt über den gelernten Beispielen.", start, 0.4, 1, [0]),
            EventHint = new("längerer Aufenthalt im Raum oder weniger Lüftung", "CO₂ liegt höher als in den gelernten Beispielen.") }).ToArray();
        var plateau = Explain(learned);
        check(plateau.Scenario.Contains("Aufenthalt") && plateau.Support.Contains("wiederholt") &&
            plateau.Evidence.Contains("höher") && !plateau.Evidence.Contains("stieg"),
            "Ein gelerntes hohes Dauer-Niveau wird nicht als neuer Anstieg beschrieben");
        var fallingHigh = learned.Select((row, i) => row with { Minute = row.Minute with {
            Values = [1500 - i * 10, 3, 5, 100, 24, 45] } }).ToArray();
        var falling = Explain(fallingHigh);
        check(falling.Scenario.Contains("Frischluft") && falling.Evidence.Contains("sank") &&
            falling.Evidence.Contains("Lernvergleich am Ende") && falling.Evidence.Contains("höher"),
            "Noch ungewohnt hohes, aber sinkendes CO₂ behält beide Aussagen ohne einen Anstieg zu erfinden");

        var source = Rows(16, i => [700, 3 + i, 5 + i, 100 + i * 8, 24, 45]);
        check(Explain(source).Scenario.Contains("Partikel- und Geruchsquelle") &&
            Explain(source).Alternative.Contains("keinen bestimmten Stoff"),
            "Partikel und VOC werden gemeinsam gedeutet ohne Stoff oder Tätigkeit sicher zu identifizieren");
        var coarse = Rows(16, i => [700, 3, 5 + i, 100, 24, 45]);
        check(Explain(coarse).Scenario.Contains("aufgewirbelter Staub") &&
            Explain(coarse).Evidence.Contains("PM2.5) blieb ungefähr gleich"),
            "Gröberer Staub bei unverändertem Feinstaub wird mit dem richtigen Gegenhinweis erklärt");
        var heating = Rows(16, i => [700, 3, 5, 100, 22 + i * 0.1, 48 - i * 0.2]);
        check(Explain(heating).Scenario.Contains("Heizung") && Explain(heating).Alternative.Contains("allein durch die Erwärmung"),
            "Gegenläufige Temperatur und relative Feuchte werden nicht automatisch als Feuchtequelle gedeutet");

        var spike = Rows(16, i => [700, 3, 5, i == 15 ? 200 : 100, 24, 45]);
        check(Explain(spike).Support.Contains("nur eine kurze Änderung") &&
            !Explain(spike).Support.Contains("über mehrere Minuten"),
            "Ein einzelner VOC-Ausschlag bekommt nicht die Unterstützung eines anhaltenden Trends");
        var reversal = Rows(31, i => [700 + (i <= 25 ? 14 * i : 350 - (i - 25) * 10), 3, 5, 100, 24, 45]);
        check(Explain(reversal).Evidence.Contains("Zuletzt sank CO₂") &&
            Explain(reversal).Evidence.Contains("50 ppm in 5 Minuten") && Explain(reversal).Support.Contains("Gegenbewegung"),
            "Langsames Absinken am Ende eines vorherigen Anstiegs wird als Gegenbewegung sichtbar");

        var gap = vent.Select((row, i) => i == 14 ? row with { Minute = row.Minute with { Eligible = false } } : row).ToArray();
        check(!Explain(gap).Scenario.Contains("Fenster") && Explain(gap).Support.Contains("Messlücke"),
            "Szenarien überbrücken keine ausgeschlossene Minute");
        var missing = vent.Where((_, i) => i != 14).ToArray();
        check(!Explain(missing).Scenario.Contains("Fenster") && Explain(missing).Support.Contains("Messlücke"),
            "Szenarien überbrücken keine fehlende Minute");
        var invalid = vent.Select((row, i) => i == 14 ? row with { Minute = row.Minute with {
            Values = [double.NaN, 3, 5, 100, 24, 45] } } : row).ToArray();
        check(!Explain(invalid).Scenario.Contains("Fenster") && Explain(invalid).Support.Contains("Messlücke"),
            "Nicht endliche Zwischenwerte unterbrechen den Szenariovergleich auch bei gesetztem Eligible");
        var onlyBad = vent.Select(row => row with { Minute = row.Minute with { Eligible = false } }).ToArray();
        var unavailable = Explain(onlyBad);
        check(unavailable.Scenario.Contains("Aufzeichnung") && unavailable.Evidence.Contains("keine verwendbaren") &&
            unavailable.Support.Contains("kein beobachtetes Ereignis"),
            "Bei ausschliesslich ungültigen Daten bleibt die Erklärung gefüllt und erfindet kein Raumereignis");

        var future = vent.Concat(Rows(16, _ => [9000, 500, 600, 400, 40, 90]).Select(row => row with {
            Minute = row.Minute with { Time = row.Minute.Time.AddMinutes(16) } })).Reverse().ToArray();
        check(EpisodeInterpreter.Explain(future, [vent[^1]]) == ventilated,
            "Spätere Messwerte verändern eine frühere Szenariodeutung nicht und die Eingabereihenfolge ist unerheblich");
        var unrelated = learned.Select((row, i) => row with { Minute = row.Minute with {
            Values = [1300, 3, 5, 100 + i * 10, 24, 45] } }).ToArray();
        check(Explain(unrelated).Scenario.Contains("Aufenthalt") && !Explain(unrelated).Scenario.Contains("Reiniger"),
            "Ein unabhängiger VOC-Verlauf verdrängt nicht den tatsächlich gelernten CO₂-Hinweis");
        check(new[] { ventilated, plateau, falling, unavailable, Explain(spike) }.All(text =>
            new[] { text.Scenario, text.Evidence, text.Alternative, text.Support, text.LearningHint }
                .All(value => !string.IsNullOrWhiteSpace(value))) &&
            ventilated.LearningHint.Contains("nicht als bestätigte Klasse gelernt"),
            "Alle Erklärungsfelder bleiben gefüllt und trennen die gelernte Auffälligkeit von der vermuteten Tätigkeit");
        var noChange = EventHypotheses.FromModelInput(new double[18]);
        check(noChange.Name.Contains("gleichbleibende") && !System.Text.RegularExpressions.Regex.IsMatch(noChange.Evidence, @"\b(?:stieg|sank)\b") &&
            EventHypotheses.FromModelInput([1, 2]).Name.Contains("Aufzeichnung") &&
            EventHypotheses.FromModelInput([double.NaN, 0, 0, 0, 0, 0]).Name.Contains("Aufzeichnung"),
            "Gleichbleibende und ungültige Modelleingaben werden nicht als CO₂-Anstieg ausgegeben");
    }
}
