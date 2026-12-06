using System.Globalization;

namespace AirQLive.Core.Research;

/// <summary>An everyday hypothesis, its measurements, and its limits; never a learned activity label.</summary>
public sealed record EpisodeInterpretation(string Scenario, string Evidence, string Alternative,
    string Support, string LearningHint);

/// <summary>
/// Interprets an already detected episode. Detection and model scores remain untouched.
/// Only eligible, finite, contiguous measurements at or before the episode end are used.
/// </summary>
public static class EpisodeInterpreter
{
    private static readonly double[] MeaningfulChange = [40, 2, 3, 25, 0.3, 1.5];
    private static readonly string[] PlainNames = ["CO₂", "feiner Staub (PM2.5)", "Staub (PM10)",
        "der VOC-Index", "die Temperatur", "die Luftfeuchte"];
    private static readonly string[] Units = ["ppm", "µg/m³", "µg/m³", "Indexpunkte", "°C", "Prozentpunkte"];

    private sealed record Candidate(string Name, string Evidence, string Alternative, string AlternativeName,
        double Rank, int[] Features, int Span, bool Joint, bool Persistent);
    private sealed record Explanation(EpisodeInterpretation Text, IReadOnlyList<PossibleEvent> Events);

    public static EpisodeInterpretation Explain(IReadOnlyList<EvaluatedMinute> all,
        IReadOnlyList<EvaluatedMinute> episode) => Describe(all, episode).Text;

    internal static IReadOnlyList<PossibleEvent> PossibleEvents(IReadOnlyList<EvaluatedMinute> all,
        IReadOnlyList<EvaluatedMinute> episode) => Describe(all, episode).Events;

    private static bool Valid(EvaluatedMinute item) => item.Minute.Eligible && item.Minute.Values.Length >= 6 &&
        item.Minute.Values.Take(6).All(value => value.HasValue && double.IsFinite(value.Value));

