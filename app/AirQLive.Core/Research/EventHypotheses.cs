using System.Globalization;

namespace AirQLive.Core.Research;

public sealed record PossibleEvent(string Name, string Evidence)
{
    public string Display => $"Möglich: {Name}. {Evidence} Auch andere Abläufe sind möglich.";
}

/// <summary>
/// Tentative, rule-based everyday explanations for an alert from the trained
/// Isolation Forest. These labels are not learned event classifications.
/// </summary>
public static class EventHypotheses
{
    private static string N(double value, string unit) =>
        value.ToString("+0.#;-0.#;0", CultureInfo.InvariantCulture) + " " + unit;

    public static PossibleEvent FromLearnedState(int feature, double difference, string evidence)
    {
        var name = feature switch
        {
            0 when difference >= 0 => "längerer Aufenthalt im Raum oder weniger Lüftung",
            0 => "mehr Frischluft oder weniger Personen im Raum",
            1 or 2 when difference >= 0 => "eine länger wirkende Partikelquelle oder eingetragener Staub",
            1 or 2 => "ruhige Raumluft, abgesetzter Staub oder gefilterte Luft",
            3 when difference >= 0 => "eine anhaltende Geruchsquelle oder VOC-Eintrag von draussen",
            3 => "eine entfernte Geruchsquelle oder stärkerer Luftaustausch",
            4 when difference >= 0 => "Heizung, Sonne oder eine wärmere Position des Geräts",
            4 => "kühlere Aussenluft, weniger Heizung oder eine kühlere Position des Geräts",
            5 when difference >= 0 => "Feuchteeintrag durch Aufenthalt oder feuchtere Luft von draussen",
            _ => "trockenere Zuluft oder Erwärmung der Raumluft"
        };
        return new(name, evidence);
    }

