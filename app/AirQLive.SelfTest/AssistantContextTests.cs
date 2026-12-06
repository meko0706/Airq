using AirQLive.Core.Assistant;
using AirQLive.Core.Research;

internal static class AssistantContextTests
{
    public static void Run(Action<bool, string> check)
    {
        var start = new DateTimeOffset(2026, 10, 2, 0, 0, 0, TimeSpan.FromHours(2));
        EvaluatedMinute Row(DateTimeOffset time, double co2 = 600, bool eligible = true) =>
            new(new(time, [co2, 2, 3, 100, 24, 45], 6, eligible, eligible ? "" : "warming_up"), null, null, null, null, null, "");
        AssistantContext Build(params EvaluatedMinute[] rows) => AirQualityContextBuilder.Build(rows, "series", "Zimmer", new(2026, 10, 2), "Qualität geprüft", "Was war los?", "data", start.AddDays(1));
        check(!Build().HasData, "Raum-KI: ohne Daten keine Modell-Deutung");
        check(!Build(Row(start, eligible: false)).HasData, "Raum-KI: Aufwärmphase nicht als Beleg");
        check(!Build(Row(start.AddDays(-1))).HasData, "Raum-KI: anderer Tag ausgeschlossen");
        check(!Build(Row(start.AddDays(1))).HasData, "Raum-KI: Zukunft und laufende Minute ausgeschlossen");
        var invalid = Row(start) with { Minute = new(start, [600, 2, 3, double.NaN, 24, 45], 6, true, "") };
        check(!Build(invalid).HasData, "Raum-KI: nicht endliche Messwerte ausgeschlossen");
        var two = Build(Row(start), Row(start.AddMinutes(1), 700));
        check(two.HasData && two.DataPrompt.Contains("CO₂ 650 ppm") && two.SourceText.Contains("2 geprüfte Minuten"), "Raum-KI: benannte Stundenmittel und Quellenumfang");
        check(two.DataPrompt.Contains("00:00–00:01 Uhr") && !two.DataPrompt.Contains("+02:00"), "Raum-KI: Schweizer Anzeige ohne Zeitzonenanhang");
        var gap = Build(Row(start), Row(start.AddHours(2), 1000));
        check(gap.DataPrompt.Contains("00:01–01:59 Uhr") &&
            gap.DataPrompt.Contains("Keine deutliche zusammenhängende Änderung") &&
            !gap.DataPrompt.Contains("CO₂ STIEG von 600 auf 1000"), "Raum-KI: Lücke benannt, kein Änderungspaar über Lücke");
        var all = Enumerable.Range(0, 1440).Select(i => Row(start.AddMinutes(i), 500 + i % 500)).ToArray();
        var full = Build(all);
        check(full.SystemPrompt.Length + full.DataPrompt.Length < 9000, "Raum-KI: Kontext für Laptop begrenzt");
        var targeted = AirQualityContextBuilder.Build(all, "series", "Zimmer", new(2026, 10, 2), "", "Was war um 07:10 Uhr?", "data", start.AddDays(1));
        check(targeted.DataPrompt.Contains("MESSPUNKTE NAHE DER ERFRAGTEN UHRZEIT") && !targeted.DataPrompt.Contains("Was war um"), "Raum-KI: Uhrzeit-Rückfrage lädt Belege statt Frage im Datenblock");
        var evening = AirQualityContextBuilder.Build([Row(start.AddHours(18), 800), Row(start.AddHours(22), 950)],
            "series", "Zimmer", new(2026, 10, 2), "", "Wie entwickelten sich die CO₂-Werte am Abend?", "data", start.AddDays(1));
        check(evening.DataPrompt.Contains("FRAGEFOKUS Abend, CO₂") &&
            evening.DataPrompt.Contains("CO₂ STIEG von 800 ppm um 18:00 Uhr auf 950 ppm um 22:00 Uhr (+150 ppm)"),
            "Raum-KI: Abend-Rückfrage erhält explizite Richtung, Uhrzeiten und CO₂-Werte");
        check(evening.DataPrompt.Contains("fehlen 239 gültige Minuten") &&
            evening.DataPrompt.Contains("kein durchgehender Verlauf oder Ereignis") &&
            !evening.DataPrompt.Contains("lückenlosen Messstrecke"),
            "Raum-KI: Abend-Endwerte über eine Messlücke ergeben keinen durchgehenden Verlauf");
        var smallEveningRise = AirQualityContextBuilder.Build([Row(start.AddHours(18), 973), Row(start.AddHours(19), 1007)],
            "series", "Zimmer", new(2026, 10, 2), "", "Wie entwickelte sich CO₂ am Abend?", "data", start.AddDays(1));
        check(smallEveningRise.DataPrompt.Contains("CO₂ STIEG von 973 ppm um 18:00 Uhr auf 1007 ppm um 19:00 Uhr (+34 ppm)"),
            "Raum-KI: auch kleinere CO₂-Anstiege werden mit korrektem Vorzeichen bezeichnet");
        var eveningPeak = AirQualityContextBuilder.Build([
            Row(start.AddHours(18), 799), Row(start.AddHours(19), 1007), Row(start.AddHours(19).AddMinutes(59), 776)],
            "series", "Zimmer", new(2026, 10, 2), "", "Wie war CO₂ am Abend?", "data", start.AddDays(1));
        check(eveningPeak.DataPrompt.Contains("CO₂ SANK von 799 ppm um 18:00 Uhr auf 776 ppm um 19:59 Uhr (−23 ppm)") &&
            eveningPeak.DataPrompt.Contains("Intervallmaximum 1007 ppm um 19:00 Uhr") &&
            eveningPeak.DataPrompt.Contains("CO₂ mindestens 1000 ppm: 1 gültige Minute im Intervall"),
            "Raum-KI: Abend-Endwerte verdecken keinen zwischenzeitlichen CO₂-Höchstwert");
        var fallingEvent = Enumerable.Range(0, 6).Select(i => Row(start.AddMinutes(i), i == 5 ? 934 : 1198) with
        {
            Minute = new(start.AddMinutes(i), [i == 5 ? 934 : 1198, 2, 3, 100, i == 5 ? 27.7 : 27.8, 45], 6, true, "")
        }).ToArray();
        var eventContext = Build(fallingEvent);
        check(eventContext.DataPrompt.Contains("CO₂ SANK von 1198 auf 934 ppm (−264 ppm)") &&
            eventContext.DataPrompt.Contains("Temperatur praktisch STABIL bei 27.8–27.7 °C (nur −0.1 °C)"),
            "Raum-KI: Messereignis nennt CO₂-Richtung und deutet 0,1 °C nicht als Temperatursturz");
        check(eventContext.DataPrompt.Contains("DREI GRÖSSTE") &&
            !eventContext.DataPrompt.Contains("1198 | 2"),
            "Raum-KI: Ereignisse sind benannt statt positionsgebundene Wertetabelle");
        var vocEvent = Enumerable.Range(0, 6).Select(i => Row(start.AddMinutes(i), i == 5 ? 1007 : 973) with
        {
            Minute = new(start.AddMinutes(i), [i == 5 ? 1007 : 973, 2, 3, i == 5 ? 400 : 100, 27.8, 45], 6, true, "")
        }).ToArray();
        var vocContext = Build(vocEvent);
        check(vocContext.DataPrompt.Contains("VOC-Index STIEG von 100 auf 400 Index (+300 Index)") &&
            vocContext.DataPrompt.Contains("CO₂ STIEG leicht von 973 auf 1007 ppm (+34 ppm)") &&
            vocContext.DataPrompt.Contains("PM2.5 praktisch STABIL bei 2.0 µg/m³") &&
            vocContext.DataPrompt.Contains("PM10 praktisch STABIL bei 3.0 µg/m³") &&
            vocContext.DataPrompt.Contains("Temperatur SEN55 praktisch STABIL bei 27.8 °C") &&
            vocContext.DataPrompt.Contains("Feuchte SEN55 praktisch STABIL bei 45.0 % rF"),
            "Raum-KI: VOC-Ereignis zeigt alle sechs Sensoren einschließlich kleinem CO₂-Anstieg");
        var roundedVocEvent = Enumerable.Range(0, 6).Select(i => Row(start.AddMinutes(i), i == 5 ? 1007.6 : 973.4) with
        {
            Minute = new(start.AddMinutes(i), [i == 5 ? 1007.6 : 973.4, 2, 3, i == 5 ? 400 : 100, 27.8, 45], 6, true, "")
        }).ToArray();
        var roundedContext = Build(roundedVocEvent);
        check(roundedContext.DataPrompt.Contains("CO₂ STIEG leicht von 973 auf 1008 ppm (+35 ppm)") &&
            !roundedContext.DataPrompt.Contains("973 auf 1008 ppm (+34 ppm)"),
            "Raum-KI: Delta wird aus den angezeigten gerundeten Endwerten berechnet");
        var linear = Build(Enumerable.Range(0, 61).Select(i => Row(start.AddMinutes(i), 600 + i * 10)).ToArray());
        check(linear.DataPrompt.Contains("00:00–01:00 Uhr: CO₂ STIEG") &&
            linear.DataPrompt.Split("CO₂ STIEG", StringSplitOptions.None).Length - 1 == 1,
            "Raum-KI: ausgewählte Ereignisfenster überlappen sich nicht");
        var yesterdayEvening = AirQualityContextBuilder.Build([Row(start.AddHours(18), 800), Row(start.AddHours(22), 950)],
            "series", "Zimmer", new(2026, 10, 2), "", "Wie war CO₂ gestern Abend?", "data", start.AddDays(1));
        check(!yesterdayEvening.DataPrompt.Contains("FRAGEFOKUS Abend"),
            "Raum-KI: eine Frage über gestern erhält keine Messpunkte vom heutigen Abend als Fragefokus");
        var firstTwo = new DateTimeOffset(2026, 10, 25, 2, 30, 0, TimeSpan.FromHours(2));
        var secondTwo = new DateTimeOffset(2026, 10, 25, 2, 30, 0, TimeSpan.FromHours(1));
        var fallback = AirQualityContextBuilder.Build([Row(firstTwo, 600), Row(secondTwo, 900)],
            "series", "Zimmer", new(2026, 10, 25), "", "Was war um 02:30 Uhr?", "data", secondTwo.AddMinutes(2));
        var hourly = fallback.DataPrompt.Split("STUNDENMITTEL", StringSplitOptions.None)[1]
            .Split("TAGESBEREICH", StringSplitOptions.None)[0];
        check(hourly.Contains("erste 02-Uhr-Stunde (1 Min): CO₂ 600 ppm") &&
            hourly.Contains("zweite 02-Uhr-Stunde (1 Min): CO₂ 900 ppm"),
            "Raum-KI: doppelte 02-Uhr-Stunde erhält zwei getrennte Stundenmittel");
        check(fallback.DataPrompt.Contains("02:30 Uhr (erste 02-Uhr-Stunde): CO₂ 600 ppm") &&
            fallback.DataPrompt.Contains("02:30 Uhr (zweite 02-Uhr-Stunde): CO₂ 900 ppm") &&
            fallback.DataPrompt.Contains("02:31 Uhr (erste 02-Uhr-Stunde)–02:29 Uhr (zweite 02-Uhr-Stunde)"),
            "Raum-KI: Rückfrage und Messlücke unterscheiden beide 02:30-Uhr-Vorkommen");
        var historyDay = new DateOnly(2026, 10, 10);
        var historyStart = new DateTimeOffset(2026, 10, 3, 12, 0, 0, TimeSpan.FromHours(2));
        var historySeries = new ResearchSeries("room", "Zimmer", historyStart);
        var historical = new List<ResearchSample>();
        void AddHistory(DateTimeOffset from, double co2, bool demo = false, bool fresh = true, bool invalid = false)
        {
            for (var minute = 0; minute < 18; minute++)
                for (var second = 0; second < 60; second += 10)
                    historical.Add(new(from.AddMinutes(minute).AddSeconds(second),
                        [co2, 2, 3, invalid ? double.NaN : 100, 24, 45], fresh, demo));
        }
        AddHistory(historyStart.AddDays(-1).AddHours(1), 999); // before series and outside seven-day window
        AddHistory(historyStart.AddHours(-4), 998); // same day, but before this series started
        AddHistory(historyStart.AddHours(1), 700); // oldest allowed day
        AddHistory(historyStart.AddDays(3).AddHours(1), 777, invalid: true);
        AddHistory(historyStart.AddDays(4).AddHours(1), 888, fresh: false);
        AddHistory(historyStart.AddDays(5).AddHours(1), 666, demo: true);
        AddHistory(historyStart.AddDays(6).AddHours(1), 800); // yesterday
        AddHistory(historyStart.AddDays(7).AddHours(1), 1111); // selected day
        AddHistory(historyStart.AddDays(8).AddHours(1), 1222); // future
        var history = AirQualityContextBuilder.BuildHistory(historical, historySeries, historyDay,
            historyStart.AddDays(7).AddHours(20));
        check(history.Contains("03.10.2026: ") && history.Contains("09.10.2026: ") &&
            !history.Contains("02.10.2026: ") && !history.Contains("10.10.2026: ") && !history.Contains("11.10.2026: ") &&
            !history.Contains("999") && !history.Contains("998") && !history.Contains("1111") && !history.Contains("1222"),
            "Raum-KI: Vergleich verwendet nur vorige sieben Schweizer Tage derselben Messreihe");
        check(!history.Contains("06.10.2026: ") && !history.Contains("07.10.2026: ") &&
            !history.Contains("08.10.2026: ") && !history.Contains("777") && !history.Contains("888") && !history.Contains("666"),
            "Raum-KI: ungültige, nicht frische und Demo-Tage bleiben aus der Historie");
        var other = AirQualityContextBuilder.Build(all, "other", "Anderer Raum", new(2026, 10, 2), "", "", "data", start.AddDays(1));
        check(full.ContextKey != other.ContextKey, "Raum-KI: Messreihenwechsel trennt Gespräche");
        check(full.SystemPrompt.Contains("keine Ursachenbeweise") && full.SystemPrompt.Contains("VOC und NOx sind relative Indizes") &&
            full.SystemPrompt.Contains("Gerätekalibrierung") && full.SystemPrompt.Contains("bei Vergleichsfragen"),
            "Raum-KI: Modell erhält Aussagegrenzen und Vergleichsrahmen der Sensoren");
    }
}