    private static Explanation Describe(IReadOnlyList<EvaluatedMinute> all, IReadOnlyList<EvaluatedMinute> episode)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(episode);
        if (episode.Count == 0 || !episode.Any(Valid)) return NoData();
        var end = episode.Max(item => item.Minute.Time);
        var episodeTimes = episode.Select(item => item.Minute.Time).ToHashSet();
        // A conflicting duplicate is treated as unusable, not silently replaced by a valid copy.
        var ordered = all.Concat(episode).Where(item => item.Minute.Time <= end)
            .GroupBy(item => item.Minute.Time)
            .Select(group => group.FirstOrDefault(item => !Valid(item)) ?? group.First())
            .OrderBy(item => item.Minute.Time).ToArray();
        var last = Array.FindLastIndex(ordered, item => episodeTimes.Contains(item.Minute.Time) && Valid(item));
        if (last < 0) return NoData();
        var first = last;
        while (first > 0 && last - first < 30 && Valid(ordered[first - 1]) &&
               ordered[first].Minute.Time - ordered[first - 1].Minute.Time == TimeSpan.FromMinutes(1)) first--;
        var rows = ordered[first..(last + 1)];
        var gap = first > 0 && (!Valid(ordered[first - 1]) ||
            ordered[first].Minute.Time - ordered[first - 1].Minute.Time != TimeSpan.FromMinutes(1));
        var validEpisode = rows.Where(item => episodeTimes.Contains(item.Minute.Time)).ToArray();
        var representative = validEpisode.Where(item => item.Ml == true).MaxBy(item => item.Score)
            ?? validEpisode.FirstOrDefault(item => item.Rule == true) ?? validEpisode[^1];
        var learnedFeatures = LearnedFeatures(representative);
        var candidates = new List<Candidate>();
        foreach (var span in new[] { 30, 15, 5, 1 })
        {
            if (rows.Length <= span) continue;
            var window = rows.TakeLast(span + 1).ToArray();
            var before = window[0].Minute.Values;
            var after = window[^1].Minute.Values;
            var change = Enumerable.Range(0, 6).Select(i => after[i]!.Value - before[i]!.Value).ToArray();
            if (change.Any(value => !double.IsFinite(value))) continue;
            bool Up(int i) => change[i] >= MeaningfulChange[i];
            bool Down(int i) => change[i] <= -MeaningfulChange[i];
            bool Shift(int i) => Up(i) || Down(i);
            bool Persists(int i) => span >= 5 && window.TakeLast(5).Count(item =>
                Math.Sign(change[i]) * (item.Minute.Values[i]!.Value - before[i]!.Value) >= MeaningfulChange[i] / 2) >= 3;
            string Evidence(params int[] features) => $"Im Verlauf der letzten {Period(span)}: " + string.Join("; ", features.Take(3).Select(i =>
                !Shift(i) ? $"{PlainNames[i]} blieb ungefähr gleich" :
                $"{PlainNames[i]} {(change[i] > 0 ? "stieg" : "sank")} um {Number(Math.Abs(change[i]))} {Units[i]}")) + ".";
            void Add(string name, string alternative, string alternativeName, double rank, params int[] features)
            {
                if (learnedFeatures.Length > 0 && !features.Intersect(learnedFeatures).Any()) return;
                var persistent = features.Where(Shift).All(Persists);
                // A single extreme end point must not masquerade as a five- or thirty-minute trend.
                if (span >= 5 && !persistent) return;
                candidates.Add(new(name, Evidence(features), alternative, alternativeName,
                    rank + (span >= 5 ? 1 : -1) + (span >= 15 ? 0.25 : 0), features, span,
                    features.Count(Shift) > 1, persistent));
            }

            if (Down(0))
            {
                var supporting = new[] { 3, 4, 5 }.Where(i => i == 3 ? Down(i) : Shift(i)).ToArray();
                if (supporting.Length > 0)
                    Add("Fenster oder Tür geöffnet oder die Lüftung verstärkt",
                        "Auch ein Luftstrom aus einem anderen Raum oder ein anderer Messplatz kann dieses Muster erzeugen.",
                        "Luft aus einem Nebenraum oder ein veränderter Messplatz", 4,
                        new[] { 0 }.Concat(supporting.Take(2)).ToArray());
                else
                    Add("mehr Frischluft oder weniger Aufenthalt im Raum",
                        "Auch weniger Personen bei gleichbleibender Lüftung könnten den Rückgang erklären.",
                        "weniger Aufenthalt bei gleichbleibender Lüftung", 2, 0);
            }
            if (Up(0))
                Add("längerer Aufenthalt im Raum oder weniger Lüftung",
                    "Auch CO₂-reichere Luft aus einem Nebenraum ist möglich; eine bestimmte Person ist damit nicht erkannt.",
                    "CO₂-reichere Luft aus einem Nebenraum", 2, 0);
            if (Up(1) && Up(3))
                Add("eine gemeinsame Partikel- und Geruchsquelle, etwa beim Kochen",
                    "Auch Luft von draussen oder zwei gleichzeitig auftretende Quellen passen dazu. Der VOC-Index verrät keinen bestimmten Stoff.",
                    "belastete Luft von draussen oder mehrere gleichzeitige Quellen", 4, 1, 3);
            if (Up(2) && change[2] - change[1] >= 2 && !Up(3))
                Add("aufgewirbelter Staub durch Bewegung im Raum",
                    "Gröbere Partikel können ebenso von draussen hereingekommen sein; die Partikelgrössen allein beweisen keine Tätigkeit.",
                    "gröbere Partikel von draussen", 3, 1, 2);
            else if (Up(1) || Up(2))
                Add("eine Partikelquelle oder eingetragener Staub",
                    "Auch Luft von draussen oder Staub in der Nähe des Geräts kann dazu passen.",
                    "Partikel von draussen oder direkt am Messplatz", 2, Up(1) ? 1 : 2);
            if (Down(1) && Down(2))
                Add("Partikel setzen sich ab oder die Luft wird gefiltert",
                    "Auch ein Luftaustausch mit weniger staubiger Luft ist möglich.",
                    "Luftaustausch mit weniger staubiger Luft", 3, 1, 2);
            if (Up(3))
                Add("eine neue VOC-Quelle, zum Beispiel ein Duftprodukt oder Reiniger",
                    "Auch ein Luftstrom von draussen oder aus einem Nebenraum ist möglich. Der VOC-Index zeigt keinen bestimmten Stoff an.",
                    "VOC-haltige Luft von draussen oder aus einem Nebenraum", 2, 3);
            if (Down(3))
                Add("eine nachlassende Geruchsquelle oder mehr Luftaustausch",
                    "Auch ein Luftstrom am Gerät kann den VOC-Index verändern; der Index ist kein direkter Stoffnachweis.",
                    "veränderte Luftströmung am Gerät", 2, 3);
            if (Up(4) && Down(5) && !Shift(0))
                Add("Erwärmung durch Heizung oder Sonne",
                    "Auch ein wärmerer Messplatz ist möglich. Die relative Feuchte kann allein durch die Erwärmung sinken.",
                    "ein wärmerer Messplatz", 3, 4, 5);
            else if (Down(4) && Up(5) && !Shift(0))
                Add("Abkühlung des Raums oder kühlere Luft am Gerät",
                    "Auch eine kühlere Position des Geräts passt dazu. Ein höherer Feuchte-Prozentwert bedeutet bei Abkühlung nicht automatisch mehr Wasser in der Luft.",
                    "eine kühlere Position des Geräts", 3, 4, 5);
            else if (Shift(5) && !Shift(0))
                Add(change[5] > 0 ? "feuchtere Luft durch Nutzung oder Luftaustausch" : "trockenere Zuluft oder eine veränderte Raumtemperatur",
                    "Auch ein anderer Messplatz oder eine veränderte Luftströmung kann die Feuchte beeinflussen.",
                    "eine veränderte Luftströmung am Messplatz", 1.5, 5);
            else if (Shift(4))
                Add(change[4] > 0 ? "Heizung, Sonne oder eine wärmere Position des Geräts" : "kühlere Luft oder weniger Heizung",
                    "Auch ein anderer Messplatz oder eine veränderte Luftströmung ist möglich.",
                    "ein anderer Messplatz oder veränderte Luftströmung", 1.5, 4);
        }