    public static PossibleEvent FromModelInput(double[]? input)
    {
        var featureCount = ResearchAnalysis.Keys.Length;
        if (input is null || (input.Length != featureCount && input.Length != 2 * featureCount && input.Length != 3 * featureCount) ||
            input.Any(v => !double.IsFinite(v)))
            return new("eine kurze Aufzeichnung oder eine Unterbrechung der Messung",
                "Für diese Einzeldeutung liegt noch kein vollständiger verwertbarer Verlauf vor.");
        if (input.All(value => Math.Abs(value) < 0.005))
            return new("gleichbleibende Raumluft oder das Ende einer vorherigen Veränderung",
                "Die betrachteten Messwerte blieben praktisch gleich; daraus ergibt sich kein neuer Anstieg oder Rückgang.");
        var strongest = Enumerable.Range(0, input.Length)
            .MaxBy(i => Math.Abs(input[i]) / (ResearchAnalysis.RuleLimits[i % featureCount] *
                (i >= 2 * featureCount ? 15 : i >= featureCount ? 5 : 1)));
        var feature = strongest % featureCount;
        var direction = input[strongest] >= 0 ? "stieg" : "sank";
        var period = strongest >= 2 * featureCount ? "15 Minuten"
            : strongest >= featureCount ? "fünf Minuten" : "einer Minute";
        var name = feature switch
        {
            0 when input[strongest] >= 0 => "mehr Aufenthalt im Raum oder geringerer Luftaustausch",
            0 => "frischere Luft oder weniger Aufenthalt im Raum",
            1 or 2 when input[strongest] >= 0 => "kurz aufgewirbelter Staub oder Partikel von draussen",
            1 or 2 => "abgesetzte Partikel oder veränderte Luftströmung",
            3 when input[strongest] >= 0 => "eine neue Geruchsquelle oder ein kurzer Luftstrom zum Sensor",
            3 => "eine entfernte Geruchsquelle oder frischere Luft",
            4 => "Heizung, Sonneneinstrahlung oder eine andere Position des Geräts",
            _ => "veränderter Luftaustausch oder eine andere Position des Geräts"
        };
        return new(name, $"{ResearchAnalysis.Names[feature]} {direction} in {period} um " +
            $"{Math.Abs(input[strongest]).ToString("0.##", CultureInfo.InvariantCulture)} {ResearchAnalysis.Units[feature]}.");
    }

    public static PossibleEvent? Suggest(IReadOnlyList<MinuteSample> minutes, int index) => SuggestAll(minutes, index).FirstOrDefault();

    public static IReadOnlyList<PossibleEvent> SuggestAll(IReadOnlyList<MinuteSample> minutes, int index)
    {
        if (index < 0 || index >= minutes.Count || !minutes[index].Eligible ||
            minutes[index].Values.Length < ResearchAnalysis.Keys.Length ||
            minutes[index].Values.Any(v => !v.HasValue || !double.IsFinite(v.Value))) return [];

        var current = minutes[index];
        var previous = index >= 5 ? minutes[index - 5] : null;
        if (previous is null || !previous.Eligible ||
            Enumerable.Range(index - 4, 5).Any(i => !minutes[i].Eligible ||
                minutes[i].Time - minutes[i - 1].Time != TimeSpan.FromMinutes(1)) ||
            Enumerable.Range(index - 5, 6).Any(i => minutes[i].Values.Length < ResearchAnalysis.Keys.Length ||
                minutes[i].Values.Any(v => !v.HasValue || !double.IsFinite(v.Value))))
            return [];

        var co2 = current.Values[0]!.Value - previous.Values[0]!.Value;
        var pm25 = current.Values[1]!.Value - previous.Values[1]!.Value;
        var pm10 = current.Values[2]!.Value - previous.Values[2]!.Value;
        var voc = current.Values[3]!.Value - previous.Values[3]!.Value;
        var temperature = current.Values[4]!.Value - previous.Values[4]!.Value;
        var humidity = current.Values[5]!.Value - previous.Values[5]!.Value;

        var candidates = new List<(double Strength, PossibleEvent Event)>();
        if (co2 <= -40)
        {
            var climateShift = Math.Abs(temperature) >= 0.2 || Math.Abs(humidity) >= 1.2;
            var name = climateShift ? "Fenster oder Tür geöffnet" : "mehr Frischluft oder weniger Personen im Raum";
            var evidence = $"CO₂ änderte sich in fünf Minuten um {N(co2, "ppm")}" +
                (climateShift ? $", Temperatur um {N(temperature, "°C")} und Feuchte um {N(humidity, "Prozentpunkte")}" : "") + ".";
            candidates.Add((Math.Min(-co2 / 40, 4) + (climateShift ? 1 : 0), new(name, evidence)));
        }
        if (co2 >= 40)
            candidates.Add((Math.Min(co2 / 40, 4), new("eine zusätzliche Person oder weniger Lüftung",
                $"CO₂ stieg in fünf Minuten um {N(co2, "ppm")}.")));
        if (voc >= 30)
            candidates.Add((Math.Min(voc / 30, 4), new("Duftstoff, Reiniger oder eine andere VOC-Quelle",
                $"Der VOC-Index stieg in fünf Minuten um {N(voc, "Indexpunkte")}.")));
        if (voc <= -30 && co2 > -40)
            candidates.Add((Math.Min(-voc / 30, 3), new("VOC-Quelle entfernt oder Luft ausgetauscht",
                $"Der VOC-Index sank in fünf Minuten um {N(voc, "Indexpunkte")}.")));
        var particleRise = Math.Max(pm25, pm10);
        if (particleRise >= 2)
            candidates.Add((Math.Min(particleRise / 2, 4), new("aufgewirbelter Staub oder Partikel von draussen",
                $"PM2.5 änderte sich in fünf Minuten um {N(pm25, "µg/m³")}, PM10 um {N(pm10, "µg/m³")}.")));
        if (pm25 <= -2 && pm10 <= -2)
            candidates.Add((Math.Min(-pm25 / 2, 3), new("Partikel setzen sich ab oder Luft wird gefiltert",
                $"PM2.5 und PM10 sanken in fünf Minuten um {N(pm25, "µg/m³")} und {N(pm10, "µg/m³")}.")));
        if (Math.Abs(temperature) >= 0.4 && Math.Abs(humidity) >= 1.2 && Math.Abs(co2) < 40)
            candidates.Add((1, new("Raumklima oder Position des Geräts verändert",
                $"Temperatur änderte sich um {N(temperature, "°C")}, Feuchte um {N(humidity, "Prozentpunkte")}.")));

        return candidates.OrderByDescending(x => x.Strength).Select(x => x.Event).ToArray();
    }

    public static IReadOnlyList<PossibleEvent> ForEpisode(IReadOnlyList<EvaluatedMinute> minutes, IReadOnlyList<EvaluatedMinute> episode)
    {
        if (!episode.Any(m => m.Ml == true || m.Rule == true)) return [];
        return EpisodeInterpreter.PossibleEvents(minutes, episode);
    }
}