        var chosen = candidates.OrderByDescending(item => item.Rank).ThenByDescending(item => item.Span)
            .ThenBy(item => item.Name, StringComparer.Ordinal).FirstOrDefault();
        var learning = LearningHint(representative);
        if (chosen is null)
        {
            var hint = representative.EventHint is { } savedHint && !string.IsNullOrWhiteSpace(savedHint.Name) &&
                !string.IsNullOrWhiteSpace(savedHint.Evidence) ? savedHint
                : EventHypotheses.FromModelInput(representative.ModelInput ?? representative.Change);
            var repeated = rows.TakeLast(6).Count(item => item.Ml == true && item.EventHint?.Name == hint.Name);
            var support = repeated >= 5
                ? "Der gelernte Hinweis wiederholt sich über mehrere Minuten, auch wenn sich die Werte gerade wenig ändern."
                : "Ein vorsichtiger Hinweis aus dem auffälligen Messwert; ein gemeinsames länger anhaltendes Muster ist hier nicht zu sehen.";
            if (gap) support += " Eine Messlücke begrenzt den Vergleich.";
            return new(new("Möglich: " + hint.Name + ".", hint.Evidence,
                "Auch eine andere Luftströmung oder eine Veränderung am Messplatz könnte dazu passen.", support, learning), [hint]);
        }

        var opposing = OpposingChange(rows, chosen);
        var evidence = chosen.Evidence;
        var lastLearned = rows[^1];
        // Preserve the distinction between a still unusual level and a new directional change.
        var endState = LearnedStateSentence(lastLearned, chosen.Features);
        if (endState.Length > 0) evidence += " Lernvergleich am Ende: " + endState;
        if (opposing.Length > 0) evidence += " " + opposing;
        var supportText = chosen.Persistent
            ? chosen.Joint ? "Mehrere Messgrössen passen über mehrere Minuten zusammen."
                : "Der Verlauf hält mehrere Minuten an; die anderen Messgrössen liefern dafür kein zusätzliches klares Signal."
            : "Bisher nur eine kurze Änderung. Eine anhaltende Entwicklung ist damit noch nicht bestätigt.";
        if (opposing.Length > 0) supportText += " Die Gegenbewegung am Ende schwächt diese Deutung.";
        if (gap) supportText += " Es wurden nur Werte nach der letzten Messlücke verglichen.";
        var events = new List<PossibleEvent> { new(chosen.Name, evidence) };
        // The old list API keeps one or two real alternatives without duplicating the main title.
        var other = candidates.Where(item => item.Name != chosen.Name && !item.Features.All(chosen.Features.Contains))
            .OrderByDescending(item => item.Rank).FirstOrDefault();
        if (other is not null) events.Add(new(other.Name, other.Evidence));
        else if (chosen.Joint) events.Add(new(chosen.AlternativeName, chosen.Alternative));
        return new(new("Möglich: " + chosen.Name + ".", evidence, chosen.Alternative, supportText, learning), events);
    }

    private static int[] LearnedFeatures(EvaluatedMinute item)
    {
        if (item.Ml != true || item.Insight is null) return [];
        if (item.Insight.ImportantFeatures is { Length: > 0 } features)
            return features.Where(feature => feature is >= 0 and < 6).Distinct().ToArray();
        var evidence = item.EventHint?.Evidence ?? item.MlExplanation ?? "";
        return Enumerable.Range(0, 6).Where(i => evidence.Contains(ResearchAnalysis.Names[i], StringComparison.Ordinal)).ToArray();
    }

    private static string LearnedStateSentence(EvaluatedMinute item, int[] features)
    {
        if (item.Ml != true || item.Insight?.DetectionKind.Contains("Raumzustand", StringComparison.Ordinal) != true ||
            item.EventHint is not { } hint) return "";
        foreach (var feature in LearnedFeatures(item).Intersect(features))
        {
            var name = ResearchAnalysis.Names[feature];
            foreach (var direction in new[] { "höher", "niedriger" })
                if (hint.Evidence.Contains(name + " liegt " + direction, StringComparison.Ordinal))
                    return $"{PlainNames[feature]} liegt weiterhin {direction} als in den ähnlichen früheren Messungen.";
        }
        return "";
    }

    private static string OpposingChange(IReadOnlyList<EvaluatedMinute> rows, Candidate chosen)
    {
        if (rows.Count < 2 || chosen.Span <= 1) return "";
        var before = rows[^(chosen.Span + 1)].Minute.Values;
        var current = rows[^1].Minute.Values;
        foreach (var recentSpan in new[] { 1, 5, 15 }.Where(span => span < chosen.Span))
        {
            var previous = rows[^(recentSpan + 1)].Minute.Values;
            var contrary = chosen.Features.FirstOrDefault(i =>
                Math.Abs(current[i]!.Value - previous[i]!.Value) >= MeaningfulChange[i] &&
                Math.Sign(current[i]!.Value - previous[i]!.Value) != Math.Sign(current[i]!.Value - before[i]!.Value), -1);
            if (contrary >= 0)
                return $"Zuletzt {(current[contrary] > previous[contrary] ? "stieg" : "sank")} {PlainNames[contrary]} allerdings wieder " +
                    $"(um {Number(Math.Abs(current[contrary]!.Value - previous[contrary]!.Value))} {Units[contrary]} in " +
                    (recentSpan == 1 ? "einer Minute" : $"{recentSpan} Minuten") + "); das Muster hat sich am Ende verändert.";
        }
        return "";
    }

    private static string LearningHint(EvaluatedMinute item)
    {
        if (item.Ml == true)
            return "Die KI hat diesen Zeitraum als ungewohnt erkannt. " +
                (string.IsNullOrWhiteSpace(item.MlExplanation) ? "" : "Ihr Messhinweis: " + item.MlExplanation + " ") +
                "Die Alltagserklärung wird danach aus den Messverläufen abgeleitet; eine Tätigkeit wurde nicht als bestätigte Klasse gelernt.";
        if (item.Rule == true)
            return "Hier hat die feste Änderungsregel angeschlagen. Die mögliche Alltagserklärung stammt aus den Messverläufen, nicht aus einer bestätigten Tätigkeit.";
        return "Dies ist eine Deutung des Messverlaufs. Für diesen Zeitraum liegt kein KI-Auffälligkeitshinweis vor.";
    }

    private static Explanation NoData()
    {
        var text = new EpisodeInterpretation("Möglich ist eine unterbrochene oder gerade gestartete Aufzeichnung.",
            "Für diesen Zeitraum liegen keine verwendbaren Messminuten vor.",
            "Auch Aufwärmphase oder ausgeschlossene Messwerte können dazu führen.",
            "Das ist ein Hinweis zur Aufzeichnung, kein beobachtetes Ereignis im Raum.",
            "Ohne gültige Messwerte gibt es hier noch keinen KI-Vergleich.");
        return new(text, []);
    }

    private static string Number(double value) => value.ToString("0.#", CultureInfo.GetCultureInfo("de-CH"));
    private static string Period(int minutes) => minutes == 1 ? "Minute" : $"{minutes} Minuten";
}
